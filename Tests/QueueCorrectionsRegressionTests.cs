using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using MegaDownloader;
using Newtonsoft.Json.Linq;

public partial class RegressionTests {
    static void QueueCorrectionsCases() {
        QueueProgressAcrossCultures();
        QueueProgressBoundaries();
        var languageFields=new[]{"LanguageFileDisk","LanguageFileInternal","LanguageFileEnUs","culture"}
            .Select(n=>typeof(Language).GetField(n,shared)).ToArray();
        var saved=languageFields.Select(f=>f.GetValue(null)).ToArray();
        try {
            typeof(Language).GetMethod("InitializeLanguage",shared).Invoke(null,new object[]{
                "zh-CN",CultureInfo.GetCultureInfo("zh-CN"),Path.Combine(root,"queue-language")});
            using(var main=new Main())
            using(var file=new Fichero {FileID="QUEUE001",NombreFichero="example.part1.rar",DescargaProcesada=true}) {
                main.Config=FileBacked<Configuracion>(Path.Combine(root,"queue-config.xml"));
                var package=new Paquete {Nombre="example",RutaLocal=root};
                package.AgregarFichero(file);
                typeof(Main).GetField("ListaPaquetes",hidden).SetValue(main,new List<Paquete>{package});
                QueueProcessingStates(main,package,file);
                QueueNotificationWindow(main,file);
                QueueIndividualPause(main,package,file);
            }
        } finally {
            for(int i=0;i<saved.Length;i++) languageFields[i].SetValue(null,saved[i]);
        }
    }

    static void QueueProgressAcrossCultures() {
        var original=Thread.CurrentThread.CurrentCulture;
        var save=typeof(Paquete).GetMethod("GuardarEnRuta",shared);
        var load=typeof(Paquete).GetMethod("CargarDesdeRuta",shared);
        string path=Path.Combine(root,"queue-progress.xml");
        try {
            using(var file=new Fichero("https://mega.nz/file/Abcd1234#"+Key) {
                FileID="Abcd1234",FileKey=Key,NombreFichero="movie.mp4",RutaLocal=root,
                EstadoDescarga=Estado.Pausado,DescargaComenzada=true,DescargaProcesada=true,PausaIndividual=true,
                TamanoBytes=1073741824L,BytesDescargados=126418944L,Porcentaje=11.773681640625m,VelocidadKBs=12.5m}) {
                var package=new Paquete {Nombre="movie",RutaLocal=root};
                package.AgregarFichero(file);
                file.DatosPartes=new FileDownloader.DataPart(file.TamanoBytes,1);
                var chunk=file.DatosPartes.ChunkList[0];
                chunk.Index=chunk.SyncedIndex=file.BytesDescargados;
                package.ActualizarDatosDescarga();
                Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("de-DE");
                save.Invoke(null,new object[]{path,new List<Paquete>{package}});
                var doc=new XmlDocument();doc.Load(path);
                var aggregate=doc.SelectSingleNode("//Paquete/Porcentaje");
                var progress=doc.SelectSingleNode("//Fichero/Porcentaje");
                var speed=doc.SelectSingleNode("//VelocidadKBs");
                Check(aggregate.InnerText=="11.773681640625" && progress.InnerText==aggregate.InnerText && speed.InnerText=="12.5","queue writes invariant decimals");
                foreach(bool legacy in new[]{false,true}) {
                    if(legacy) {
                        aggregate.InnerText=progress.InnerText="11,773681640625";speed.InnerText="12,5";
                        doc.Save(path);
                        Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("en-US");
                    }
                    var restored=((List<Paquete>)load.Invoke(null,new object[]{path})).Single();
                    using(var item=restored.ListaFicheros.Single()) {
                        Check(restored.Porcentaje==file.Porcentaje && item.Porcentaje==file.Porcentaje && item.VelocidadKBs==file.VelocidadKBs,
                            "queue restores progress and speed in a different locale, legacy="+legacy);
                        restored.ActualizarDatosDescarga();
                        Check(restored.Porcentaje==file.Porcentaje && item.BytesDescargados==file.BytesDescargados,
                            "aggregating a 1 GiB package keeps the saved progress");
                    }
                }
            }
        } finally { Thread.CurrentThread.CurrentCulture=original; }
    }

    static void QueueProgressBoundaries() {
        var package=new Paquete();
        using(var file=new Fichero {EstadoDescarga=Estado.Descargando,VelocidadKBs=1m,DescargaProcesada=true}) {
            package.AgregarFichero(file);
            foreach(int seconds in new[]{3599,3600,3601}) {
                file.TamanoBytes=seconds*1024L;
                file.ActualizarDatosDescarga();package.ActualizarDatosDescarga();
                string expected=seconds==3599?"59m:59s":seconds==3600?"01h:00m:00s":"01h:00m:01s";
                Check(file.DescargaTiempoEstimadoDescarga()==expected && package.DescargaTiempoEstimadoDescarga()==expected,
                    "file and package ETA at "+seconds+" seconds");
            }
            file.TamanoBytes=0;file.EstadoDescarga=Estado.EnCola;package.ActualizarDatosDescarga();
            Check(package.Porcentaje==0,"zero-byte package waits for completion");
            file.EstadoDescarga=Estado.Completado;file.Porcentaje=100;package.ActualizarDatosDescarga();
            Check(package.Porcentaje==100,"completed zero-byte package shows 100 percent");
        }
    }

    static void QueueProcessingStates(Main main,Paquete package,Fichero file) {
        InvokeMain(main,"DefinirColumnas");
        var column=(BrightIdeasSoftware.OLVColumn)typeof(Main).GetField("_OlvColumnEstado",hidden).GetValue(main);
        foreach(var state in new[]{Estado.ComprobandoMD5,Estado.Descomprimiendo,Estado.EsperandoVolumenes,Estado.Completado}) {
            if(state==Estado.EsperandoVolumenes) file.DescompresionDiferida();
            else file.EstadoDescarga=state;
            package.ActualizarDatosDescarga();
            if(state==Estado.EsperandoVolumenes) {
                string text=Language.GetText("Waiting for volumes");
                Check(text=="等待分卷" && column.GetStringValue(file)==text && column.GetStringValue(package)==text,
                    "list shows the localized waiting status on package and file rows");
            }
            var queue=JObject.Parse(main.ControlRemotoObtenerCola());
            var group=queue["paquetes"][0];
            int done=state==Estado.Completado?1:0;
            Check((int)queue["activas"]==1-done && (int)queue["completadas"]==done &&
                  (int)group["ficherosActivos"]==1-done && (int)group["ficherosCompletados"]==done,
                  "web counts match the current file state: "+state);
        }
    }

    static void QueueNotificationWindow(Main main,Fichero file) {
        var times=(List<DateTime>)typeof(Main).GetField("_recentBalloonTimes",hidden).GetValue(main);
        var snapshot=InvokeMain(main,"BuildQueueSnapshot");
        Action fail=()=>{
            file.EstadoDescarga=Estado.EnCola;InvokeMain(main,"CheckDownloadNotifications",snapshot);
            file.EstadoDescarga=Estado.Erroneo;InvokeMain(main,"CheckDownloadNotifications",snapshot);
        };
        fail();fail();fail();fail();
        Check(times.Count==3 && times[0]>DateTime.UtcNow.AddMinutes(-1),"only three recent failures produce notifications");
        for(int i=0;i<times.Count;i++) times[i]=DateTime.UtcNow.AddMinutes(-2);
        fail();
        Check(times.Count==1 && times[0]>DateTime.UtcNow.AddMinutes(-1),"failure alerts resume when the window expires");
    }

    static void QueueIndividualPause(Main main,Paquete package,Fichero first) {
        using(var next=new Fichero {FileID="QUEUE002",NombreFichero="other.bin",DescargaProcesada=true}) {
            package.AgregarFichero(next);
            main.Config.ConexionesPorFichero=1;main.Config.DescargasSimultaneas=1;
            typeof(Main).GetField("NumeroConexionesMaxima",hidden).SetValue(main,1);
            main.StartDownload();
            var busy=typeof(FileDownloader).GetField("m_busy",hidden);
            var downloader=typeof(Fichero).GetField("_Downloader",hidden);
            foreach(var item in package.ListaFicheros) {
                var d=new FileDownloader(false);
                item.EstadoDescarga=Estado.Descargando;
                busy.SetValue(d,true);downloader.SetValue(item,d);
                d.Paused+=(s,e)=>InvokePrivate(item,"downloader_Paused",s,e);
                d.Resumed+=(s,e)=>InvokePrivate(item,"downloader_Started",s,e);
            }
            try {
                InvokeMain(main,"PonerFicheroEnPausa",first);
                next.Pause();
                InvokeMain(main,"PonerFicherosADescargar");
                Check(first.PausaIndividual && first.EstadoDescarga==Estado.Pausado && next.EstadoDescarga==Estado.Descargando,
                    "manual pause frees the only download and connection slot for a ready task");
            } finally {
                foreach(var item in package.ListaFicheros) busy.SetValue(downloader.GetValue(item),false);
            }
        }
    }
}
