using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MegaDownloader;

public partial class RegressionTests {
    static void MixedBackendFinalNames() {
        var rename=typeof(FileDownloader).GetMethod("RenamePartToReal",hidden);
        var deliver=typeof(Fichero).GetMethod("DeliverMegaAccountFile",hidden);
        for(int i=0;i<128;i++) {
            string dir=Directory.CreateDirectory(Path.Combine(root,"mixed-finalize-"+i)).FullName;
            string partial=Path.Combine(dir,"anonymous.part"), staged=Path.Combine(dir,"account.tmp");
            File.WriteAllText(partial,"anonymous"); File.WriteAllText(staged,"account");
            using(var downloader=new FileDownloader(false) {LocalDirectory=dir})
            using(var file=new Fichero {RutaLocal=dir,NombreFichero="same.bin"})
            using(var gate=new Barrier(2)) {
                string anonymousOutput=null, accountOutput=null;
                var anonymous=Task.Run(()=> {
                    gate.SignalAndWait();
                    anonymousOutput=Path.Combine(dir,(string)rename.Invoke(downloader,new object[]{partial,Path.Combine(dir,"same.bin")}));
                });
                var account=Task.Run(()=> {
                    gate.SignalAndWait();
                    accountOutput=(string)deliver.Invoke(file,new object[]{staged});
                });
                Task.WaitAll(anonymous,account);
                Check(anonymousOutput!=accountOutput && Directory.GetFiles(dir).Length==2,
                    "both download backends finish with distinct output names");
                Check(File.ReadAllText(anonymousOutput)=="anonymous" && File.ReadAllText(accountOutput)=="account",
                    "mixed backend finalization preserves both payloads");
            }
        }
    }

    static void StreamingConfigRefresh() {
        var config=FileBacked<Configuracion>(Path.Combine(root,"stream-config-refresh.xml"));
        config.ServidorStreamingActivo=true; config.ServidorStreamingPuerto=48101;
        config.ServidorStreamingPassword="old-password";
        using(var form=new StreamingForm {Config=config}) {
            var handle=form.Handle;
            var input=form.Controls.Find("txtUrlMEGA",true).Single();
            var output=form.Controls.Find("txtUrlStreaming",true).Single();
            var resolve=typeof(StreamingForm).GetMethod("ResolveNow",hidden);
            var poll=typeof(StreamingForm).GetMethod("ActualizarDatos",hidden);
            var pending=typeof(StreamingForm).GetField("_resolvePending",hidden);
            Action wait=()=>PumpUntil(()=>(int)pending.GetValue(form)==0);
            Func<bool> matchesConfig=()=> {
                if(output.Text=="")return false;
                var uri=new Uri(output.Text);
                var query=System.Web.HttpUtility.ParseQueryString(uri.Query);
                return uri.Port==config.ServidorStreamingPuerto &&
                    (query["p"]??"")==config.ServidorStreamingPassword;
            };
            input.Text="https://mega.nz/file/TESTFILE#"+Key;
            resolve.Invoke(form,null);
            Check(matchesConfig(),"initial streaming link uses the current server configuration");
            config.ServidorStreamingPassword="new password & value";
            resolve.Invoke(form,null);
            Check(matchesConfig(),"launching again refreshes the cached streaming password");
            config.ServidorStreamingPuerto=48102;
            poll.Invoke(form,null);
            Check(output.Text=="" && (int)pending.GetValue(form)==1,
                "a port change clears the old URL and starts background resolution");
            wait();
            Check(matchesConfig(),"background resolution uses the changed port");
            config.ServidorStreamingPassword="";
            poll.Invoke(form,null);
            wait();
            Check(matchesConfig() && !new Uri(output.Text).Query.Contains("&p="),
                "removing the password removes it from the streaming URL");

            input.Text="https://mega.nz/file/Abcd1234#"+Key;
            poll.Invoke(form,null);
            Check((int)pending.GetValue(form)==1,"a streaming result is waiting to return to the UI");
            config.ServidorStreamingPuerto=48103;
            config.ServidorStreamingPassword="latest-password";
            wait();
            Check(output.Text=="","a pending result cannot restore a URL for the previous configuration");
            poll.Invoke(form,null); wait();
            Check(matchesConfig(),"the next resolution uses the latest configuration");

            config.ServidorStreamingActivo=false;
            resolve.Invoke(form,null);
            Check(output.Text=="","disabling streaming invalidates the cached launch URL");
            config.ServidorStreamingActivo=true;
            poll.Invoke(form,null); wait();
            Check(matchesConfig(),"enabling streaming allows a fresh URL for the unchanged input");
        }
    }
}
