using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using MegaDownloader;

public partial class RegressionTests {
    static void ImportCorrectionsCases() {
        var apiConfig=typeof(InternalConfiguration).GetField("XML_CONFIG",shared);
        var previous=apiConfig.GetValue(null);
        var context=SynchronizationContext.Current;
        var pump=new CallbackPump();
        SynchronizationContext.SetSynchronizationContext(pump);
        try {
            using(var server=new LocalFileServer(Encrypted)) {
                var xml=new XmlDocument();
                xml.LoadXml("<Config>"+string.Concat(new[]{"NOSESION_G","NOSESION_EU","DOWN_GET_G","DOWN_GET_EU"}.
                    Select(name=>"<URL_MEGA_API_"+name+">"+server.Url+"</URL_MEGA_API_"+name+">"))+"</Config>");
                apiConfig.SetValue(null,xml);
                var cfg=(Configuracion)FormatterServices.GetUninitializedObject(typeof(Configuracion));
                cfg.DownloadSchedule=new DownloadScheduleSettings();
                cfg.ConexionesPorFichero=1;cfg.DescargasSimultaneas=1;
                cfg.TamanoBufferKB=750;cfg.TamanoPaqueteKB=50;
                cfg.ListaPreSharedKeys=new List<System.Security.SecureString>();
                server.ApiResponse=PublicFixtureResponse(0,true);
                CheckPaddedSelections(cfg);
                CheckSubscriptionFilterEdits();
                CheckBatchDirectories();
                server.ApiResponse="[{\"s\":"+Plain.Length+",\"at\":\""+EncryptedName("movie.mp4")+"\",\"g\":\""+server.Url+"\"}]";
                foreach(var order in new[]{"scheduler-first","force-first","verify-first","blocked","failed-lookup"})
                    CheckSingleFileDirectory(cfg,pump,order);
            }
        } finally {
            apiConfig.SetValue(null,previous);
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    static void CheckPaddedSelections(Configuracion cfg) {
        using(var session=new PreflightSession(cfg)) {
            foreach(string link in new[]{PublicFolderPath("==/file/"+OldNotes),
                PublicFolderPath("=/folder/"+EmptyFolder).Replace("mega.nz","mega.co.nz"),
                "mega://#F!"+PublicShareId+"!"+PublicShareKey+"==/folder/"+NotesFolder+"/file/"+OldNotes}) {
                var entries=session.Prepare("下载 "+link+" 完成").Results.Result;
                var names=entries.Where(e=>e.State==BatchLinkPreflight.LinkState.Ready).Select(e=>e.Name).OrderBy(n=>n);
                var expected=link.EndsWith(OldNotes)?new[]{"First.pdf"}:new[]{"Image.png","Second.pdf"};
                Check(entries.Count==expected.Length && names.SequenceEqual(expected),"padded selection stays scoped during preflight: "+link);
            }
            var split=PublicFolderPath("==/file/"+OldNotes).Replace(PublicShareKey,PublicShareKey.Insert(11,"\r\n"));
            Check(URLExtractor.ExtraerURLs(split).Single()==PublicFolderPath("==/file/"+OldNotes),"split key repair retains padded child scope");
        }

        var listing=ParsePublicFixture("",0,true,NewNotes);
        var child=((IList)listing.GetType().GetField("Files",hidden).GetValue(listing)).Cast<URLProcessor.FileURL>().Single();
        child.Path="Week 2";
        var dest=Path.GetFullPath(Path.Combine(root,"account-child"));
        var package=DownloadPackageBuilder.Build(new List<URLProcessor.FileURL>{child},"",dest,true,false,"",CancellationToken.None,null,LearningAccount);
        using(var file=package.ListaFicheros.Single()) {
            Check(file.DescargaProcesada && !package.PendienteNombrePaquete && package.Nombre=="Second" &&
                package.RutaLocal==Path.Combine(dest,"Second") && file.RutaLocal==Path.Combine(dest,"Second","Week 2") &&
                Directory.Exists(file.RutaLocal) && !Directory.Exists(Path.Combine(dest,"Week 2")),
                "account child skipping verification has its final directory before entering the queue");
        }
    }

    static void CheckSubscriptionFilterEdits() {
        var listing=ParsePublicFixture(NotesFolder,0,true);
        var id=(ulong)CallSubscription(listing,"SubscriptionId",NotesFolder);
        var apply=SubscriptionType("PublicFolderSubscriptions").GetMethod("ApplySnapshot",shared);
        foreach(var edit in new[]{new[]{"pdf","pdf, png"},new[]{"pdf, png","png, pdf"},new[]{"","pdf"},new[]{"pdf, png","pdf"}}) {
            var folder=Path.Combine(root,"filter-"+Guid.NewGuid().ToString("N"));
            var store=NewSubscriptionObject("PublicFolderSubscriptions",Path.Combine(folder,"settings.xml"));
            var item=NewSubscriptionObject("MegaDriveSubscription");
            SetSubscriptionProperty(item,"Folder",id);
            SetSubscriptionProperty(item,"Name","Notes");
            SetSubscriptionProperty(item,"Destination",folder);
            SetSubscriptionProperty(item,"PublicShareUrl",PublicFolderPath("/folder/"+NotesFolder));
            SetSubscriptionProperty(item,"AutoQueue",true);
            SetSubscriptionProperty(item,"IncludeExisting",false);
            SetSubscriptionProperty(item,"Extensions",edit[0]);
            var snapshot=CallSubscription(listing,"Plan",NotesFolder,SubscriptionProperty(item,"FolderPaths"));
            apply.Invoke(null,new[]{item,snapshot,true});
            Check(PublicReports(item).Length==0 && (bool)CallSubscription(store,"Create",item),"future-only baseline excludes existing files");
            SetSubscriptionProperty(item,"Extensions",edit[1]);
            Check((bool)CallSubscription(store,"SaveSettings",item),"filter edit saved");
            var updated=CallSubscription(store,"Find",id);
            apply.Invoke(null,new[]{updated,snapshot,false});
            var names=PublicReports(updated).Select(f=>(string)SubscriptionProperty(f,"Name"));
            Check(names.SequenceEqual(edit[0]=="pdf"?new[]{"Image.png"}:new string[0]),
                "only newly admitted files are eligible for auto-queue: "+edit[0]+" -> "+edit[1]);
        }
    }

    static void CheckBatchDirectories() {
        var destination=Path.GetFullPath(Path.Combine(root,"unnamed-batch"));
        var sources=new List<URLProcessor.FileURL>{
            new URLProcessor.FileURL("https://mega.nz/file/TESTFILE#"+Key,"one"){DisplayName="First.pdf"},
            new URLProcessor.FileURL("https://mega.nz/file/TESTBULK#"+Key,"two"){DisplayName="Second.pdf"}};
        var package=DownloadPackageBuilder.Build(sources,"",destination,true,false,"",CancellationToken.None);
        try {
            var file=package.ListaFicheros[0];file.DescargaProcesada=true;
            InvokePrivate(QueueFixture(file),"PreparePackageLocked",package,file);
            Check(package.RutaLocal==destination && package.Nombre!="First" &&
                package.ListaFicheros.All(f=>f.RutaLocal==Path.Combine(destination,f.RutaRelativa) && Directory.Exists(f.RutaLocal)),
                "a multi-file package keeps each relative directory without a wrapper named for the first file");
        } finally { foreach(var file in package.ListaFicheros) file.Dispose(); }
    }

    static void CheckSingleFileDirectory(Configuracion cfg,CallbackPump pump,string order) {
        var destination=Path.GetFullPath(Path.Combine(root,"directory-"+order));
        var source=new URLProcessor.FileURL("https://mega.nz/file/TESTFILE#"+Key,"nested");
        var package=DownloadPackageBuilder.Build(new List<URLProcessor.FileURL>{source},"",destination,true,false,"",CancellationToken.None);
        using(var file=package.ListaFicheros.Single()) {
            var main=QueueFixture(file);main.Config=cfg;
            typeof(Main).GetField("ListaPaquetes",hidden).SetValue(main,new List<Paquete>{package});
            typeof(Main).GetField("NumeroConexionesMaxima",hidden).SetValue(main,1);
            typeof(Main).GetField("_pendingVerifyCandidates",hidden).SetValue(main,1);
            var inflight=typeof(Main).GetField("_verifyInflight",hidden);
            var jobs=(IDictionary)Activator.CreateInstance(inflight.FieldType);
            inflight.SetValue(main,jobs);
            Action verify=()=>InvokePrivate(main,"PumpVerifyQueue",CancellationToken.None,true);
            if(order=="failed-lookup") {
                file.EstadoDescarga=Estado.Erroneo;
                InvokePrivate(main,"ForzarDescarga",file);
                Check(file.EstadoDescarga==Estado.EnCola && !file.DescargaComenzada,"manual retry waits for missing metadata");
            }
            verify();
            var job=jobs[file];
            Check(job!=null && ((Task)job.GetType().GetField("Task").GetValue(job)).Wait(5000) && file.DescargaProcesada,
                "metadata is ready before the verification result is collected");
            var packagePath=Path.Combine(destination,"movie");
            var directory=Path.Combine(packagePath,"nested");
            if(order=="blocked") File.WriteAllText(packagePath,"keep");
            if(order=="verify-first") verify();
            if(order=="force-first") InvokePrivate(main,"ForzarDescarga",file);
            else if(order!="failed-lookup") InvokePrivate(main,"PonerFicherosADescargar");
            verify();
            if(order=="blocked") {
                Check(file.EstadoDescarga==Estado.Erroneo && !file.DescargaComenzada && package.PendienteNombrePaquete &&
                    package.RutaLocal==destination && File.ReadAllText(packagePath)=="keep","unavailable directory stops transfer without changing the destination");
                File.Delete(packagePath);
                InvokePrivate(main,"ForzarDescarga",file);
            }
            Check(package.RutaLocal==packagePath && file.RutaLocal==directory && !package.PendienteNombrePaquete,
                "package and task agree on the final directory: "+order);
            Check(pump.Until(()=>file.EstadoDescarga==Estado.Completado || file.EstadoDescarga==Estado.Erroneo) &&
                file.EstadoDescarga==Estado.Completado && File.ReadAllBytes(Path.Combine(directory,"movie.mp4")).SequenceEqual(Plain) &&
                !Directory.Exists(Path.Combine(destination,"nested")),"real transfer reaches only the selected folder: "+order+" "+file.DescripcionError);
        }
    }
}
