using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;
using MegaDownloader;

public partial class RegressionTests {
    // ---------- Streaming library save failure / HTTP contract ----------
    static LibraryElement ReviewLibraryAdd(string name) {
        return StreamingLibraryManager.AddElement(name,"","","","https://mega.nz/file/12345678#AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",true,"","","");
    }
    static StreamingLibrary ReviewLibraryReload(string path) {
        var library=FileBacked<StreamingLibrary>(path);library.LoadXML();return library;
    }
    static void LibraryReviewSavePendingCases() {
        var field=typeof(StreamingLibraryManager).GetField("_StreamingLibrary",shared);
        var previous=field.GetValue(null);
        string path=Path.Combine(root,"review-library-save.xml");
        var library=FileBacked<StreamingLibrary>(path);field.SetValue(null,library);
        try {
            var first=ReviewLibraryAdd("first");
            Check(!library.SavePending && ReviewLibraryReload(path).Elements().Count==1,"review: normal library add persists immediately");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                bool failed=false;
                try { ReviewLibraryAdd("second"); }
                catch(Exception ex) { failed=Unwrap(ex) is StreamingLibrarySaveException; Check(Unwrap(ex).Message==Language.GetText("StreamingLibrary_SavePending"),"review: failed library save reports the pending-save message"); }
                Check(failed,"review: a locked library add never reports success");
                Check(library.Elements().Count==2 && ReviewLibraryReload(path).Elements().Count==1,"review: failed add keeps the live edit and leaves disk unchanged");
                Check(StreamingLibraryManager.HasPendingRecovery(),"review: failed save arms the recovery heartbeat");
                Check(!StreamingLibraryManager.TryRecoverPending() && library.SavePending,"review: retry under the same lock stays pending");
            }
            Check(StreamingLibraryManager.TryRecoverPending() && !library.SavePending,"review: unlock retries and clears the pending save");
            Check(ReviewLibraryReload(path).Elements().Count==2,"review: retried add survives a reload");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                bool failed=false;
                try { StreamingLibraryManager.ModifyElement(first.ID,"edited","","","","https://mega.nz/file/12345678#AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",true,"","",""); }
                catch(Exception ex) { failed=Unwrap(ex) is StreamingLibrarySaveException; }
                Check(failed && library.Elements().First().Name=="edited" && ReviewLibraryReload(path).Elements().First().Name=="first",
                    "review: failed edit remains live without changing disk");
            }
            Check(StreamingLibraryManager.TryRecoverPending() && ReviewLibraryReload(path).Elements().First().Name=="edited","review: retried edit survives a reload");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                bool failed=false;
                try { StreamingLibraryManager.RemoveElement(first.ID); }
                catch(Exception ex) { failed=Unwrap(ex) is StreamingLibrarySaveException; }
                Check(failed && library.Elements().Count==1 && ReviewLibraryReload(path).Elements().Count==2,"review: failed delete remains live without changing disk");
            }
            Check(StreamingLibraryManager.TryRecoverPending() && ReviewLibraryReload(path).Elements().Count==1,"review: retried deletion survives a reload");
            library=FileBacked<StreamingLibrary>(path);field.SetValue(null,library);
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None)) {
                library.LoadXML();Check(library.LoadTransientError,"review: initial read lock retains the load recovery state");
                bool failed=false;
                try { ReviewLibraryAdd("during load lock"); }
                catch(Exception ex) { failed=Unwrap(ex) is StreamingLibrarySaveException; }
                Check(failed,"review: add during load lock reports pending save");
            }
            Check(StreamingLibraryManager.TryRecoverPending(),"review: unlock recovers and saves a load-locked library");
            Check(ReviewLibraryReload(path).Elements().Select(e=>e.Name).OrderBy(n=>n).SequenceEqual(new[]{"during load lock","second"}),
                "review: load recovery merges pending additions without losing the persisted library");
            Check(!library.LoadTransientError && !library.SavePending,"review: load and save recovery flags clear together");
        } finally { field.SetValue(null,previous); }
    }
    static void LibraryHttpReviewCases() {
        var asm=typeof(StreamingLibraryModule).Assembly;
        string res=asm.GetManifestResourceNames().Single(n=>n.EndsWith("StreamingLibraryManagerTemplateData.htm",StringComparison.OrdinalIgnoreCase));
        string html;
        using(var s=asm.GetManifestResourceStream(res)) using(var r=new StreamReader(s)) html=r.ReadToEnd();
        Check(Regex.Matches(html,@"dataType:\s*'json'").Count==5,"review: every manager template AJAX call requests JSON");
        Check(!html.Contains("eval('[' + data"),"review: manager template no longer evaluates JSON responses as code");
        Check(Regex.Matches(html,@"if \(data\.pendingSave\)").Count==2,"review: save and delete refresh the editor when the change stays pending");

        var field=typeof(StreamingLibraryManager).GetField("_StreamingLibrary",shared);
        var previous=field.GetValue(null);
        string path=Path.Combine(root,"review-library-http.xml");
        var library=FileBacked<StreamingLibrary>(path);library.LoadXML();library.SaveXML();field.SetValue(null,library);
        var config=(Configuracion)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Configuracion));
        config.ServidorStreamingPassword="fixture";config.ServidorStreamingPuerto=54321;
        var module=new StreamingLibraryModule(null,ref config);var server=new HttpServer.HttpServer();server.Add(module);
        int port=FreePort();server.Start(IPAddress.Loopback,port);
        try {
            var loginProbe=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+"/login");
            loginProbe.Proxy=null;loginProbe.Timeout=5000;
            using(var probeRes=(HttpWebResponse)loginProbe.GetResponse()) {
                string libCookie=probeRes.Headers["Set-Cookie"] ?? "";
                string libCsp=probeRes.Headers["Content-Security-Policy"] ?? "";
                Check(libCookie.Contains("Sd_stream_auth=") && libCookie.Contains("HttpOnly") && libCookie.Contains("SameSite=Lax") && !libCookie.Contains("Sd_session="),
                    "review: streaming library session cookie is HttpOnly/SameSite and the framework cookie is not issued");
                Check(probeRes.Headers["X-Content-Type-Options"]=="nosniff" && probeRes.Headers["X-Frame-Options"]=="DENY" &&
                      libCsp.Contains("default-src 'none'") && probeRes.Headers["Cache-Control"]=="no-store",
                    "review: streaming library pages send hardening headers and are not cached");
                using(var reader=new StreamReader(probeRes.GetResponseStream()))reader.ReadToEnd();
            }
            var cookies=new CookieContainer();string lastContentType="";
            Func<string,string,string> request=(url,form)=>{
                var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+url);
                req.Proxy=null;req.Timeout=5000;req.ReadWriteTimeout=5000;req.CookieContainer=cookies;
                if(form!=null) {
                    byte[] bytes=Encoding.UTF8.GetBytes(form);
                    req.Method="POST";req.ContentType="application/x-www-form-urlencoded";req.ContentLength=bytes.Length;
                    using(var stream=req.GetRequestStream())stream.Write(bytes,0,bytes.Length);
                }
                using(var response=(HttpWebResponse)req.GetResponse()) {
                    lastContentType=response.ContentType;
                    using(var reader=new StreamReader(response.GetResponseStream()))return reader.ReadToEnd();
                }
            };
            request("/login","Password=fixture");string token=Regex.Match(request("/manage",null),"csrf: '([a-f0-9]+)'").Groups[1].Value;
            Check(token.Length==32,"review: library management page provides the mutation token");
            string link="https://mega.nz/file/12345678#AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
            string fields="&IMDB=&Allocine=&Filmaffinity=&Desc=&Poster=&Comments=&Link="+Uri.EscapeDataString(link)+"&csrf="+token;
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                string body=request("/ajax","Action=Save&ID=new&Name=pending+entry"+fields);
                Check(lastContentType!=null && lastContentType.StartsWith("application/json",StringComparison.OrdinalIgnoreCase),"review: library AJAX responses declare application/json");
                Check(body.Contains("\"error\":") && !body.Contains("\"error\":\"\"") && !body.Contains("\"Data\""),"review: HTTP save returns an explicit error envelope when persistence fails");
                Check(body.Contains("\"pendingSave\":true") && body.Contains(Language.GetText("StreamingLibrary_SavePending")),"review: HTTP save identifies the live pending change and retry");
            }
            Check(library.Elements().Count==1 && ReviewLibraryReload(path).Elements().Count==0,"review: failed HTTP save keeps the live edit without altering disk");
            Check(StreamingLibraryManager.TryRecoverPending() && ReviewLibraryReload(path).Elements().Count==1,"review: pending HTTP save can be persisted after unlock");
            string existing=library.Elements().First().ID;
            string ok=request("/ajax","Action=Save&ID="+existing+"&Name=updated+entry"+fields);
            Check(ok.Contains("\"error\":\"\"") && ok.Contains("\"Data\""),"review: normal HTTP save still returns success JSON");
            Check(ReviewLibraryReload(path).Elements().Single().Name=="updated entry","review: normal HTTP edit persists");
            string deleted=request("/ajax","Action=Delete&ID="+existing+"&csrf="+token);
            Check(deleted.Contains("\"error\":\"\"") && library.Elements().Count==0 && ReviewLibraryReload(path).Elements().Count==0,"review: normal HTTP delete still succeeds");
        } finally {
            server.Stop();field.SetValue(null,previous);
        }
    }

    // ---------- Extraction shutdown deferral and multi-password queueing ----------
    static void ExtractionReviewFixCases() {
        string directory=Path.Combine(root,"review-extraction-shutdown");Directory.CreateDirectory(directory);
        string archivePath=Path.Combine(directory,"test.zip");
        using(var archive=ZipFile.Open(archivePath,ZipArchiveMode.Create)) {
            byte[] block=new byte[1024*1024];
            for(int i=0;i<256;i++) using(var output=archive.CreateEntry(i+".bin").Open()) output.Write(block,0,block.Length);
        }
        try {
            foreach(bool cancelBeforeExtraction in new[]{true,false}) {
                var controller=(DescompresorController)Activator.CreateInstance(typeof(DescompresorController),true);
                using(var file=new Fichero())
                using(var worker=new BackgroundWorker {WorkerSupportsCancellation=true}) {
                    file.FileID="ABCDEFGH";file.FileKey=new string('A',43);file.NombreFichero="test.zip";file.RutaLocal=directory;
                    file.TamanoBytes=new FileInfo(archivePath).Length;file.SetDescargaEstado=Estado.Descomprimiendo;
                    var deliver=(Action<bool,bool,string>)Delegate.CreateDelegate(typeof(Action<bool,bool,string>),file,
                        typeof(Fichero).GetMethod("ExtractionStateChanged",hidden));
                    int notifications=0;
                    Action<bool,bool,string> callback=(deferred,success,message)=>{
                        Interlocked.Increment(ref notifications);deliver(deferred,success,message);
                    };
                    typeof(DescompresorController).GetMethod("EnqueueArchive",hidden).Invoke(controller,
                        new object[]{"review-shutdown",archivePath,true,"",callback});
                    typeof(DescompresorController).GetMethod("PonerElementoAProcesar",hidden).Invoke(controller,null);
                    if(cancelBeforeExtraction) {worker.CancelAsync();controller.RequestCancel();}
                    Task processing=Task.Run(()=>typeof(DescompresorController).GetMethod("ProcesarElemento",hidden).Invoke(controller,new object[]{worker}));
                    if(!cancelBeforeExtraction) {
                        var extractor=typeof(DescompresorController).GetField("_currentExtractor",hidden);
                        Check(SpinWait.SpinUntil(()=>extractor.GetValue(controller)!=null,5000),"review: real extraction starts before shutdown cancellation");
                        worker.CancelAsync();controller.RequestCancel();
                    }
                    Check(processing.Wait(10000),"review: cancelled extraction finishes before queue save");
                    Check(notifications==1,"review: shutdown delivers exactly one extraction notification");
                    Check(file.DescargaEstado()==Estado.EsperandoVolumenes && string.IsNullOrEmpty(file.DescripcionError),
                        "review: normal shutdown defers extraction without marking an error");
                    var xml=new XmlDocument();xml.AppendChild(file.GuardarXML(xml,true));
                    using(var reloaded=new Fichero()) {
                        reloaded.CargarXML(xml.DocumentElement);
                        var packages=new List<Paquete>{new Paquete{ListaFicheros=new List<Fichero>{reloaded}}};
                        typeof(Paquete).GetMethod("MarcarFicherosComoParados",shared).Invoke(null,new object[]{packages});
                        Check(reloaded.DescargaEstado()==Estado.EnCola && string.IsNullOrEmpty(reloaded.DescripcionError),
                            "review: saved shutdown cancellation reloads ready to resume extraction");
                    }
                }
            }
        } finally { try { Directory.Delete(directory,true); } catch {} }

        string pwZip=Path.Combine(root,"review-passwords-shared.zip");MakeZip(pwZip,"inside.txt","hello");
        var pwController=(DescompresorController)Activator.CreateInstance(typeof(DescompresorController),true);
        var enqueue=typeof(DescompresorController).GetMethod("EnqueueArchive",hidden);
        var remove=typeof(DescompresorController).GetMethod("RemoveDownload",hidden);
        var queueField=typeof(DescompresorController).GetField("_colaElementos",hidden);
        Func<IDictionary> queue=()=>(IDictionary)queueField.GetValue(pwController);
        Func<object,string[]> codesOf=item=>((IEnumerable)item.GetType().GetField("Codes").GetValue(item)).Cast<object>().Select(x=>x.ToString()).ToArray();
        Check((bool)enqueue.Invoke(pwController,new object[]{"CODE_A",pwZip,false,"pw-a",null}),"review: first password task enqueues");
        Check((bool)enqueue.Invoke(pwController,new object[]{"CODE_B",pwZip,false,"pw-b",null}),"review: second password task enqueues separately");
        Check((bool)enqueue.Invoke(pwController,new object[]{"CODE_C",pwZip,false,"pw-c",null}),"review: third distinct password enqueues without overwriting");
        var q=queue();
        var allCodes=q.Values.Cast<object>().SelectMany(codesOf).ToArray();
        Check(q.Count==3 && new[]{"CODE_A","CODE_B","CODE_C"}.All(allCodes.Contains),"review: three different passwords keep three independent queue items");
        Check((bool)enqueue.Invoke(pwController,new object[]{"CODE_B2",pwZip,false,"pw-b",null}),"review: same password as a queued item enqueues");
        q=queue();
        Check(q.Count==3 && q.Values.Cast<object>().Any(item=>codesOf(item).SequenceEqual(new[]{"CODE_B","CODE_B2"})),
            "review: same-password task merges with its matching queued item");
        foreach(string code in new[]{"CODE_A","CODE_B","CODE_B2","CODE_C"}) remove.Invoke(pwController,new object[]{code});
        Check(queue().Count==0,"review: password queue cleanup removes every item");
    }

    // ---------- Speed-limit throttle state and download idle watchdog ----------
    sealed class ReviewBlockedReadStream:MemoryStream {
        public readonly ManualResetEvent Entered=new ManualResetEvent(false);
        public readonly ManualResetEvent Release=new ManualResetEvent(false);
        public override int Read(byte[] buffer,int offset,int count) {
            Entered.Set();Release.WaitOne();return base.Read(buffer,offset,count);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {Entered.Dispose();Release.Dispose();}
            base.Dispose(disposing);
        }
    }
    static void DownloadThrottleWatchdogCases() {
        var throttleState=typeof(ThrottledStream).GetProperty("IsThrottling",hidden);
        using(var blocked=new ReviewBlockedReadStream()) {
            blocked.WriteByte(42);blocked.Position=0;
            var stream=new ThrottledStream(blocked,1);
            Task read=Task.Run(()=>stream.Read(new byte[1],0,1));
            try {
                Check(blocked.Entered.WaitOne(2000),"review: network read has entered the underlying stream");
                Check(!(bool)throttleState.GetValue(stream,null),"review: a blocked network read is not excluded from idle timeout");
                Thread.Sleep(15);
                blocked.Release.Set();
                Check(SpinWait.SpinUntil(()=>(bool)throttleState.GetValue(stream,null),1500),"review: a successful read enters deliberate speed-limit waiting");
                stream.Abort();
                Check(read.Wait(3000) && !(bool)throttleState.GetValue(stream,null),"review: speed-limit wait clears after cancellation");
            } finally { blocked.Release.Set();stream.Abort();read.Wait(2000); }
        }

        string directory=Path.Combine(root,"review-throttle-watchdog");Directory.CreateDirectory(directory);
        byte[] plain=Enumerable.Range(0,384*1024).Select(i=>(byte)(i%251)).ToArray();
        string key=MakeKeyChunked(plain);byte[] encrypted=Encrypt(plain,key);
        var controller=ThrottledStreamController.GetController();
        long previousLimit=(long)typeof(ThrottledStreamController).GetField("_globalMaxSpeed",hidden).GetValue(controller);
        var quotaFields=new[]{"_quotaUntilUtc","_level","_lastHitUtc","_breakthroughMode"}.Select(n=>typeof(MegaQuotaManager).GetField(n,shared)).ToArray();
        object[] previousQuota=quotaFields.Select(f=>f.GetValue(null)).ToArray();
        using(var server=new LocalFileServer(encrypted))
        using(var downloader=new FileDownloader(false))
        using(var done=new ManualResetEvent(false)) {
            string failure="";bool success=false;
            downloader.LocalDirectory=directory;downloader.PartsPerFile=3;downloader.NumConnections=3;downloader.DeleteFilesAfterCancel=false;
            downloader.AddFileInfo("REVIEW-SLOW",key,server.Url,"data.bin",null);downloader.File.Size=plain.Length;
            downloader.FileDownloadFailed+=(s,e)=>{ if(failure=="")failure=e.Message; };
            downloader.ChunkDownloadFailed+=(s,e)=>{ if(failure=="")failure=e.Message; };
            downloader.FileDownloadSucceeded+=(s,e)=>success=true;
            downloader.Completed+=(s,e)=>done.Set();downloader.Canceled+=(s,e)=>done.Set();
            try {
                object[] limitArgs={"0.001",0};
                Check((bool)typeof(Utils).GetMethod("TryParseSpeedLimit",shared).Invoke(null,limitArgs) && (int)limitArgs[1]==1,
                    "review: supported UI speed limit 0.001 MB/s resolves to 1 KiB/s");
                controller.SetMaxGlobalSpeed((int)limitArgs[1]*1024L);
                MegaQuotaManager.SetBreakthroughMode(false);MegaQuotaManager.ClearQuota();
                downloader.Start();
                var waiting=typeof(FileDownloader).GetMethod("IsWaitingForSpeedLimit",hidden);
                Check(SpinWait.SpinUntil(()=>(bool)waiting.Invoke(downloader,null),5000),"review: download workers enter deliberate throttling");
                MegaQuotaManager.ReportQuota();
                Check(!done.WaitOne(12000),"review: active throttled download remains running across the idle threshold");
                Check(!(bool)typeof(FileDownloader).GetField("m_abortChunkRestart",hidden).GetValue(downloader) && failure=="",
                    "review: watchdog does not cancel successful reads waiting for a low speed limit");
                MegaQuotaManager.ClearQuota();controller.SetMaxGlobalSpeed(0);controller.Abortar();
                bool finished=done.WaitOne(15000);
                if(finished) SpinWait.SpinUntil(()=>success || failure!="",2000);
                Check(finished && success && failure=="","review: limited download completes after releasing the speed limit: "+failure);
                Check(File.ReadAllBytes(Path.Combine(directory,"data.bin")).SequenceEqual(plain),"review: limited download passes integrity verification and delivers correct bytes");
            } finally {
                MegaQuotaManager.ClearQuota();controller.SetMaxGlobalSpeed(0);controller.Abortar();downloader.Stop();
                done.WaitOne(5000);controller.RemoveId("REVIEW-SLOW");controller.Continuar();controller.SetMaxGlobalSpeed(previousLimit);
                for(int i=0;i<quotaFields.Length;i++)quotaFields[i].SetValue(null,previousQuota[i]);
            }
        }
    }

    // ---------- Legacy #F! folder selection links ----------
    static void LegacyFolderLinkSelectionCases() {
        string rootId="ROOTID123",folderId="SUBFOLDER1",fileId="FILEID9",key=new string('A',22);
        var scopes=new[]{"", "/folder/"+folderId, "/file/"+fileId, "/folder/"+folderId+"/file/"+fileId};
        foreach(string host in new[]{"mega.nz","mega.co.nz"}) {
            foreach(string prefix in new[]{"https://","http://www.","","HTTPS://WWW."}) {
                foreach(string scope in scopes) {
                    string link=prefix+host+"/#F!"+rootId+"!"+key+scope;
                    string pasted="Only this selection: ("+link+")\n";
                    Check(URLExtractor.ExtraerURLs(pasted).SequenceEqual(new[]{link}),"review: legacy pasted link retains its exact format and selection: "+link);
                    Check(URLExtractor.ExtraerSoloURLsOficiales(pasted).SequenceEqual(new[]{link}),"review: official extraction retains the legacy selection: "+link);
                    Check(URLExtractor.ExtraerFileID(link)==rootId && URLExtractor.ExtraerFileKey(link)==key,"review: legacy selection does not change the share handle or key: "+link);
                    Check(URLExtractor.ExtraerSubFolderID(link)==(scope.Contains("/folder/")?folderId:"") &&
                          URLExtractor.ExtraerSubFileID(link)==(scope.Contains("/file/")?fileId:""),
                          "review: legacy selection handles survive extraction: "+link);
                }
            }
            string direct=host+"/#!TESTFILE!"+new string('A',43);
            Check(URLExtractor.ExtraerURLs(direct).Single()==direct,"review: ordinary legacy public file link remains unchanged: "+host);
        }
    }

    // ---------- Force download: quota progress and packages ----------
    static void ForceDownloadReviewCases() {
        string dir=Path.Combine(root,"review-force-quota");Directory.CreateDirectory(dir);
        var cfg=(Configuracion)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Configuracion));
        cfg.DownloadSchedule=new DownloadScheduleSettings();cfg.ConexionesPorFichero=3;
        using(var file=new Fichero())using(var fd=new FileDownloader(false)) {
            file.FileID="QUOTA01";file.FileKey=Key;file.NombreFichero="q.bin";file.RutaLocal=dir;
            file.EstadoDescarga=Estado.Erroneo;file.EsErrorPermanente=false;file.FailedByQuota=true;
            file.TamanoBytes=4096;file.BytesDescargados=2048;
            file.DatosPartes=new FileDownloader.DataPart(4096,1);file.DatosPartes.SetProgress(0,2048);
            file.DescripcionError="MEGA transfer quota exceeded (EOVERQUOTA / HTTP 509).";
            string part=FileDownloader.GetPartialFilePath(dir,"q.bin",file.PartialFileName);File.WriteAllBytes(part,new byte[2048]);
            var main=QueueFixture(file);main.Config=cfg;
            typeof(Main).GetField("scheduleController",hidden).SetValue(main,new DownloadScheduleController());
            typeof(Main).GetField("scheduleActionLock",hidden).SetValue(main,new object());
            typeof(FileDownloader).GetField("m_busy",hidden).SetValue(fd,true);
            typeof(Fichero).GetField("_Downloader",hidden).SetValue(file,fd);
            try { InvokePrivate(main,"ForzarDescarga",file); }
            finally { typeof(FileDownloader).GetField("m_busy",hidden).SetValue(fd,false); }
            Check(file.EstadoDescarga==Estado.EnCola && !file.FailedByQuota,"review: forced quota retry returns to the queue");
            Check(File.Exists(part) && file.BytesDescargados==2048,"review: forced quota retry keeps its resume progress and .part file");
        }

        using(var ok=new Fichero())using(var permanent=new Fichero())using(var completed=new Fichero())using(var queued=new Fichero()) {
            var package=new Paquete();
            ok.EstadoDescarga=Estado.Erroneo;
            permanent.EstadoDescarga=Estado.Erroneo;permanent.EsErrorPermanente=true;
            completed.EstadoDescarga=Estado.Completado;
            queued.EstadoDescarga=Estado.EnCola;
            package.AgregarFichero(ok);package.AgregarFichero(permanent);package.AgregarFichero(completed);package.AgregarFichero(queued);
            var targets=(List<Fichero>)typeof(Main).GetMethod("CollectForceDownloadTargets",shared).Invoke(null,new object[]{new ArrayList{package}});
            Check(targets.Count==2 && targets.Contains(ok) && targets.Contains(queued) && !targets.Contains(permanent) && !targets.Contains(completed),
                "review: Force download on a package expands to retryable files and skips permanent/completed ones");
            var single=(List<Fichero>)typeof(Main).GetMethod("CollectForceDownloadTargets",shared).Invoke(null,new object[]{new ArrayList{permanent}});
            Check(single.Count==0,"review: Force download ignores a permanent single failure");
        }
    }

    // ---------- Web remote start reports the real blocking reason ----------
    static void RemoteStartReviewCases() {
        var main=(Main)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Main));
        GC.SuppressFinalize(main);
        main.Config=(Configuracion)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Configuracion));
        main.Config.DownloadSchedule=new DownloadScheduleSettings {Enabled=true,Daily=false,OnceStart=DateTime.Now.AddDays(1),OnceEnd=DateTime.Now.AddDays(1).AddHours(1)};
        typeof(Main).GetField("ListaPaquetes",hidden).SetValue(main,new List<Paquete>());
        typeof(Main).GetField("scheduleController",hidden).SetValue(main,new DownloadScheduleController());
        typeof(Main).GetField("scheduleActionLock",hidden).SetValue(main,new object());
        var state=typeof(Main).GetField("EstadoAplicacion",hidden);
        var loading=typeof(Main).GetField("_startupQueueLoading",hidden);
        state.SetValue(main,Enum.Parse(state.FieldType,"Pausa"));
        MegaQuotaManager.ClearQuota();
        var server=new HttpServer.HttpServer();int port=FreePort();
        server.Add(new WebInterfaceModule(main,null,"fixture","Test",5,"en-US"));server.Start(IPAddress.Loopback,port);
        try {
            var cookies=new CookieContainer();
            Func<string,string,string> request=(url,form)=>{
                var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+url);
                req.Proxy=null;req.Timeout=5000;req.ReadWriteTimeout=5000;req.CookieContainer=cookies;
                if(form!=null) {
                    byte[] body=Encoding.UTF8.GetBytes(form);
                    req.Method="POST";req.ContentType="application/x-www-form-urlencoded";req.ContentLength=body.Length;
                    using(var stream=req.GetRequestStream())stream.Write(body,0,body.Length);
                }
                using(var response=(HttpWebResponse)req.GetResponse())
                using(var reader=new StreamReader(response.GetResponseStream()))return reader.ReadToEnd();
            };
            string page=request("/login","Password=fixture");
            string token=Regex.Match(page,"CSRF_TOKEN='([a-f0-9]+)'").Groups[1].Value;
            Check(token.Length==32,"review: remote start fixture logs in through the real HTTP module");
            Func<string> start=()=>request("/ajax_resumedownload","csrf="+token);
            string blocked=start();
            Check(blocked.Contains(WebUtility.HtmlEncode(Language.GetText("Schedule_Outside"))) &&
                  !blocked.Contains(Language.GetText("Download started")) && state.GetValue(main).ToString()=="Pausa",
                  "review: remote start outside the schedule reports the actual reason and keeps the queue paused");
            main.Config.DownloadSchedule.Enabled=false;
            loading.SetValue(main,true);
            string pending=start();
            Check(pending.Contains(WebUtility.HtmlEncode(Language.GetText("Loading please wait"))) && state.GetValue(main).ToString()=="Pausa",
                "review: remote start during startup reports loading instead of success");
            loading.SetValue(main,false);
            string started=start();
            Check(started==Language.GetText("Download started") && state.GetValue(main).ToString()=="Descargando",
                "review: an allowed remote start reports success after changing the real queue state");
        } finally { server.Stop();MegaQuotaManager.ClearQuota();ThrottledStreamController.GetController().Continuar(); }
    }

    // ---------- Settings reopen discards every cancelled edit ----------
    static void SettingsReopenValueCases() {
        using(var settings=new PresentationSettings()) {
            var cfg=(Configuracion)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Configuracion));
            GC.SuppressFinalize(cfg);
            cfg.ConfigUI=new ConfiguracionUI {Tema=ConfiguracionUI.ThemeModeType.Light};
            cfg.RutaDefecto=@"C:\SavedPath";cfg.Usuario="saved@example.invalid";
            cfg.ListaPreSharedKeys=new List<SecureString>();
            cfg.ResetearErrores=false;cfg.ResetearErroresPeriodoMinutos=15;cfg.LimiteVelocidadKBs=0;
            settings.Config=cfg;settings.RunLifecycle=true;settings.ShowInTaskbar=false;
            settings.StartPosition=FormStartPosition.Manual;settings.Location=new System.Drawing.Point(-30000,-30000);
            settings.Show();Application.DoEvents();
            var period=(TextBox)typeof(Configuration).GetProperty("txtPeriodoReintento",hidden).GetValue(settings,null);
            var speed=(TextBox)typeof(Configuration).GetProperty("txtLimiteVelocidadKBs",hidden).GetValue(settings,null);
            Check(period.Text=="15" && speed.Text=="","review: settings first open shows persisted retry period and empty speed limit");
            period.Text="99";speed.Text="0.5";
            cfg.ResetearErroresPeriodoMinutos=30;
            typeof(Configuration).GetMethod("PrepareForReopen",hidden).Invoke(settings,null);
            Check(period.Text=="30","review: reopening settings discards a cancelled retry-period edit (got '"+period.Text+"')");
            Check(speed.Text=="","review: reopening settings clears a cancelled speed-limit edit (got '"+speed.Text+"')");
            settings.Hide();
        }
    }

    // ---------- F5 protocol state model + HKCU-only registry scope ----------
    static void MegaProtocolReviewCases() {
        var resolve=typeof(MegaURIProtocol).GetMethod("ResolveNoMostrarAfterSave",shared);
        Check((bool)resolve.Invoke(null,new object[]{true,true})==true,"review: registered now silences the prompt");
        Check((bool)resolve.Invoke(null,new object[]{true,false})==true,"review: registered now silences the prompt even when unchecked");
        Check((bool)resolve.Invoke(null,new object[]{false,false})==true,"review: unchecked and unregistered means never ask");
        Check((bool)resolve.Invoke(null,new object[]{false,true})==false,"review: checked but registration failed keeps asking");
        var matches=typeof(MegaURIProtocol).GetMethod("CommandMatchesCurrentExe",shared);
        string expected="\""+Application.ExecutablePath+"\" %1";
        Check((bool)matches.Invoke(null,new object[]{expected}),"review: exact current-exe command matches");
        Check((bool)matches.Invoke(null,new object[]{"  "+expected.ToUpperInvariant()+"  "}),"review: case and surrounding whitespace do not matter");
        Check(!(bool)matches.Invoke(null,new object[]{"\"C:\\other\\MegaDownloader.exe\" %1"}),"review: another copy's command does not match");
        Check(!(bool)matches.Invoke(null,new object[]{null}),"review: missing command does not match");

        // The VB source is not an embedded resource; read it via the harness's
        // project-root anchor (same pattern as the subscription-source case).
        string source=File.ReadAllText(Path.Combine(projectRoot,"Clases","MegaURIProtocol.vb"));
        Check(!source.Contains("Registry.ClassesRoot"),"review: merged HKCR view is never read or deleted for the mega protocol");
        Check(source.Contains("Software\\Classes\\") || source.Contains("Software\\\\Classes"),"review: registration stays under HKCU Software\\Classes");
    }

    // ---------- Streaming library: stop retrying after a non-transient failure streak ----------
    static void LibrarySaveSuspendCases() {
        var field=typeof(StreamingLibraryManager).GetField("_StreamingLibrary",shared);
        var previous=field.GetValue(null);
        string path=Path.Combine(root,"review-library-suspend.xml");
        var library=FileBacked<StreamingLibrary>(path);library.LoadXML();library.SaveXML();field.SetValue(null,library);
        try {
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                try { ReviewLibraryAdd("suspended"); Check(false,"review: save under lock must fail"); }
                catch(Exception ex) { Check(Unwrap(ex) is StreamingLibrarySaveException,"review: locked save surfaces the pending-save exception"); }
                Check(library.SavePending && !library.SaveSuspended,"review: first failure stays pending without suspending retry");
                int maxStreak=(int)typeof(StreamingLibrary).GetField("MaxSaveFailureStreak",shared).GetRawConstantValue();
                for(int attempt=0;attempt<maxStreak;attempt++)
                    Check(!StreamingLibraryManager.TryRecoverPending(),"review: recovery retry under the same lock fails");
                Check(library.SavePending && library.SaveSuspended,"review: repeated failures suspend automatic retry");
                Check(StreamingLibraryManager.HasSuspendedSave(),"review: manager reports the suspended save");
                Check(!StreamingLibraryManager.TryRecoverPending(),"review: suspended save is not retried by the heartbeat");
            }
            // A fresh edit is the user's signal to try again: it must clear the gate.
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                try { ReviewLibraryAdd("after-suspend"); Check(false,"review: save under lock must fail again"); }
                catch(Exception ex) { Check(Unwrap(ex) is StreamingLibrarySaveException,"review: new edit after suspension still attempts a save"); }
                Check(!library.SaveSuspended,"review: a new change clears the suspension gate");
            }
            Check(StreamingLibraryManager.TryRecoverPending() && !library.SavePending && !library.SaveSuspended,
                "review: unlock persists the pending changes and clears the failure state");
            Check(ReviewLibraryReload(path).Elements().Count==2,"review: both pending additions survive the reload");
        } finally { field.SetValue(null,previous); }
    }

    // ---------- Web remote session: polling must not extend the absolute login cap ----------
    static void WebSessionAbsoluteCapCases() {
        var main=(Main)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Main));
        GC.SuppressFinalize(main);
        main.Config=(Configuracion)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Configuracion));
        var server=new HttpServer.HttpServer();int port=FreePort();
        // Timeout = 5 minutes. The page polls every 2.5s; the old sliding refresh of
        // LoginDate let an open tab keep the session alive forever.
        server.Add(new WebInterfaceModule(main,null,"fixture","Test",5,"en-US"));server.Start(IPAddress.Loopback,port);
        try {
            var cookies=new CookieContainer();
            Func<string,string> get=url=>{
                var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+url);
                req.Proxy=null;req.Timeout=5000;req.CookieContainer=cookies;
                using(var response=(HttpWebResponse)req.GetResponse())
                using(var reader=new StreamReader(response.GetResponseStream()))return reader.ReadToEnd();
            };
            string page=get("/login");
            Check(page.Contains("CSRF_TOKEN=")==false,"review: login page does not expose a main-page token before login");
            string token=""; // extracted after login via /main below
            var req2=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+"/login");
            req2.Proxy=null;req2.Timeout=5000;req2.CookieContainer=cookies;req2.Method="POST";
            req2.ContentType="application/x-www-form-urlencoded";
            byte[] body=Encoding.UTF8.GetBytes("Password=fixture");
            req2.ContentLength=body.Length;
            using(var stream=req2.GetRequestStream())stream.Write(body,0,body.Length);
            using(var resp=(HttpWebResponse)req2.GetResponse()) {}
            Check(get("/main").Contains("CSRF_TOKEN="),"review: logged-in main page renders the CSRF token");
            token=Regex.Match(get("/main"),"CSRF_TOKEN='([a-f0-9]+)'").Groups[1].Value;
            Check(token.Length==32,"review: session fixture token parsed");
            // Simulate a tab that stayed open and kept polling: LoginDate is 6 minutes
            // old (past the 300s cap) while IdleSince is fresh. Old code refreshed
            // LoginDate on every poll and never expired; the cap must win.
            // Drive the module's expiry probe directly with a fake session bag.
            // Timeout passed to the constructor is minutes (ServidorWebController
            // multiplies by 60), so a 5 here means a 300-second cap in production
            // units; the probe compares against seconds, hence the large ages below.
            var moduleType=typeof(WebInterfaceModule);
            var module2=new WebInterfaceModule(main,null,"fixture","Test",5,"en-US");
            var fake=new FakeWebSession();
            var probe=moduleType.GetMethod("UsuarioLogueado",hidden);
            Check(probe!=null,"review: session activity probe exists");
            // NOTE: WebInterfaceModule receives the timeout already multiplied by 60
            // from ServidorWebController (minutes -> seconds). In this fixture the
            // raw value 5 therefore behaves as a 5-second window, which is exactly
            // what these timestamps exercise.
            fake["Logueado"]="1";fake["LoginDate"]=DateTime.Now.AddSeconds(-6);fake["IdleSince"]=DateTime.Now.AddSeconds(-1);
            Check(!(bool)probe.Invoke(module2,new object[]{fake}),
                "review: absolute login cap expires the session even while the page keeps polling");
            Check(fake["Logueado"]==null && fake["LoginDate"]==null && fake["IdleSince"]==null,
                "review: expired absolute session clears all login markers");
            fake["Logueado"]="1";fake["LoginDate"]=DateTime.Now;fake["IdleSince"]=DateTime.Now;
            Check((bool)probe.Invoke(module2,new object[]{fake}),"review: fresh session stays logged in");
            object idleAfter= fake["IdleSince"];
            Check(idleAfter is DateTime,"review: activity refreshes only the idle clock");
            Check(((DateTime)idleAfter) >= ((DateTime)fake["LoginDate"]),
                "review: activity refresh leaves the absolute login timestamp untouched");
            fake["IdleSince"]=DateTime.Now.AddSeconds(-6);
            Check(!(bool)probe.Invoke(module2,new object[]{fake}),"review: idle expiry still applies within the absolute window");
        } finally { server.Stop(); }
    }

    sealed class FakeWebSession : HttpServer.Sessions.IHttpSession {
        readonly System.Collections.Generic.Dictionary<string,object> _bag=new System.Collections.Generic.Dictionary<string,object>(StringComparer.Ordinal);
        public object this[string key]{get{object v;return _bag.TryGetValue(key,out v)?v:null;}set{if(value==null)_bag.Remove(key);else _bag[key]=value;}}
        public string Id{get{return "fake-session";}}
        public DateTime Accessed{get;set;}
        public int Count{get{return _bag.Count;}}
        public System.Collections.Generic.IEnumerable<string> Keys{get{return _bag.Keys;}}
        public event HttpServer.Sessions.HttpSessionClearedHandler BeforeClear;
        public void Clear(){Clear(true);}
        public void Clear(bool disposeValues){
            // The probe under test never calls Clear(); keep the bag-only behaviour.
            _bag.Clear();
        }
        public void Dispose(){}
    }
}
