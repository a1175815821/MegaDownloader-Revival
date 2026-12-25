using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using MegaDownloader;

public partial class RegressionTests {
    // A thread pool may run completion before previously posted progress callbacks.
    // Hold all posts until the worker exits, then reproduce that order deterministically.
    sealed class ReverseTransferCallbacks : SynchronizationContext, IDisposable {
        readonly Stack<Action> pending = new Stack<Action>();
        readonly ManualResetEvent finished = new ManualResetEvent(false);
        public override void Post(SendOrPostCallback callback, object state) {
            lock(pending) pending.Push(() => callback(state));
        }
        public override void OperationCompleted() { finished.Set(); }
        public void Drain() {
            Check(finished.WaitOne(10000), "transfer worker finished before callback reordering");
            while(pending.Count > 0) pending.Pop()();
        }
        public void Dispose() { finished.Dispose(); }
    }

    static void TransferOutcomeCases() {
        var previous = SynchronizationContext.Current;
        try {
            using(var server = new LocalFileServer(Encrypted)) {
                CheckTransferRetry(server, false);
                CheckTransferRetry(server, true);
            }
            CheckEmptyTransfer(false);
            CheckEmptyTransfer(true);
        } finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    static void CheckEmptyTransfer(bool cancel) {
        using(var callbacks = new ReverseTransferCallbacks())
        using(var entered = new ManualResetEvent(false))
        using(var release = new ManualResetEvent(!cancel))
        using(var server = new LocalFileServer(new byte[0]) {HeadEntered = entered, HeadRelease = release})
        using(var fd = new FileDownloader(true) {LocalDirectory = root}) {
            SynchronizationContext.SetSynchronizationContext(callbacks);
            string name = cancel ? "cancelled-empty.bin" : "empty-transfer.bin";
            fd.AddFileInfo("TESTFILE", new string('A', 43), server.Url, name, null);
            var events = new List<string>();
            fd.FileDownloadFailed += (s,e) => events.Add(e.Message);
            fd.FileDownloadSucceeded += (s,e) => events.Add("success");
            fd.Completed += (s,e) => events.Add("completed");
            fd.Canceled += (s,e) => events.Add("canceled");
            fd.Start();
            if(cancel) {
                try {
                    Check(entered.WaitOne(5000), "cancellation occurs during the size probe");
                    fd.Stop();
                } finally { release.Set(); }
            }
            callbacks.Drain();
            string path = Path.Combine(root, name);
            if(cancel) Check(events.SequenceEqual(new[]{"canceled"}) && !File.Exists(path),
                             "a canceled probe cannot emit success or failure");
            else Check(events.SequenceEqual(new[]{"success", "completed"}) && new System.IO.FileInfo(path).Length == 0,
                       "a verified empty file reports success before completion");
        }
    }

    static void CheckTransferRetry(LocalFileServer server, bool corrupt) {
        string directory = Path.Combine(root, corrupt ? "integrity-retry" : "expired-retry");
        Directory.CreateDirectory(directory);
        using(var file = new Fichero()) {
            file.FileID = "TESTFILE"; file.FileKey = Key; file.RutaLocal = directory;
            file.NombreFichero = "retry.bin"; file.TamanoBytes = Plain.Length;
            file.DatosPartes = new FileDownloader.DataPart(Plain.Length, 1);
            int offset = corrupt ? Plain.Length : Plain.Length / 2;
            file.BytesDescargados = offset; file.Porcentaje = offset * 100m / Plain.Length;
            file.DatosPartes.ChunkList[0].Index = file.DatosPartes.ChunkList[0].SyncedIndex = offset;
            file.DatosPartes.AllFinished = corrupt;
            string part = FileDownloader.GetPartialFilePath(directory, file.NombreFichero, file.PartialFileName);
            string output = Path.Combine(directory, file.NombreFichero);
            byte[] data = new byte[Plain.Length];
            Array.Copy(Plain, data, offset);
            if(corrupt) data[0] ^= 1;
            File.WriteAllBytes(part, data);

            var fd = new FileDownloader(true) {LocalDirectory = directory, DeleteFilesAfterCancel = false};
            typeof(Fichero).GetField("_Downloader", hidden).SetValue(file, fd);
            fd.AddFileInfo(file.FileID, Key, corrupt ? server.Url : server.Url + "/expired",
                           file.NombreFichero, file.DatosPartes, file.PartialFileName);
            var events = new List<string>();
            Exception failure = null;
            fd.Started += (s,e) => InvokePrivate(file, "downloader_Started", s, e);
            fd.FileDownloadFailed += (s,e) => {
                failure = e; events.Add("failure");
                InvokePrivate(file, "downloader_FileDownloadFailed", s, e);
            };
            fd.FileDownloadSucceeded += (s,e) => {
                events.Add("success"); InvokePrivate(file, "downloader_FileDownloadSucceeded", s, e);
            };
            fd.Completed += (s,e) => {
                events.Add("completed"); InvokePrivate(file, "downloader_Completed", s, e);
            };
            using(var callbacks = new ReverseTransferCallbacks()) {
                SynchronizationContext.SetSynchronizationContext(callbacks);
                fd.Start(); callbacks.Drain();
            }
            Check(events.SequenceEqual(new[]{"failure", "completed"}) && file.EstadoDescarga == Estado.Erroneo && !File.Exists(output),
                  "worker completion cannot turn an unsuccessful transfer into a delivered file");
            if(corrupt) {
                Check(!file.EsErrorPermanente && DownloadAdvice.Classify(file.DescripcionError, false, false) == DownloadAdvice.FailureKind.Integrity,
                      "a corrupt partial is a manually retriable integrity error");
                string advice = DownloadAdvice.Describe(file.DescripcionError, false, false);
                Check(advice != "Advice_Integrity" && DownloadAdvice.FirstLine(file.DescripcionError) == advice,
                      "list and notification both describe the integrity error even without a loaded language pack");
                Check(!failure.Message.Contains("will restart"), "integrity failure does not promise an automatic restart");
                var saved = file.GuardarXML(new System.Xml.XmlDocument(), true);
                saved.SelectSingleNode("EsErrorPermanente").InnerText = "true";
                saved.SelectSingleNode("DescripcionError").InnerText = "File download failed.\n * Internal info: MEGA MetaMAC verification failed. The partial file has been reset; the download will restart from the beginning.";
                using(var restored = new Fichero()) {
                    restored.CargarXML(saved);
                    Check(!restored.EsErrorPermanente && restored.EstadoDescarga == Estado.Erroneo &&
                          DownloadAdvice.FirstLine(restored.DescripcionError) == advice && !restored.DescripcionError.Contains("will restart"),
                          "legacy integrity failures can be retried after queue reload");
                }
            } else {
                var httpError = failure as WebException;
                Check(httpError != null && ((HttpWebResponse)httpError.Response).StatusCode == HttpStatusCode.Forbidden,
                      "HTTP 403 is preserved as the cause of the failed download");
            }
            if(corrupt) {
                var main=QueueFixture(file);
                main.Config=FileBacked<Configuracion>(Path.Combine(directory,"retry-config.xml"));
                main.Config.ResetearErrores=true;main.Config.ResetearErroresPeriodoMinutos=1;
                file.FechaUltimoError=DateTime.Now.AddHours(-1);
                InvokeMain(main,"PonerFicherosADescargar");
                Check(file.EstadoDescarga==Estado.Erroneo,"a failed integrity check never triggers automatic redownload");
                var task=Newtonsoft.Json.Linq.JObject.Parse(main.ControlRemotoObtenerCola())["paquetes"][0]["ficheros"][0];
                Check((bool)task["reintentable"] && main.ControlRemotoAccionCola(task["id"].ToString(),"reintentar")=="",
                      "the web retry action accepts an integrity failure");
            } else ReviewedResetFailedFile(file);
            file.ActualizarDatosDescarga();
            int restart = corrupt ? 0 : offset;
            Check(file.EstadoDescarga == Estado.EnCola && file.BytesDescargados == restart && file.DatosPartes.GetTotalProgress() == restart,
                  "manual retry resets only untrusted progress");
            Check(corrupt ? !File.Exists(part) : File.ReadAllBytes(part).SequenceEqual(data),
                  "manual retry discards only the corrupt partial");

            var pump = new CallbackPump();
            SynchronizationContext.SetSynchronizationContext(pump);
            events.Clear();
            fd.AddFileInfo(file.FileID, Key, server.Url, file.NombreFichero, file.DatosPartes, file.PartialFileName);
            fd.Start();
            Check(pump.Until(() => events.Contains("completed")) && events.SequenceEqual(new[]{"success", "completed"}) &&
                  file.EstadoDescarga == Estado.Completado && File.ReadAllBytes(output).SequenceEqual(Plain),
                  "retry produces exactly one verified output and success event");
            Check(server.TakeRanges() == "bytes=" + restart + "-" + (Plain.Length - 1),
                  "manual retry requests precisely the bytes needed to finish the file");
        }
    }
}
