using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms.Integration;
using System.Windows.Media.Imaging;
using W=System.Windows;
using WC=System.Windows.Controls;
using WF=System.Windows.Forms;
using MegaDownloader;

public partial class RegressionTests {
    static void WorkspaceCulture(string code) {
        typeof(Language).GetMethod("InitializeLanguage",shared).Invoke(null,new object[]{code,CultureInfo.GetCultureInfo(code),Path.Combine(root,"wpf-language")});
    }
    static void WorkspacePump(W.FrameworkElement view) {
        WF.Application.DoEvents();
        view.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(delegate{}));
        view.UpdateLayout();
        WF.Application.DoEvents();
    }
    static void WorkspaceRender(W.FrameworkElement view,string name,double minWidth=300,double minHeight=100) {
        WorkspacePump(view);
        Check(view.ActualWidth>minWidth && view.ActualHeight>minHeight,"WPF has a usable client area: "+name);
        if(!CaptureScreenshots)return;
        var fade=Stopwatch.StartNew();PumpStartupUntil(()=>fade.ElapsedMilliseconds>=210);WorkspacePump(view);
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(view);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
        using(var output=File.Create(Path.Combine(root,name+".png")))encoder.Save(output);
    }
    static void WorkspaceClick(W.FrameworkElement view,string name) {
        var button=(WC.Button)view.FindName(name);
        Check(button!=null&&button.IsEnabled,"enabled command: "+name);
        button.RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent,button));WorkspacePump(view);
    }
    static T WorkspaceVisual<T>(W.DependencyObject parent,Predicate<T> matches=null) where T:W.DependencyObject {
        if(parent==null)return null;
        for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);i++) {
            var child=System.Windows.Media.VisualTreeHelper.GetChild(parent,i);
            var found=child as T;
            if(found!=null&&(matches==null||matches(found)))return found;
            found=WorkspaceVisual<T>(child,matches);if(found!=null)return found;
        }
        return null;
    }
    static void WorkspaceToggle(W.FrameworkElement view,WC.CheckBox check) {
        Check(check!=null&&check.IsEnabled,"enabled toggle in active WPF container");
        typeof(WC.CheckBox).GetMethod("OnClick",hidden).Invoke(check,null);WorkspacePump(view);
    }
    static object WorkspaceField(Main main,string field) {return typeof(Main).GetField(field,hidden).GetValue(main);}
    static void WorkspaceSet(Main main,string field,object value) {typeof(Main).GetField(field,hidden).SetValue(main,value);}
    static string WorkspaceText(W.FrameworkElement view,string name) {return ((WC.TextBlock)view.FindName(name)).Text;}

    static void ReviewOptions(BatchPreflightView preview) {
        typeof(BatchPreflightView).GetMethod("SetReviewOptions",hidden).Invoke(preview,new object[]{
            Language.GetText("MegaAccount_Anonymous"),true,true,false,new Action<bool,bool,bool>((a,b,c)=>{})});
    }
    static void WorkspaceDirectReview(Main main) {
        var context=System.Threading.SynchronizationContext.Current;
        Exception uiFailure=null;System.Threading.ThreadExceptionEventHandler failed=(s,e)=>uiFailure=e.Exception;
        WF.Application.ThreadException+=failed;
        try {
            System.Threading.SynchronizationContext.SetSynchronizationContext(new WF.WindowsFormsSynchronizationContext());
            using(var add=new PresentationAddLinks()) {
                var type=typeof(AddLinks);add.Main=main;add.Config=main.Config;
                var links=new List<string>{"https://mega.nz/file/INBOX001#"+new string('c',43)};
                var session=new PreflightSession((url,token)=>new List<BatchLinkPreflight.Entry>{new BatchLinkPreflight.Entry{
                    Source=new URLProcessor.FileURL(url,""),State=BatchLinkPreflight.LinkState.Ready,SizeBytes=6000,Name="only.png",Selected=true}});
                type.GetField("preflightSession",hidden).SetValue(add,session);
                var text=(WF.TextBox)type.GetProperty("txtRuta",hidden).GetValue(add,null);
                var create=(WF.CheckBox)type.GetProperty("chkCrearDirectorio",hidden).GetValue(add,null);
                var extract=(WF.CheckBox)type.GetProperty("chkUnZip",hidden).GetValue(add,null);
                var auto=(WF.CheckBox)type.GetProperty("chkStartDownload",hidden).GetValue(add,null);
                var review=type.GetProperty("ReviewOnShown",hidden);var begin=type.GetMethod("TryReviewOnShown",hidden);
                add.AgregarEnlaces(links[0],true,true,false,links);
                add.ShowInTaskbar=false;add.StartPosition=WF.FormStartPosition.Manual;add.Location=new System.Drawing.Point(-30000,-30000);
                add.ClientSize=new System.Drawing.Size(1100,690);add.Show();WF.Application.DoEvents();
                text.Text="";review.SetValue(add,true,null);
                Check(!(bool)begin.Invoke(add,null),"no direct review without a destination");
                create.Checked=true;auto.Checked=true;extract.Checked=false;text.Text=root;
                review.SetValue(add,true,null);Check((bool)begin.Invoke(add,null),"inbox can open file review directly");
                var page=(BatchPreflightView)type.GetField("preflightView",hidden).GetValue(add);
                var view=(WC.UserControl)page.Controls.OfType<ElementHost>().Single().Child;
                var list=(WC.ListBox)view.FindName("Files");Check(PumpStartupUntil(()=>list.Items.Count==1),"direct review uses offline metadata session");
                Func<string,WC.CheckBox> option=n=>(WC.CheckBox)view.FindName(n);
                Check(option("MakeFolder").IsChecked==true&&option("StartAfterAdd").IsChecked==true&&option("ExtractAfterAdd").IsChecked==false,"review reflects add dialog choices");
                WorkspaceToggle(view,option("StartAfterAdd"));WorkspaceToggle(view,option("ExtractAfterAdd"));
                Check(!auto.Checked&&extract.Checked,"review toggles update actual package inputs");
                var target=Directory.CreateDirectory(Path.Combine(root,"review-choice")).FullName;
                typeof(BatchPreflightView).GetMethod("BeginComparison",hidden).Invoke(page,new object[]{target});
                Check(PumpStartupUntil(()=>typeof(BatchPreflightView).GetField("scan",hidden).GetValue(page)==null),"finished direct review scan");
                Check(typeof(BatchPreflightView).GetField("comparison",hidden).GetValue(page)!=null,"direct review has inventory, notice="+WorkspaceText(view,"NoticeText"));
                Check(text.Text==root&&create.Checked,"comparison does not change target");
                System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Threading.SynchronizationContext());
                WorkspaceClick(view,"UseFolder");
                Check(text.Text==target&&!create.Checked&&option("MakeFolder").IsChecked==false&&WorkspaceText(view,"Destination").Contains(target),"use folder prevents nested package path and updates the actual add dialog");
                Check(PumpStartupUntil(()=>!(bool)typeof(BatchPreflightView).GetField("checkingSpace",hidden).GetValue(page)),"space check completes for the new path");
                WorkspaceClick(view,"Back");
                Check(!(bool)type.GetField("onSelectionPage",hidden).GetValue(add)&&text.Text==target&&!auto.Checked,"back retains explicit choices without queuing anything");
                add.Hide();
            }
            WF.Application.DoEvents();if(uiFailure!=null)throw uiFailure;
        }finally{WF.Application.ThreadException-=failed;System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
    }
    static readonly string[] WorkspaceLanguageCodes={"de-DE","en-US","es-ES","fr-FR","hu-HU","it-IT","pt-BR","ro-RO","ru-RU","zh-CN","zh-TW"};
    static void WorkspaceLocales() {
        var fields=new[]{"LanguageFileDisk","LanguageFileInternal","LanguageFileEnUs","culture"}.Select(n=>typeof(Language).GetField(n,shared)).ToArray();
        var saved=fields.Select(f=>f.GetValue(null)).ToArray();var context=System.Threading.SynchronizationContext.Current;
        try {
            var config=FileBacked<Configuracion>(Path.Combine(root,"locale-config.xml"));
            config.ConfigUI.Tema=ConfiguracionUI.ThemeModeType.Light;
            var folder=Path.Combine(root,"locale-empty");Directory.CreateDirectory(folder);
            using(var window=new WF.Form{ShowInTaskbar=false,StartPosition=WF.FormStartPosition.Manual,Location=new System.Drawing.Point(-30000,-30000)})
            using(var main=new PresentationMain()) {
                WorkspaceCulture("en-US");main.Config=config;
                WorkspaceSet(main,"inboxStorePath",Path.Combine(root,"locale-inbox.xml"));
                foreach(string method in new[]{"Translate","CrearMenus","InitWorkbench","InitBatchMenu","InitQuotaBanner","InitFailureBanner","InitDownloadAreaLayout","DefinirColumnas","InitNavRail"})InvokeMain(main,method);
                main.ApplyCurrentTheme();WorkspaceSet(main,"ListaPaquetes",new List<Paquete>());InvokeMain(main,"CaptureQueueTree");
                main.ClientSize=new System.Drawing.Size(692,463);main.ShowInTaskbar=false;main.StartPosition=WF.FormStartPosition.Manual;main.Location=window.Location;
                InvokeMain(main,"EnableWorkspace",false);main.Show();window.Show();
                var desktop=(WC.UserControl)main.Controls.OfType<ElementHost>().Single().Child;
                WorkspaceClick(desktop,"InboxButton");
                foreach(string code in WorkspaceLanguageCodes) {
                    WorkspaceCulture(code);Check(Language.GetCurrentLanguageCode()==code,"active WPF language "+code);
                    InvokeMain(main,"UpdateWorkspaceTheme");WorkspacePump(desktop);
                    var import=(WC.Button)desktop.FindName("ImportShares");var clear=(WC.Button)desktop.FindName("RemoveShares");
                    Check((string)import.Content==Language.GetText("Studio_Inspect").Replace("&","")&&import.IsVisible&&import.ActualWidth>45&&clear.ActualWidth>30,"compact inbox commands "+code);
                    using(var preview=new BatchPreflightView(new List<string>(),config,new Dictionary<string,URLProcessor.FileURL>(),@"D:\Downloads")) {
                        window.ClientSize=new System.Drawing.Size(622,385);var type=typeof(BatchPreflightView);
                        type.GetProperty("UseComparisonFolder",hidden).SetValue(preview,new Action<string>(p=>{}),null);
                        window.Controls.Add(preview);type.GetMethod("EnableBrowser",hidden).Invoke(preview,new object[]{config.ConfigUI});
                        var view=(WC.UserControl)preview.Controls.OfType<ElementHost>().Single().Child;
                        ReviewOptions(preview);
                        var data=new List<BatchLinkPreflight.Entry>{PreviewItem("a.mp4",2000),PreviewItem("b.img",3021)};
                        type.GetField("entries",hidden).SetValue(preview,data);type.GetMethod("BindRows",hidden).Invoke(preview,null);
                        type.GetMethod("BeginComparison",hidden).Invoke(preview,new object[]{folder});
                        Check(PumpStartupUntil(()=>type.GetField("scan",hidden).GetValue(preview)==null),"scan "+code);WorkspacePump(view);
                        Func<string,W.FrameworkElement> item=n=>(W.FrameworkElement)view.FindName(n);
                        foreach(int width in new[]{622,1024}) {
                            window.ClientSize=new System.Drawing.Size(width,width==622?385:637);WorkspacePump(view);
                            string label=code+" @ "+width;
                            foreach(string name in new[]{"Confirm","Dismiss","Back","Only","Menu","MissingOnly","Compare","Layout","Category"}) {
                                var cmd=item(name);var p=cmd.TranslatePoint(new W.Point(),view);
                                Check(cmd.IsVisible&&cmd.ActualWidth>=24&&p.X>=-1&&p.X+cmd.ActualWidth<=view.ActualWidth+1,"accessible "+name+" "+label);
                            }
                            var stats=String.Format("search={0}, match={1}, reset={2}, list={3}",item("Search").ActualWidth,item("ComparisonSummary").ActualWidth,item("ReadyOnly").ActualWidth,item("Files").ActualHeight);
                            if(width==622)Console.WriteLine("locale | "+label+" "+stats);
                            if(CaptureScreenshots&&(code=="ru-RU"||code=="de-DE"))WorkspaceRender(view,"browser-"+code+"-"+width);
                            Check(item("Search").ActualWidth>=100&&item("ComparisonSummary").ActualWidth>=86&&item("ReadyOnly").ActualWidth>=46&&item("Files").ActualHeight>=65,"usable translated controls "+label+" "+stats);
                        }
                        window.Controls.Remove(preview);
                    }
                }
                window.Hide();InvokeMain(main,"DisableWorkspace",false);main.Hide();
            }
        }finally{for(int i=0;i<saved.Length;i++)fields[i].SetValue(null,saved[i]);System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
    }

    static void WorkspacePreflight() {
        var languageFields=new[]{"LanguageFileDisk","LanguageFileInternal","LanguageFileEnUs","culture"}.Select(n=>typeof(Language).GetField(n,shared)).ToArray();
        var saved=languageFields.Select(f=>f.GetValue(null)).ToArray();var context=System.Threading.SynchronizationContext.Current;
        try {
            WorkspaceCulture("zh-CN");
            var config=FileBacked<Configuracion>(Path.Combine(root,"preflight-ui-config.xml"));
            config.ConfigUI.Tema=ConfiguracionUI.ThemeModeType.Light;
            string folder=Path.Combine(root,"local-review");Directory.CreateDirectory(Path.Combine(folder,"第一季"));
            File.WriteAllBytes(Path.Combine(folder,"第一季","01  潮汐.mkv"),new byte[5376]);
            File.WriteAllBytes(Path.Combine(folder,"第一季","02  雪线.mkv"),new byte[4130]);
            File.WriteAllBytes(Path.Combine(folder,"第一季","03  早期版本.mkv"),new byte[3290]);
            var cover=Path.Combine(folder,"封面.png");
            using(var picture=new System.Drawing.Bitmap(640,340)) {
                using(var g=System.Drawing.Graphics.FromImage(picture))g.Clear(System.Drawing.Color.Teal);
                picture.Save(cover,System.Drawing.Imaging.ImageFormat.Png);
            }
            var data=new List<BatchLinkPreflight.Entry>{PreviewItem("01  潮汐.mkv",5376,"第一季"),PreviewItem("02  雪线.mkv",4080,"第一季"),
                PreviewItem("03  林间回声.mkv",3290,"第一季"),PreviewItem("04  远岸.mkv",2781125120L,"第一季"),PreviewItem("05  云海.mkv",2446179328L,"第一季"),
                PreviewItem("06  晨雾.mkv",3012898304L,"第一季"), PreviewItem("sample.mp4",5242880L), PreviewItem("封面.png",new FileInfo(cover).Length),
                PreviewItem("花絮.zip",76544531), PreviewItem("说明.txt",901),PreviewItem("预告片.mp4",null),PreviewItem("花絮.zip",76544531)};
            data.Last().State=BatchLinkPreflight.LinkState.AlreadyQueued;
            using(var window=new WF.Form{ShowInTaskbar=false,StartPosition=WF.FormStartPosition.Manual,Location=new System.Drawing.Point(-30000,-30000),ClientSize=new System.Drawing.Size(1024,637)})
            using(var preview=new BatchPreflightView(new List<string>(),config,new Dictionary<string,URLProcessor.FileURL>(),@"D:\Downloads\山海来信")) {
                var type=typeof(BatchPreflightView);
                Action<string,object[]> run=(name,args)=>type.GetMethod(name,hidden).Invoke(preview,args);
                Func<string,object> get=name=>type.GetField(name,hidden).GetValue(preview);
                string chosen=null;
                type.GetProperty("UseComparisonFolder",hidden).SetValue(preview,new Action<string>(p=>chosen=p),null);
                window.Controls.Add(preview);run("EnableBrowser",new object[]{config.ConfigUI});
                var host=preview.Controls.OfType<ElementHost>().SingleOrDefault();
                if(host==null){Activator.CreateInstance(typeof(Main).Assembly.GetType("MegaDownloader.WorkspaceUi"),new object[]{"Preflight",config.ConfigUI});throw new Exception("Unexpected browser fallback");}
                var view=(WC.UserControl)host.Child;ReviewOptions(preview);window.Show();WorkspacePump(view);
                type.GetField("entries",hidden).SetValue(preview,data);run("BindRows",null);WorkspacePump(view);
                var list=(WC.ListBox)view.FindName("Files");
                Func<string,WC.TextBox> box=n=>(WC.TextBox)view.FindName(n);
                Func<string,WC.Button> cmd=n=>(WC.Button)view.FindName(n);
                Func<int,string,object> row=(i,n)=>list.Items[i].GetType().GetProperty(n).GetValue(list.Items[i],null);
                Check(list.Items.Count==7&&(string)row(0,"Title")=="第一季"&&cmd("Confirm").IsEnabled,"native browser starts in folder mode");
                run("ExpandPreview",new object[]{true});WorkspacePump(view);
                Check(list.Items.Count==13,"tree expands to folders and files");
                Func<int,WC.CheckBox> toggle=i=>WorkspaceVisual<WC.CheckBox>(list.ItemContainerGenerator.ContainerFromIndex(i));
                WorkspaceToggle(view,toggle(1));
                Check(!data[0].Selected&&toggle(1).IsChecked==false&&toggle(0).IsChecked==null&&
                      ((WC.CheckBox)view.FindName("SelectResults")).IsChecked==null,"a real click updates the row, folder and mixed header");
                WorkspaceToggle(view,toggle(0));
                Check(data[0].Selected&&toggle(1).IsChecked==true&&toggle(0).IsChecked==true,"mixed folder reselects children and retains bindings");
                WorkspaceToggle(view,(WC.CheckBox)view.FindName("SelectedOnly"));
                Check(list.Items.Count==12,"only selected hides unavailable entries");
                WorkspaceToggle(view,toggle(1));Check(list.Items.Count==11,"unchecking in selected-only mode immediately removes the row");
                WorkspaceClick(view,"Undo");WorkspaceToggle(view,(WC.CheckBox)view.FindName("SelectedOnly"));
                Check(list.Items.Count==13&&data[0].Selected,"undo updates the filtered tree");
                WorkspaceClick(view,"FilterToggle");box("Minimum").Text="500";box("Maximum").Text="150";run("FlushFilters",new object[]{false});
                Check(!cmd("Confirm").IsEnabled&&!cmd("Only").IsEnabled,"incorrect range blocks accidental submission");
                box("Maximum").Text="";box("Exclude").Text="sample,preview";box("Extensions").Text="mkv,mp4";
                WorkspaceClick(view,"Layout");WorkspaceClick(view,"BySize");
                Check(list.Items.Count==3&&(string)row(0,"Title")==data[5].Name&&WorkspaceText(view,"Hidden").Contains("8"),"pending text is applied before sorting with explicit hidden tally");
                WorkspaceRender(view,"browser-filter");WorkspaceClick(view,"Only");
                Check(data.Count(i=>i.Selected)==3&&data[3].Selected&&data[5].Selected,"only visible results are checked");
                WorkspaceClick(view,"Undo");Check(data.Count(i=>i.Selected)==11&&!data.Last().Selected,"undo restores eligible files");
                WorkspaceClick(view,"Reset");WorkspaceClick(view,"FilterToggle");WorkspaceClick(view,"Layout");WorkspaceClick(view,"ByName");
                run("BeginComparison",new object[]{folder});
                Check(PumpStartupUntil(()=>get("scan")==null)&&get("comparison")!=null,"metadata scan completes on UI context");WorkspacePump(view);
                Check(data.Count(i=>i.Selected)==6&&data[3].Selected&&!data[0].Selected&&!data[1].Selected&&!data[2].Selected&&!data[7].Selected&&!data[10].Selected,"only missing files checked after scan");
                Check(WorkspaceText(view,"Destination").Contains(@"D:\Downloads"),"original import target is retained: "+WorkspaceText(view,"Destination"));
                Check(((LocalComparison)get("comparison")).Root==new DirectoryInfo(folder).FullName,"inventory root has a canonical local path");
                Check(WorkspaceText(view,"ComparisonRoot")==new DirectoryInfo(folder).FullName,"scan root is distinct from import target: "+WorkspaceText(view,"ComparisonRoot")+" vs "+folder);
                run("ExpandPreview",new object[]{true});WorkspacePump(view);
                var displayPath=(WC.TextBlock)view.FindName("ComparisonRoot");var actualPath=displayPath.Text;
                if(CaptureScreenshots)displayPath.Text=@"D:\Media\山海来信";
                WorkspaceRender(view,"browser-compare");displayPath.Text=actualPath;
                Check(chosen==null&&cmd("UseFolder").IsVisible,"scan alone cannot redirect downloads");
                WorkspaceClick(view,"UseFolder");Check(chosen==actualPath,"explicit action supplies the actual comparison directory");
                var selected=data.Where(i=>i.Selected).Select(i=>i.Source).ToArray();
                run("BeginComparison",new object[]{Path.Combine(folder,"absent")});Check(PumpStartupUntil(()=>get("scan")==null),"failed scan ends");
                Check(selected.SequenceEqual(data.Where(i=>i.Selected).Select(i=>i.Source))&&!String.IsNullOrEmpty(WorkspaceText(view,"NoticeText")),"incomplete inventory never overrides prior selection");
                preview.ShowNotice("");WorkspaceClick(view,"PreviewToggle");
                list.SelectedIndex=Enumerable.Range(0,list.Items.Count).Single(i=>(string)row(i,"Title")=="封面.png");
                list.ScrollIntoView(list.SelectedItem);WorkspacePump(view);
                var image=(WC.Image)view.FindName("Thumbnail");Check(PumpStartupUntil(()=>image.Source!=null)&&((BitmapSource)image.Source).PixelWidth==384,"bounded matched local preview");
                using(File.Open(cover,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
                Check(Object.ReferenceEquals(row(list.SelectedIndex,"Thumbnail"),image.Source),"row and selected preview share a frozen thumbnail");
                var thumb=WorkspaceVisual<WC.Image>(list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex));
                Check(thumb!=null&&thumb.Source!=null&&thumb.ActualWidth>30,"visible row contains inline local artwork");
                WorkspaceClick(view,"PreviewToggle");Check(image.Source==null&&thumb.Source==null&&((System.Collections.IDictionary)get("thumbnails")).Count==0,"turning off previews releases all images");
                window.ClientSize=new System.Drawing.Size(622,385);WorkspacePump(view);
                if(CaptureScreenshots)displayPath.Text=@"D:\Media\山海来信";
                WorkspaceRender(view,"browser-small");displayPath.Text=actualPath;
                Check(list.ActualHeight>=70&&cmd("Confirm").ActualWidth>55,"compact window retains review and confirmation");
                bool confirmed=false;preview.ConfirmRequested+=(s,e)=>confirmed=true;WorkspaceClick(view,"Confirm");
                Check(confirmed&&preview.SelectedFiles.SequenceEqual(selected),"confirmation returns the same file identities in original order");
                preview.SetImporting(true);preview.ShowImportProgress(1,2,false,false);WorkspacePump(view);
                Check(!cmd("Confirm").IsEnabled&&!cmd("Back").IsEnabled&&cmd("Dismiss").IsEnabled,"import interlock");
                preview.ShowImportProgress(2,2,true,false);Check(!cmd("Dismiss").IsEnabled,"atomic commit cannot be cancelled");
                preview.SetImporting(false);WorkspaceClick(view,"ClearComparison");
                window.ClientSize=new System.Drawing.Size(1024,637);WorkspaceClick(view,"Layout");
                var large=new List<BatchLinkPreflight.Entry>();for(int i=0;i<100000;i++)large.Add(PreviewItem("Capture-"+i+".jpg",100000-i));
                type.GetField("entries",hidden).SetValue(preview,large);var watch=Stopwatch.StartNew();run("BindRows",null);WorkspaceClick(view,"BySize");
                var realized=Enumerable.Range(0,list.Items.Count).Take(200).Count(i=>list.ItemContainerGenerator.ContainerFromIndex(i)!=null);
                Console.WriteLine("browser | 100k visible + sort = "+watch.ElapsedMilliseconds+" ms | realized="+realized+" | managed MiB="+GC.GetTotalMemory(false)/1048576);
                Check(list.Items.Count==100000 && realized>0&&realized<120&&list.ItemContainerGenerator.ContainerFromIndex(90000)==null,"large projections create only a viewport of WPF elements");
                var scroller=WorkspaceVisual<WC.ScrollViewer>(list);
                var bar=WorkspaceVisual<WC.Primitives.ScrollBar>(list,b=>b.Orientation==WC.Orientation.Vertical);
                var track=WorkspaceVisual<WC.Primitives.Track>(bar);
                Check(track!=null&&track.Maximum>100000&&track.ViewportSize>0&&track.Thumb.ActualHeight>0,"custom scroll thumb uses the real page size");
                scroller.ScrollToEnd();WorkspacePump(view);
                Check(list.ItemContainerGenerator.ContainerFromIndex(99999)!=null&&track.Value>0,"end of virtualized list reachable");
                scroller.ScrollToTop();WorkspacePump(view);
                Check(list.ItemContainerGenerator.ContainerFromIndex(0)!=null&&toggle(0).IsChecked==true,"recycled checkbox reflects its new row");
                Check(!cmd("Undo").IsEnabled,"model replacement invalidates undo history");window.Hide();
            }
        }finally{for(int i=0;i<saved.Length;i++)languageFields[i].SetValue(null,saved[i]);System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
    }

    static void WorkspaceLayout(Main main,WC.UserControl view) {
        var method=typeof(Main).GetMethod("RecommendedBounds",shared);
        Func<System.Drawing.Rectangle,double,System.Drawing.Rectangle> size=(area,scale)=>(System.Drawing.Rectangle)method.Invoke(null,new object[]{area,scale});
        Check(size(new System.Drawing.Rectangle(0,0,1920,1040),1)==new System.Drawing.Rectangle(280,120,1360,800),"new recommended dimensions centered");
        foreach(var area in new[]{new System.Drawing.Rectangle(-1920,0,1920,1040),new System.Drawing.Rectangle(150,-790,1366,728),new System.Drawing.Rectangle(0,0,1024,720)}) {
            foreach(double scale in new[]{1.0,1.25,1.5,2.0}) {
                var bounds=size(area,scale);
                Check(area.Contains(bounds)&&bounds.Width<=area.Width*.92&&bounds.Height<=area.Height*.92,"recommended dimensions respect scaled monitor work area "+area+" at "+scale);
            }
        }
        var before=main.ClientSize;var minimum=main.MinimumSize;main.MinimumSize=System.Drawing.Size.Empty;
        var rail=(WC.Border)view.FindName("Rail");
        foreach(var dimensions in new[]{new[]{1360,800},new[]{1256,620},new[]{1024,620},new[]{960,540},new[]{696,464},new[]{622,385}}) {
            main.ClientSize=new System.Drawing.Size(dimensions[0],dimensions[1]);WorkspacePump(view);
            Check(WorkspaceVisual<WC.ScrollViewer>(rail)==null,"no scroll surface in the rail");
            double bottom=0;
            foreach(var name in new[]{"AddButton","Scope0","Scope1","Scope2","Scope3","Scope4","InboxButton","CollectionsButton","DriveButton","SubscriptionsButton","ScheduleButton"}) {
                var item=(WC.Button)view.FindName(name);var p=item.TranslatePoint(new W.Point(),rail);
                Check(item.IsVisible&&p.Y>=bottom-1&&item.ActualHeight>=18&&p.Y+item.ActualHeight<=rail.ActualHeight+1,"unclipped rail "+name+" at "+main.ClientSize+" y="+p.Y+" bottom="+bottom+" actual="+item.ActualHeight+" in "+rail.ActualHeight);
                bottom=p.Y+item.ActualHeight;
            }
            Check(((WC.ListBox)view.FindName("QueueList")).ActualHeight>60,"usable list at "+main.ClientSize);
            if(dimensions[0]==1256||dimensions[0]==622)WorkspaceRender(view,"desktop-"+dimensions[0]);
        }
        WorkspaceClick(view,"MenuButton");Check(rail.ActualWidth>140,"compact layout can reveal navigation text");
        WorkspaceClick(view,"MenuButton");Check(rail.ActualWidth==64,"compact layout can collapse navigation text");
        main.MinimumSize=minimum;main.ClientSize=before;WorkspacePump(view);
        WorkspaceClick(view,"ToolsButton");var menu=WorkspaceField(main,"currentMenu");
        var panel=(WC.Border)menu.GetType().GetProperty("Content").GetValue(menu,null);
        var tiles=WorkspaceVisual<WC.Primitives.UniformGrid>(panel);
        Check(tiles!=null&&tiles.Columns==2&&tiles.Children.Count==4,"four grouped tools, without duplicate navigation");
        WorkspaceRender(panel,"desktop-tools");
        var first=(WC.Button)tiles.Children[0];first.RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent,first));WorkspacePump(panel);
        Check(WorkspaceVisual<WC.Primitives.UniformGrid>(panel)==null,"tool group replaces the menu");
        var back=WorkspaceVisual<WC.Button>(panel);back.RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent,back));WorkspacePump(panel);
        Check(WorkspaceVisual<WC.Primitives.UniformGrid>(panel)==tiles,"return from tool group");((IDisposable)menu).Dispose();WorkspacePump(view);
    }
    static void WorkspaceTransferContextMenu(Main main,WC.UserControl view,WC.ListBox list) {
        Action<int,W.RoutedEvent> rightButton=(index,evt)=> {
            var row=(WC.ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index);
            Check(row!=null,"right-click target is realized");
            row.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Right){RoutedEvent=evt});
            WorkspacePump(view);
        };
        Func<WC.Primitives.Popup> popup=()=> {
            var menu=WorkspaceField(main,"currentMenu");
            return menu==null?null:(WC.Primitives.Popup)menu.GetType().GetField("flyout",hidden).GetValue(menu);
        };
        list.SelectedIndex=0;list.SelectedItems.Add(list.Items[1]);
        rightButton(0,System.Windows.Input.Mouse.PreviewMouseDownEvent);
        Check(list.SelectedItems.Count==2&&popup()==null,"right press preserves a multi-selection without opening a popup");
        rightButton(0,System.Windows.Input.Mouse.PreviewMouseUpEvent);
        Check(popup()!=null&&popup().IsOpen&&!popup().StaysOpen,"right release opens a dismissible context menu");
        Check(((System.Collections.ICollection)WorkspaceField(main,"savedDesktopSelection")).Count==2,"context commands retain the multi-selection");
        InvokeMain(main,"RefreshWorkspace",false,null);WorkspacePump(view);
        Check(popup().IsOpen,"an idle refresh leaves the context menu open");
        var surface=(WC.Border)popup().Child;
        surface.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,W.PresentationSource.FromVisual(surface),Environment.TickCount,System.Windows.Input.Key.Escape){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent});
        WorkspacePump(view);
        Check(!popup().IsOpen&&WorkspaceField(main,"savedDesktopSelection")==null,"Escape dismisses the menu and clears its command snapshot");

        rightButton(3,System.Windows.Input.Mouse.PreviewMouseDownEvent);
        Check(list.SelectedItems.Count==1&&list.SelectedIndex==3&&!popup().IsOpen,"right press selects an unselected row without opening early");
        rightButton(3,System.Windows.Input.Mouse.PreviewMouseUpEvent);
        Check(popup().IsOpen,"a subsequent quick right-click reopens the menu");
        surface=(WC.Border)popup().Child;var focus=WorkspaceVisual<WC.Button>(surface);
        Check(focus!=null&&focus.IsEnabled,"context focus command is available for the selected row");
        focus.RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent,focus));WorkspacePump(view);
        Check(WorkspaceField(main,"activeFocus")!=null&&!popup().IsOpen&&WorkspaceField(main,"savedDesktopSelection")==null,"context command executes and dismisses the menu");
        InvokeMain(main,"EndFocus");
        list.UnselectAll();
    }
    static void WorkspaceDesktop() {
        var languageFields=new[]{"LanguageFileDisk","LanguageFileInternal","LanguageFileEnUs","culture"}.Select(n=>typeof(Language).GetField(n,shared)).ToArray();
        var saved=languageFields.Select(f=>f.GetValue(null)).ToArray();var context=System.Threading.SynchronizationContext.Current;
        try {
            WorkspaceCulture("zh-CN");
            using(var main=new PresentationMain()) {
                main.Config=FileBacked<Configuracion>(Path.Combine(root,"workspace-config.xml"));
                main.Config.ConfigUI.Tema=ConfiguracionUI.ThemeModeType.Light;
                WorkspaceSet(main,"inboxStorePath",Path.Combine(root,"workspace-inbox.xml"));
                foreach(string method in new[]{"Translate","CrearMenus","InitWorkbench","InitBatchMenu","InitQuotaBanner","InitFailureBanner","InitDownloadAreaLayout","DefinirColumnas","InitNavRail"})InvokeMain(main,method);
                main.ApplyCurrentTheme();
                var queue=new List<Paquete>();
                WorkspaceSet(main,"ListaPaquetes",queue);InvokeMain(main,"CaptureQueueTree");
                main.ClientSize=new System.Drawing.Size(1360,800);main.ShowInTaskbar=false;main.StartPosition=WF.FormStartPosition.Manual;main.Location=new System.Drawing.Point(-30000,-30000);
                var startup=Stopwatch.StartNew();InvokeMain(main,"ChooseDesktop");main.Show();WF.Application.DoEvents();
                var host=main.Controls.OfType<ElementHost>().SingleOrDefault();
                if(host==null){
                    var ui=typeof(Main).Assembly.GetType("MegaDownloader.WorkspaceUi");
                    Activator.CreateInstance(ui,new object[]{"Desktop",main.Config.ConfigUI});
                    throw new Exception("WPF startup fell back unexpectedly");
                }
                var view=(WC.UserControl)host.Child;WorkspacePump(view);
                Console.WriteLine("desktop | first WPF render = "+startup.ElapsedMilliseconds+" ms | size="+view.ActualWidth+"x"+view.ActualHeight);
                Check(WorkspaceText(view,"Headline")=="传输中心"&&main.ClientRectangle==host.Bounds,"WPF owns the main content");
                WorkspaceRender(view,"desktop-empty");
                WorkspaceDirectReview(main);
                var names=new[]{"山海来信 · 第一季","设计素材与摄影原片","城市声音 · 无损音乐","摄影笔记与字幕","归档 · 2026"};
                for(int i=0;i<names.Length;i++) {
                    var package=new Paquete{Nombre=names[i],RutaLocal=@"D:\Downloads\"+names[i],Prioridad=i+1};
                    for(int j=0;j<(i==0?12:3);j++) {
                        var state=i==4||i==0&&j<2?Estado.Completado:i==0&&j==2||i==1&&j==0?Estado.Descargando:i==2?Estado.Pausado:Estado.EnCola;
                        var label=i==0?"S01E"+(j+1).ToString("00")+"  "+(new[]{"潮汐","雪线","林间回声","远岸","云海","晨雾","松涛","村落","光影","海风","岩壁","群山"})[j]+".mkv":"Collection-"+j+".zip";
                        long size=(i==0?2480L:680L)*1024*1024;
                        var file=new Fichero{NombreFichero=label,DescargaProcesada=true,RutaLocal=package.RutaLocal,FileID="Sample"+i+j,
                            PausaIndividual=i==2,EstadoDescarga=state,VelocidadKBs=state==Estado.Descargando?12800:0,TamanoBytes=size,
                            Porcentaje=state==Estado.Descargando?53.4m:state==Estado.Completado?100m:0,Prioridad=20+i*20+j};
                        file.BytesDescargados=(long)(size*file.Porcentaje/100m);
                        if(i==0&&j==2){
                            file.DatosPartes=new FileDownloader.DataPart(size,8);
                            var status=new[]{100,86,44,73,49,28,33,14};
                            for(int part=0;part<8;part++)file.DatosPartes.SetProgress(part,file.DatosPartes.ChunkList[part].Size*status[part]/100);
                        }
                        package.AgregarFichero(file);
                    }
                    package.ActualizarDatosDescarga();queue.Add(package);
                }
                var appState=typeof(Main).GetField("EstadoAplicacion",hidden);appState.SetValue(main,Enum.Parse(appState.FieldType,"Descargando"));
                var snapshot=InvokeMain(main,"BuildQueueSnapshot");InvokeMain(main,"PublishQueueOverview",snapshot);
                InvokeMain(main,"RefreshListaDescargas",true);WorkspacePump(view);
                var list=(WC.ListBox)view.FindName("QueueList");Check(list.Items.Count==5,"real package roots in WPF");
                WorkspaceTransferContextMenu(main,view,list);
                var samples=(Queue<KeyValuePair<double,double>>)WorkspaceField(main,"samples");samples.Clear();
                var time=((Stopwatch)WorkspaceField(main,"plotClock")).Elapsed.TotalSeconds;
                for(int i=0;i<96;i++)samples.Enqueue(new KeyValuePair<double,double>(time-59+i*0.61,18000+4800*Math.Sin(i*0.19)+7500*Math.Cos(i*0.08)+900*Math.Sin(i*1.9)));
                WorkspaceSet(main,"VelocidadGlobalDescarga",25600m);InvokeMain(main,"RefreshWorkspace",false,null);
                InvokeMain(main,"UpdatePlot",25600m);
                WorkspaceRender(view,"desktop-transfers");
                TimeSpan queueEta;
                Check(TimeSpan.TryParse(WorkspaceText(view,"OverallEta"),out queueEta)&&queueEta.TotalMinutes>18&&queueEta.TotalMinutes<21,"queue ETA uses a consistent clock");
                WorkspaceLayout(main,view);
                list.SelectedIndex=0;WorkspaceClick(view,"FocusButton");Check(WorkspaceField(main,"activeFocus")!=null,"focus command reaches scheduler");
                WorkspaceClick(view,"ExpandAll");Check(list.Items.Count==29,"folder expansion");
                list.SelectedIndex=3;WorkspaceClick(view,"ThemeButton");WorkspaceRender(view,"desktop-dark");
                Check(main.Config.ConfigUI.Tema==ConfiguracionUI.ThemeModeType.Dark,"live dark theme");
                Check(WorkspaceText(view,"DetailEta")=="00:01:33"&&WorkspaceText(view,"DetailSpeed")==12.5m.ToString("0.##")+" MB/s","file detail uses current speed and seconds even without a cached ETA");
                WorkspaceClick(view,"BannerAction");Check(WorkspaceField(main,"activeFocus")==null,"focus banner ends focus");
                WorkspaceClick(view,"CollectionsButton");Check(list.Items.Count==12,"collection scopes to selected package");
                var meters=(WC.Primitives.UniformGrid)view.FindName("SegmentMeters");
                Check(meters.Children.Count==8&&((WC.ProgressBar)meters.Children[0]).Value==100&&((WC.ProgressBar)meters.Children[1]).Value>85,"real chunk progress in selected file details");
                WorkspaceRender(view,"desktop-collection");
                var compareFolder=Path.Combine(root,"review-queue");Directory.CreateDirectory(compareFolder);
                var sourceFiles=queue[0].ListaFicheros;
                File.WriteAllBytes(Path.Combine(compareFolder,sourceFiles[3].NombreFichero),new byte[10]);
                sourceFiles[4].PausaIndividual=true;
                InvokeMain(main,"CompareCollectionFolder",compareFolder);
                Check(PumpStartupUntil(()=>WorkspaceField(main,"collectionScan")==null),"queue inventory scan completes");WorkspacePump(view);
                WorkspaceClick(view,"ReviewGaps");Check(list.Items.Count==11,"queue inventory isolates missing files, not conflicts");
                var gapQuery=(WC.TextBox)view.FindName("Search");gapQuery.Text="S01E05";InvokeMain(main,"ApplyDesktopSearch");
                Check(list.Items.Count==1&&!((WC.Button)view.FindName("FocusGaps")).IsEnabled,"an individually paused match cannot start a gap focus");
                gapQuery.Clear();InvokeMain(main,"ApplyDesktopSearch");
                WorkspaceClick(view,"FocusGaps");var reviewFocus=(DownloadFocus)WorkspaceField(main,"activeFocus");
                Check(reviewFocus!=null&&!reviewFocus.Includes(sourceFiles[0])&&!reviewFocus.Includes(sourceFiles[3])&&!reviewFocus.Includes(sourceFiles[4])&&reviewFocus.Includes(sourceFiles[5]),"prioritize eligible missing transfers only");
                Check(sourceFiles[4].PausaIndividual&&sourceFiles[0].EstadoDescarga==Estado.Completado&&sourceFiles.Count==12,"inventory never resets existing tasks or changes manual pauses");
                WorkspaceRender(view,"desktop-gaps");WorkspaceClick(view,"BannerAction");WorkspaceClick(view,"CloseReview");Check(list.Items.Count==12,"dismiss inventory restores all files");
                WorkspaceClick(view,"NextCollection");Check(list.Items.Count==3,"next collection");
                WorkspaceClick(view,"Scope0");var search=(WC.TextBox)view.FindName("Search");search.Text="S01E03";InvokeMain(main,"ApplyDesktopSearch");
                Check(list.Items.Count==2,"search across packages shows matching child");
                list.SelectedIndex=1;
                Check(Object.ReferenceEquals(typeof(Main).GetProperty("SelectedTransfer",hidden).GetValue(main,null),queue[0].ListaFicheros[2]),"commands target the actual visible file");
                search.Text="S01E06";InvokeMain(main,"ApplyDesktopSearch");
                Check(list.Items.Count==2&&list.SelectedIndex==-1&&typeof(Main).GetProperty("SelectedTransfer",hidden).GetValue(main,null)==null,"a hidden selection is never replaced by an unrelated command target");
                WorkspaceClick(view,"ClearSearch");InvokeMain(main,"ApplyDesktopSearch");WorkspaceClick(view,"DensityButton");
                var store=(LinkInbox)WorkspaceField(main,"inboxStore");store.Collect(new[]{"https://mega.nz/file/Abcd1234#"+new string('c',43)});
                store.Items[0].Inspect(new[]{PreviewItem("风景摄影精选.zip",1468006400)});
                var share=store.Items[0];share.Favorite=true;
                var failure=new LinkInbox.Item{Status=LinkInbox.LinkStatus.Unavailable};
                var cancel=new System.Threading.CancellationToken(true);
                WorkspaceSet(main,"inboxCurrent",share);
                InvokeMain(main,"FinishInboxCheck",store,share,failure,cancel);
                Check(share.Status==LinkInbox.LinkStatus.Ready,"cancelled checks cannot change stored status");
                InvokeMain(main,"FinishInboxCheck",store,share,failure,System.Threading.CancellationToken.None);
                Check(share.Status==LinkInbox.LinkStatus.Unavailable&&share.Total==1468006400&&share.Title=="风景摄影精选.zip","temporary failures keep the last good summary");
                WorkspaceSet(main,"inboxChecking",true);
                string common="https://mega.nz/folder/AFolder1#"+new string('e',22);
                var incoming=new List<string>{common,common+"/folder/Child123","https://mega.nz/file/Abcd1235#"+new string('b',43)};
                Check((bool)InvokeMain(main,"CollectInboxLinks",incoming,true)&&store.Items.Count==4,"manual collection stores all valid links before resolution");
                WorkspaceSet(main,"inboxChecking",false);((HashSet<LinkInbox.Item>)WorkspaceField(main,"inboxRecheck")).Clear();
                store.Items[0].Title="山海来信 · 第一季";store.Items[0].Status=LinkInbox.LinkStatus.Ready;store.Items[0].Total=31203524608L;store.Items[0].Count=12;
                store.Items[1].Inspect(new[]{PreviewItem("特别篇.mkv",2305216000L)});store.Items[1].Title="山海来信 · 特别篇";store.Items[1].Favorite=true;
                store.Items[2].Title=store.Items[2].Url;
                WorkspaceClick(view,"InboxButton");var shares=(WC.ListBox)view.FindName("Shares");
                Check(shares.Items.Count==4&&shares.Items.Cast<object>().All(s=>!((string)s.GetType().GetProperty("Name").GetValue(s,null)).Contains("mega.nz")),"inbox titles conceal raw links");
                store.Items[2].Title="城市漫步 · 原声集.flac";shares.SelectedIndex=0;InvokeMain(main,"RefreshInbox");
                Check(shares.SelectedIndex==0&&((WC.Button)view.FindName("ImportShares")).IsEnabled,"refresh retains import selection");
                WorkspaceRender(view,"desktop-inbox");WorkspaceClick(view,"FavoritesOnly");Check(shares.Items.Count==2,"favorites filter");
                WorkspaceClick(view,"FavoritesOnly");Check(shares.Items.Count==4,"clear favorite filter");
                var removed=store.Items[0];WorkspaceSet(main,"inboxCurrent",removed);store.RemoveAndSave(new[]{removed});
                InvokeMain(main,"FinishInboxCheck",store,removed,failure,System.Threading.CancellationToken.None);
                Check(removed.Status==LinkInbox.LinkStatus.Ready&&shares.Items.Count==3,"late metadata cannot resurrect deleted links");
                WorkspaceClick(view,"Scope0");main.ClientSize=new System.Drawing.Size(696,464);WorkspacePump(view);WorkspaceRender(view,"desktop-small");
                Check(((W.FrameworkElement)view.FindName("Rail")).ActualWidth==64&&((W.FrameworkElement)view.FindName("AddButton")).IsVisible,"compact navigation still permits import");
                var big=new Paquete{Nombre="Photos",Prioridad=10,RutaLocal=@"D:\Photos"};
                for(int i=0;i<10000;i++)big.AgregarFichero(new Fichero{NombreFichero="Sample-"+i.ToString("00000")+".jpg",DescargaProcesada=true,
                    FileID="Photo"+i,TamanoBytes=1024,EstadoDescarga=Estado.EnCola,Prioridad=i});
                big.ActualizarDatosDescarga();queue.Add(big);
                try {
                    var timer=Stopwatch.StartNew();InvokeMain(main,"PublishQueueOverview",InvokeMain(main,"BuildQueueSnapshot"));
                    InvokeMain(main,"RefreshListaDescargas",true);list.SelectedIndex=list.Items.Count-1;WorkspaceClick(view,"CollectionsButton");
                    Check(list.Items.Count==10000&&list.ItemContainerGenerator.ContainerFromIndex(8888)==null,"10k collection virtualizes the queue");
                    var rows=list.ItemsSource;var target=list.Items[8800];list.SelectedItem=target;list.ScrollIntoView(target);WorkspacePump(view);
                    var elapsed=timer.ElapsedMilliseconds;timer.Restart();
                    for(int i=0;i<5;i++)InvokeMain(main,"RefreshWorkspace",false,null);
                    WorkspacePump(view);
                    Check(Object.ReferenceEquals(rows,list.ItemsSource)&&Object.ReferenceEquals(list.SelectedItem,target)&&list.ItemContainerGenerator.ContainerFromIndex(8800)!=null,"idle refresh retains the visible items, selection and scroll position");
                    Console.WriteLine("desktop | 10k load + navigate = "+elapsed+" ms | 5 refreshes = "+timer.ElapsedMilliseconds+" ms");
                    search.Text="Sample-08456";InvokeMain(main,"ApplyDesktopSearch");
                    Check(list.Items.Count==1&&list.SelectedIndex==-1,"10k collection narrows without changing the command target");
                    search.Clear();WorkspaceClick(view,"Scope0");
                }finally{
                    queue.Remove(big);InvokeMain(main,"PublishQueueOverview",InvokeMain(main,"BuildQueueSnapshot"));InvokeMain(main,"RefreshListaDescargas",true);
                    foreach(var file in big.ListaFicheros)file.Dispose();
                }
                WorkspaceClick(view,"ToolsButton");
                var panelMenu=WorkspaceField(main,"currentMenu");
                var classic=WorkspaceVisual<WC.Button>((WC.Border)panelMenu.GetType().GetProperty("Content").GetValue(panelMenu,null),b=>b.Name=="ClassicButton");
                Check(classic!=null,"classic command available from tools");classic.RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent,classic));WF.Application.DoEvents();Check(!main.Controls.OfType<ElementHost>().Any()&&main.MainMenuStrip.Visible,"classic fallback restores native controls");
                InvokeMain(main,"EnableWorkspace",false);Check(main.Controls.OfType<ElementHost>().Count()==1,"modern re-entry");
                InvokeMain(main,"DisableWorkspace",false);main.Hide();
                foreach(var package in queue)foreach(var item in package.ListaFicheros)item.Dispose();
            }
        }finally{for(int i=0;i<saved.Length;i++)languageFields[i].SetValue(null,saved[i]);System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
    }
}
