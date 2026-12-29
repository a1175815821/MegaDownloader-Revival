using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using MegaDownloader;
using Entry = MegaDownloader.BatchLinkPreflight.Entry;

public partial class RegressionTests {
    static Entry PreviewItem(string name, long? size, string path="") {
        return new Entry{ Name=name, SizeBytes=size, Selected=true, State=BatchLinkPreflight.LinkState.Ready,
            Source=new URLProcessor.FileURL("",path){DisplayName=name,SizeBytes=size} };
    }
    static void WorkspaceSelection() {
        const long mb=1024L*1024;
        var data=new List<Entry>{ PreviewItem("clip.MKV",6*mb,"A"),PreviewItem("sample.MP4",2*mb,"B"),
            PreviewItem("movie.mp4",4*mb,"B"),PreviewItem("clip.jpg",2048),PreviewItem("pending.mp4",null),PreviewItem("bad.mkv",mb) };
        data.Last().State=BatchLinkPreflight.LinkState.Duplicate;
        var selection=new PreflightSelection(data);
        var tree=new PreflightTree(selection);
        var undo=new PreflightUndo(selection);
        var query=new PreflightQuery{Flat=true,Sort=PreflightQuery.SortField.Size};
        Check(query.SetLimits("2","6","mp4, *.mkv", "Sample,广告"),"filter configuration");
        Check(!query.SetLimits("8","2","","")&&!query.SetLimits("-1","","","")&&!query.SetLimits("foo","","",""),"bad filter does not overwrite the last valid range");
        query.Project(selection,null);
        var flat=tree.Project(query);
        Check(flat.Count==2&&flat[0].Entry==data[2]&&flat[1].Entry==data[0],"across-folder filtered numeric sort");
        Check(data[3].Category=="Images"&&selection.SelectedCount==5&&selection.UnknownSizes==1,"filter alone preserves selection and recognizes images");
        undo.Capture();selection.Apply(PreflightSelection.SelectionOperation.Clear,false);selection.Apply(PreflightSelection.SelectionOperation.SelectAll,true);
        Check(selection.SelectedBytes==10*mb && selection.SelectedCount==2 && selection.UnknownSizes==0,"select only the current results");
        query.Flat=false;query.Descending=true;query.Project(selection,null);
        Check(tree.Project(query).First().Name=="A" && tree.Rows.Count==4,"folder projection keeps hierarchy and aggregates");
        undo.Restore();Check(selection.SelectedCount==5&&!undo.Available,"undo preserves unselectable states");
        query=new PreflightQuery{Flat=true,SelectedOnly=true,Sort=PreflightQuery.SortField.Size,Descending=true};query.Project(selection,null);
        Check(tree.Project(query).Last().Entry==data[4]&&selection.Visible.Count==5,"unknown sizes sort last and removed duplicates stay hidden");
        var large=new List<Entry>(100000);
        for(int i=0;i<100000;i++)large.Add(PreviewItem(i+".mp4",100000-i,"folder-"+(i%10)));
        var start=Stopwatch.StartNew();selection=new PreflightSelection(large);tree=new PreflightTree(selection);
        query=new PreflightQuery{Flat=true,Sort=PreflightQuery.SortField.Size};query.Project(selection,null);flat=tree.Project(query);
        Check(flat.Count==100000 && flat.First().Entry.SizeBytes==1 && flat.Last().Entry.SizeBytes==100000,"100k sorted virtual rows");
        Console.WriteLine("workspace selection | 100k build + sort = "+start.ElapsedMilliseconds+" ms");
    }

    static void WorkspaceComparison() {
        string folder=Path.Combine(root,"collection");Directory.CreateDirectory(Path.Combine(folder,"Season"));
        File.WriteAllBytes(Path.Combine(folder,"Season","01.mkv"),new byte[9]);
        File.WriteAllBytes(Path.Combine(folder,"02.mkv"),new byte[10]);
        File.WriteAllBytes(Path.Combine(folder,"other.mkv"),new byte[12]);
        File.WriteAllBytes(Path.Combine(folder,".megadownloader-123.part"),new byte[15]);
        var data=new List<Entry>{PreviewItem("01.mkv",9,"Season"),PreviewItem("02.mkv",11),PreviewItem("03.mkv",12),PreviewItem("04.mkv",15),
            PreviewItem("05.mkv",null),PreviewItem("06.mkv",30,".."),PreviewItem("07.mkv",77),PreviewItem("07.MKV",22),PreviewItem("bad",42)};
        data.Last().State=BatchLinkPreflight.LinkState.Invalid;
        var selection=new PreflightSelection(data);
        var diff=LocalComparison.Scan(folder,data,CancellationToken.None);
        Check(diff.MatchedBytes==9 && diff.MatchedCount==1 && diff.State(data[0])==LocalComparison.Match.SamePathAndSize,"matches only by relative path and bytes");
        Check(diff.State(data[1])==LocalComparison.Match.Conflict && diff.State(data[2])==LocalComparison.Match.PossibleRename && diff.CandidatePath(data[2])=="other.mkv","conflicts and possible renames require review");
        Check(diff.State(data[5])==LocalComparison.Match.Conflict && diff.State(data[6])==LocalComparison.Match.Conflict && diff.State(data[7])==LocalComparison.Match.Conflict,"unsafe or colliding target path excluded");
        diff.SelectMissing(selection,false);
        Check(selection.SelectedCount==1 && data[3].Selected && selection.SelectedBytes==15 && diff.MissingCount==1,"only unambiguous gaps selected");
        selection.Filter("02","");diff.SelectMissing(selection,true);Check(selection.SelectedCount==0,"gap action respects filters");
        var collisions=new[]{PreviewItem("music",12),PreviewItem("file.mp3",18,@"Music\album"),
            PreviewItem("same.txt",null),PreviewItem("Same.txt",20)};
        foreach(var order in new[]{collisions,collisions.Reverse().ToArray()}) {
            var review=LocalComparison.Scan(folder,order,CancellationToken.None);
            Check(review.MissingCount==0&&review.ReviewCount==4&&order.All(e=>review.State(e)==LocalComparison.Match.Conflict&&review.CandidatePath(e)==""),
                "file against parent directory or unknown-length duplicate is ambiguous regardless of order");
        }
        bool cancelled=false;try{LocalComparison.Scan(folder,data,new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
        Check(cancelled&&Directory.GetFiles(folder,"*",SearchOption.AllDirectories).Length==4,"read-only cancellable inventory");
    }

    static void WorkspaceInbox() {
        var path=Path.Combine(root,"inbox.xml");
        var store=new LinkInbox(path);
        var file="https://mega.nz/file/Abcd1234#"+new string('a',43);
        var legacy="https://mega.co.nz/#!Abcd1234!"+new string('a',43);
        var folder="https://mega.nz/folder/AFolder1#"+new string('x',22);
        var child=folder+"/folder/Child123";
        Check(store.Collect(new[]{file,legacy,folder,child,"unrelated clipboard content","mega://configelc?invalid","not a link"})==3,"inbox canonicalizes public files without losing subfolder scope");
        Check(store.Collect(new[]{file,folder})==0,"duplicate batches are idempotent");
        var group=typeof(LinkInbox.Item).GetMethod("GroupKey",hidden);
        Check((string)group.Invoke(store.Items[1],null)==(string)group.Invoke(store.Items[2],null)&&
              (string)group.Invoke(store.Items[0],null)!=(string)group.Invoke(store.Items[2],null),"descendants are grouped under their public share");
        var row=store.Items[0];row.Favorite=true;row.Inspect(new[]{PreviewItem("summer.mp4",800)});
        store.Save();string xml=File.ReadAllText(path);
        Check(!xml.Contains("summer")&&!xml.Contains("Abcd1234")&&!xml.Contains("mega.nz"),"stored payload does not reveal metadata or links");
        store=new LinkInbox(path);
        Check(store.Items[0].Favorite && store.Items[0].Title=="summer.mp4" && store.Items[0].Total==800 && store.Items[2].Url==child,"local protection roundtrip and favorite retention");
        store.Remove(store.Items.Take(2));store.Save();
        Check(new LinkInbox(path).Items.Single().Url==child&&!File.Exists(path+".bak"),"removal leaves no rotated copy");
        File.WriteAllText(path,"<Inbox version='1'>broken</Inbox>");bool rejected=false;
        try{new LinkInbox(path);}catch(Exception){rejected=true;}
        Check(rejected&&File.ReadAllText(path).Contains("broken"),"corrupt inbox is not overwritten");
        var blocked=Path.Combine(root,"blocked-inbox.xml");var offline=new LinkInbox(blocked);Directory.CreateDirectory(blocked);
        offline.Collect(new[]{file,child});var original=offline.Items.ToArray();original[0].Favorite=true;
        bool addFailed=false,removeFailed=false;
        try{offline.CollectAndSave(new[]{folder});}catch(IOException){addFailed=true;}catch(UnauthorizedAccessException){addFailed=true;}
        Check(addFailed&&offline.Items.SequenceEqual(original),"failed receipt restores prior members and order");
        try{offline.RemoveAndSave(original.Take(1));}catch(IOException){removeFailed=true;}catch(UnauthorizedAccessException){removeFailed=true;}
        Check(removeFailed&&offline.Items.SequenceEqual(original)&&offline.Items[0].Favorite,"failed removal restores the exact favorite object");
        var settings=new ConfiguracionUI();var doc=new System.Xml.XmlDocument();doc.LoadXml("<Config/>");settings.CargarXML(doc);
        Check(!settings.CollectToInbox&&!settings.ClassicDesktop&&settings.Accent=="Rose","old settings start in new UI without enabling collection");
        settings.CollectToInbox=settings.CompactTransfers=settings.ClassicDesktop=true;settings.Accent="Ocean";settings.GuardarXML(ref doc);
        var reload=new ConfiguracionUI();reload.CargarXML(doc);
        Check(reload.ClassicDesktop&&reload.CollectToInbox&&reload.CompactTransfers&&reload.Accent=="Ocean","desktop preferences round-trip");
    }

    static void WorkspaceFocus() {
        using(var main=new Main())using(var a=new Fichero{NombreFichero="A",DescargaProcesada=true,EstadoDescarga=Estado.EnCola})
        using(var b=new Fichero{NombreFichero="B",DescargaProcesada=true,EstadoDescarga=Estado.Pausado,PausaIndividual=true}) {
            main.Config=FileBacked<Configuracion>(Path.Combine(root,"focus.xml"));
            var package=new Paquete{Nombre="group"};package.AgregarFichero(a);package.AgregarFichero(b);
            typeof(Main).GetField("ListaPaquetes",hidden).SetValue(main,new List<Paquete>{package});
            var state=typeof(Main).GetField("EstadoAplicacion",hidden);state.SetValue(main,Enum.Parse(state.FieldType,"Descargando"));
            var rule=typeof(Main).GetField("activeFocus",hidden);
            Check((string)InvokePrivate(main,"BeginFocus",package)=="","focus a package");
            var focus=(DownloadFocus)rule.GetValue(main);
            Check(focus.Includes(a)&&!focus.Includes(b)&&b.PausaIndividual&&!a.DescargaIndividual,"focus neither forces nor clears user flags");
            var snapshot=(List<KeyValuePair<Paquete,List<Fichero>>>)InvokePrivate(main,"BuildQueueSnapshot");
            Check(!focus.CanContinue(snapshot,file=>false),"unavailable backend releases priority");
            a.EstadoDescarga=Estado.Completado;
            InvokePrivate(main,"PonerFicherosADescargar");
            Check(rule.GetValue(main)==null&&b.PausaIndividual,"finished target releases priority without auto-resuming a manual pause");
            a.EstadoDescarga=Estado.EnCola;InvokePrivate(main,"BeginFocus",a);main.PauseDownload();
            Check(rule.GetValue(main)==null&&b.PausaIndividual,"global pause clears transient focus");
            snapshot[0].Value.Remove(a);Check(!focus.CanContinue(snapshot,file=>true),"deleted target releases remaining queue");
        }
    }
}
