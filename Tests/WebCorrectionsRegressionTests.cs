using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using MegaDownloader;
using Newtonsoft.Json.Linq;

public partial class RegressionTests {
    static void WebCorrectionsCases() {
        RemoteQueueIdentityCollision();
        PlainLibraryMultilineRoundTrip();
        StreamingOutputFollowsInput();
    }

    static void RemoteQueueIdentityCollision() {
        // Exercise the actual identity hash collision without serializing thousands of files.
        var seen=new Dictionary<int,Fichero>();
        Fichero first=null,second=null;
        for(int i=0;i<65536;i++) {
            second=new Fichero();
            int hash=RuntimeHelpers.GetHashCode(second);
            if(seen.TryGetValue(hash,out first)) break;
            seen.Add(hash,second);
        }
        Check(first!=null,"fixture found two distinct files sharing a CLR identity hash");
        first.NombreFichero="one.bin"; second.NombreFichero="two.bin";
        first.EstadoDescarga=second.EstadoDescarga=Estado.Erroneo;
        var package=new Paquete { Nombre="collision", RutaLocal=root };
        package.AgregarFichero(first); package.AgregarFichero(second);
        var main=(Main)FormatterServices.GetUninitializedObject(typeof(Main));
        GC.SuppressFinalize(main);
        typeof(Main).GetField("ListaPaquetes",hidden).SetValue(main,new List<Paquete>{package});
        Func<JToken> snapshot=()=>JObject.Parse(main.ControlRemotoObtenerCola())["paquetes"][0];
        var original=snapshot();
        long id1=(long)original["ficheros"][0]["id"], id2=(long)original["ficheros"][1]["id"];
        Check(id1!=id2 && (long)original["id"]!=id1 && (long)original["id"]!=id2,
            "remote IDs distinguish both colliding files and their package");
        package.ListaFicheros.Reverse();
        var reversed=snapshot();
        Check((long)reversed["ficheros"][0]["id"]==id2 && (long)reversed["ficheros"][1]["id"]==id1,
            "remote IDs stay attached to their files across queue reordering");
        Check(main.ControlRemotoAccionCola(id1.ToString(),"reintentar")=="" &&
              first.EstadoDescarga==Estado.EnCola && second.EstadoDescarga==Estado.Erroneo,
            "retry targets only the selected file even with a colliding file ahead of it");
        package.ListaFicheros.Remove(first);
        package.AgregarFichero(new Fichero { NombreFichero="one.bin", EstadoDescarga=Estado.Erroneo });
        Check((long)snapshot()["ficheros"][1]["id"]!=id1 &&
              main.ControlRemotoAccionCola(id1.ToString(),"reintentar")=="Task not found",
            "removing a file retires its ID even when an identically named file replaces it");
    }

    static void PlainLibraryMultilineRoundTrip() {
        var field=typeof(StreamingLibraryManager).GetField("_StreamingLibrary",shared);
        var previous=field.GetValue(null);
        var library=FileBacked<StreamingLibrary>(Path.Combine(root,"multiline-library.xml"));
        field.SetValue(null,library);
        try {
            const string description="first line\nsecond & third", comments="start\n\nend";
            var item=StreamingLibraryManager.AddElement("clip",description,comments,"",
                "https://mega.nz/file/Abcd1234#"+new string('B',43),true,"","","");
            string xml=StreamingLibraryManager.ExportElements(new List<string>{item.ID},false,true);
            library.Init();
            Check(StreamingLibraryManager.IsImportedLibrary(xml) && StreamingLibraryManager.ImportLibrary(xml)==1,
                "plain library export containing line breaks is recognized and imports once");
            var imported=library.Elements().Single();
            Check(imported.Description==description && imported.Comments==comments,
                "multiline descriptions and comments survive the plain library round trip");
        } finally { field.SetValue(null,previous); }
    }

    static void StreamingOutputFollowsInput() {
        using(var form=new StreamingForm()) {
            form.Config=FileBacked<Configuracion>(Path.Combine(root,"stream-form-config.xml"));
            form.Config.ServidorStreamingActivo=true;
            var handle=form.Handle;
            var input=form.Controls.Find("txtUrlMEGA",true).Single();
            var output=form.Controls.Find("txtUrlStreaming",true).Single();
            var resolve=typeof(StreamingForm).GetMethod("ResolveNow",hidden);
            var poll=typeof(StreamingForm).GetMethod("ActualizarDatos",hidden);
            var pending=typeof(StreamingForm).GetField("_resolvePending",hidden);
            string url="https://mega.nz/file/Abcd1234#"+new string('B',43);
            input.Text=url;
            resolve.Invoke(form,null);
            Check(output.Text.Contains("/streaming?t="),"valid file link produces a streaming URL");
            input.Text="";
            Check(output.Text=="","clearing the input immediately removes its streaming URL");
            input.Text=url;
            poll.Invoke(form,null);
            Check((int)pending.GetValue(form)==1,"pasting the same URL again starts a fresh resolution");
            input.Text="invalid";
            PumpUntil(()=>(int)pending.GetValue(form)==0);
            Check(output.Text=="","an old resolution cannot repopulate the output before the next poll");
            resolve.Invoke(form,null);
            Check(output.Text=="","invalid replacement leaves the streaming URL empty");
        }
    }
}
