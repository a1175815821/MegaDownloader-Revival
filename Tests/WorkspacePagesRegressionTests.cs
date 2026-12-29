using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Windows.Forms.Integration;
using W=System.Windows;
using WC=System.Windows.Controls;
using WF=System.Windows.Forms;
using MegaDownloader;

public partial class RegressionTests {
    static void PrepareWorkspacePage(WF.Form dialog, WF.Form parent) {
        var type=typeof(Main).Assembly.GetType("MegaDownloader.WorkspaceDialog",true);
        type.GetMethod("Prepare",BindingFlags.Static|BindingFlags.Public).MakeGenericMethod(dialog.GetType()).Invoke(null,new object[]{dialog,parent});
    }
    static WC.UserControl ShowWorkspacePage(WF.Form dialog, WF.Form parent) {
        dialog.ShowInTaskbar=false;dialog.StartPosition=WF.FormStartPosition.Manual;
        dialog.Location=new System.Drawing.Point(-30000,-30000);dialog.Opacity=0;
        PrepareWorkspacePage(dialog,parent);
        dialog.Show();WF.Application.DoEvents();
        var host=dialog.Controls.OfType<ElementHost>().Single(h=>h.Name=="WorkspacePage");
        var view=(WC.UserControl)host.Child;WorkspacePump(view);
        Check(view.IsVisible&&host.Bounds==dialog.ClientRectangle,"WPF owns dialog "+dialog.GetType().Name);
        Check(!dialog.Controls.Cast<WF.Control>().Any(c=>c.Visible&&c!=host),"no classic widgets showing on "+dialog.GetType().Name);
        return view;
    }
    static void WorkspaceEntryPages(Main main) {
        var assembly=typeof(Main).Assembly;var config=main.Config;
        using(var add=new AddLinks{Main=main,Config=config}) {
            var session=new PreflightSession((url,token)=>new List<BatchLinkPreflight.Entry>{new BatchLinkPreflight.Entry{
                Source=new URLProcessor.FileURL(url,""),State=BatchLinkPreflight.LinkState.Ready,SizeBytes=15000,Name="photo.png",Selected=true}});
            typeof(AddLinks).GetField("preflightSession",hidden).SetValue(add,session);
            var view=ShowWorkspacePage(add,main);var field=(WC.TextBox)view.FindName("LinkEditor");
            WorkspaceRender(view,"add-links");WorkspaceClick(view,"SelectFiles");Check(WorkspaceText(view,"PageNotice").Length>0,"empty input feedback");
            var links=new[]{"https://mega.nz/file/Entry001#"+new string('a',43),"https://mega.nz/file/Entry002#"+new string('b',43)};
            add.AgregarEnlaces(String.Join(Environment.NewLine,links),true,true,true);WorkspacePump(view);
            var original=add.HiddenLinks;var tokens=original.Split(new[]{Environment.NewLine},StringSplitOptions.RemoveEmptyEntries);
            Check(tokens.Length==2&&!field.Text.Contains("mega.nz"),"hidden placeholders only");
            field.Select(0,field.Text.IndexOf('\n')+1);field.SelectedText="";WorkspacePump(view);
            Check(add.HiddenLinks==tokens[1],"deleting first masked entry keeps the second");
            field.Undo();WorkspacePump(view);Check(add.HiddenLinks==original,"undo restores exactly the previous masked links");
            add.AgregarEnlaces(links[0],true,true,false);WorkspaceClick(view,"SelectFiles");
            var page=(BatchPreflightView)typeof(AddLinks).GetField("preflightView",hidden).GetValue(add);
            var browser=(WC.UserControl)page.Controls.OfType<ElementHost>().Single().Child;
            Check(PumpStartupUntil(()=>((WC.ListBox)browser.FindName("Files")).Items.Count==1)&&!view.IsVisible&&browser.IsVisible,"real WPF input to file selection");
            WorkspaceClick(browser,"Back");Check(view.IsVisible&&!page.Visible&&field.Text==links[0]&&add.Controls.OfType<ElementHost>().Single().Visible,"back returns to WPF draft input="+view.IsVisible+" browser="+browser.IsVisible+" chars="+field.Text.Length+" expected="+links[0].Length+" classic="+add.Controls.Find("txtLinks",true).First().Text.Length);add.Hide();
        }
        using(var file=new Fichero{NombreFichero="城市散步.mp4",RutaLocal=@"D:\Downloads",TamanoBytes=310000000,LinkVisible=false,EstadoDescarga=Estado.EnCola})
        using(var props=new PropiedadesDescarga{Descarga=file}) {
            var view=ShowWorkspacePage(props,main);WorkspaceRender(view,"properties");
            Check(((WC.TextBox)view.FindName("txtUrl")).Text==Fichero.HIDDEN_LINK_DESC,"hidden URL never becomes visible in properties");props.Hide();
        }
        var dialogType=assembly.GetType("MegaDownloader.MegaAccountForm",true);
        using(var login=(WF.Form)Activator.CreateInstance(dialogType,true)) {
            var view=ShowWorkspacePage(login,main);
            Check(view.FindName("MegaAccountPassword") is WC.PasswordBox&&((WC.CheckBox)view.FindName("MegaAccountRemember")).IsChecked==false,"masked login with opt-in session");
            WorkspaceRender(view,"account-login");dialogType.GetMethod("SetMfa",hidden).Invoke(login,new object[]{true});WorkspacePump(view);
            Check(((WC.PasswordBox)view.FindName("MegaAccountCode")).IsVisible,"MFA challenge reveal");login.Hide();
        }
        var serviceType=assembly.GetType("MegaDownloader.MegaAccountService",true);var service=serviceType.GetField("Current",shared).GetValue(null);
        var accounts=(System.Collections.IList)serviceType.GetField("accounts",hidden).GetValue(service);
        var first=SeedMegaAccount(service,"first@example.invalid","示例账号",true,remaining:2684354560);
        var second=SeedMegaAccount(service,"second@example.invalid","摄影项目",false);
        try {
            using(var manager=(WF.Form)Activator.CreateInstance(dialogType,true)) {
                var view=ShowWorkspacePage(manager,main);var choice=(WC.ComboBox)view.FindName("MegaAccountRoster");
                Check(choice.Items.Count==2,"two sample accounts shown");choice.SelectedIndex=1;WorkspacePump(view);
                Check(((WC.TextBox)view.FindName("MegaAccountAlias")).Text=="摄影项目","change active account in editor");WorkspaceRender(view,"account-manage");manager.Hide();
            }
        }finally{accounts.Remove(first);accounts.Remove(second);}
    }
    static void WorkspacePages() {TestWorkspacePages(WorkspaceSettingsAndEntry);}
    static void TestWorkspacePages(Action<Main> run) {
        var fields=new[]{"LanguageFileDisk","LanguageFileInternal","LanguageFileEnUs","culture"}.Select(n=>typeof(Language).GetField(n,shared)).ToArray();
        var saved=fields.Select(f=>f.GetValue(null)).ToArray();var context=System.Threading.SynchronizationContext.Current;
        Exception failure=null;System.Threading.ThreadExceptionEventHandler failed=(sender,e)=>{failure=e.Exception;Console.WriteLine(e.Exception);};
        WF.Application.ThreadException+=failed;
        try {
            WorkspaceCulture("zh-CN");
            using(var main=new PresentationMain()) {
                var config=FileBacked<Configuracion>(Path.Combine(root,"pages.xml"));main.Config=config;
                config.ConfigUI.Tema=ConfiguracionUI.ThemeModeType.Dark;config.RutaDefecto=@"D:\Downloads";
                WorkspaceSet(main,"inboxStorePath",Path.Combine(root,"pages-inbox.xml"));
                foreach(string method in new[]{"Translate","CrearMenus","InitWorkbench","InitBatchMenu","InitQuotaBanner","InitFailureBanner","InitDownloadAreaLayout","DefinirColumnas","InitNavRail"})InvokeMain(main,method);
                main.ApplyCurrentTheme();WorkspaceSet(main,"ListaPaquetes",new List<Paquete>());InvokeMain(main,"CaptureQueueTree");
                main.ShowInTaskbar=false;main.StartPosition=WF.FormStartPosition.Manual;main.Location=new System.Drawing.Point(-30000,-30000);
                InvokeMain(main,"EnableWorkspace",false);main.Show();WF.Application.DoEvents();
                run(main);
                Check(failure==null,"no page errors "+failure);
                InvokeMain(main,"DisableWorkspace",false);main.Hide();
            }
        }finally{WF.Application.ThreadException-=failed;for(int i=0;i<saved.Length;i++)fields[i].SetValue(null,saved[i]);System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
    }
    static void WorkspaceSettingsAndEntry(Main main) {
        var config=main.Config;
        using(var settings=new Configuration{MainForm=main,Config=config}) {
            var view=ShowWorkspacePage(settings,main);
            var path=(WC.TextBox)view.FindName("txtRuta");
            Check(path.Text==config.RutaDefecto,"download path loaded");WorkspaceRender(view,"settings-general");path.Text=@"D:\Draft";
            var accent=(WC.ComboBox)view.FindName("AccentChoice");var originalAccent=view.Resources["Solid"].ToString();accent.SelectedIndex=1;WorkspacePump(view);
            Check(view.Resources["Solid"].ToString()!=originalAccent&&config.ConfigUI.Accent=="Rose","accent previews locally without committing settings");
            Check(config.RutaDefecto==@"D:\Downloads","draft is not committed");
            Action<string> search=q=>{
                ((WC.TextBox)view.FindName("SettingsSearch")).Text=q;
                typeof(Configuration).GetMethod("SearchSettings",hidden).Invoke(settings,null);WorkspacePump(view);
            };
            search(Language.GetText("Studio_Jade"));
            var marked=(WC.TextBlock)typeof(Configuration).GetField("searchMark",hidden).GetValue(settings);
            Check(marked!=null&&marked.Text==Language.GetText("Studio_Accent")&&marked.Background!=null,"WPF-only color option highlights its label");
            search("Draft");
            Check(marked.Background==null&&WorkspaceText(view,"PageNotice")==Language.GetText("UI_NoMatches"),"clear highlight and never search drafts");
            Check(!(bool)typeof(Configuration).GetField("elcAccountsLoaded",hidden).GetValue(settings),"searching settings leaves account records unloaded");
            ((WC.TextBox)view.FindName("SettingsSearch")).Clear();
            for(int i=1;i<=6;i++) {
                WorkspaceClick(view,"SettingsSection"+i);
                Check(((WC.StackPanel)view.FindName("PageStack")).ActualHeight>90,"settings content "+i);
                WorkspaceRender(view,"settings-"+i);
            }
            search("代理");
            var proxy=(WC.CheckBox)view.FindName("chkProxy");var password=(WC.PasswordBox)view.FindName("txtProxyPassword");
            Check(proxy.IsVisible&&proxy.IsChecked==password.IsEnabled,"proxy search finds network page");
            WorkspaceToggle(view,proxy);Check(proxy.IsChecked==password.IsEnabled,"proxy field enablement");
            password.Password="test-password-nonsearchable";search(password.Password);
            Check(WorkspaceText(view,"PageNotice")==Language.GetText("UI_NoMatches"),"search does not index secrets");
            ((WC.TextBox)view.FindName("SettingsSearch")).Clear();
            WorkspaceClick(view,"SettingsSection2");var schedule=(WC.ComboBox)view.FindName("SubscriptionDefaultSchedule");
            schedule.SelectedIndex=2;WorkspacePump(view);
            var minute=(WC.ComboBox)view.FindName("SubscriptionDefaultTimeMinute");Check(minute.IsVisible&&minute.IsEnabled,"daily time displayed");minute.SelectedIndex=27;
            Check(((WF.DateTimePicker)typeof(Configuration).GetField("subscriptionDefaultTime",hidden).GetValue(settings)).Value.Minute==27,"subscription time written to draft");
            settings.ClientSize=new System.Drawing.Size(647,442);WorkspacePump(view);WorkspaceRender(view,"settings-small");
            typeof(Configuration).GetMethod("PrepareForReopen",hidden).Invoke(settings,null);
            PrepareWorkspacePage(settings,main);WorkspacePump(view);
            Check(accent.SelectedIndex==0&&view.Resources["Solid"].ToString()==originalAccent&&path.IsVisible&&path.Text==config.RutaDefecto&&proxy.IsChecked==config.UsarProxy,"reopening resets abandoned draft");
            typeof(Configuration).GetMethod("SelectSubscriptionPage",hidden).Invoke(settings,null);PrepareWorkspacePage(settings,main);WorkspacePump(view);
            Check(schedule.IsVisible,"subscription shortcut opens correct WPF page");settings.Hide();
        }
        using(var schedule=new DownloadScheduleForm(new DownloadScheduleSettings{Enabled=true,Daily=true,StartMinute=60,EndMinute=120,OnceStart=DateTime.Today,OnceEnd=DateTime.Today.AddDays(1)})) {
            var view=ShowWorkspacePage(schedule,main);WorkspaceClick(view,"Once");
            Check(((WC.DatePicker)view.FindName("StartDate")).IsVisible,"one-time schedule includes a date");
            WorkspaceRender(view,"schedule-once");
            var date=(WC.DatePicker)view.FindName("StartDate");date.IsDropDownOpen=true;WorkspacePump(view);
            var popup=(WC.Primitives.Popup)date.Template.FindName("PART_Popup",date);
            Check(popup.IsOpen&&popup.Child!=null,"date picker opens a calendar");
            WorkspaceRender((W.FrameworkElement)popup.Child,"schedule-calendar",100,100);
            date.IsDropDownOpen=false;date.SelectedDate=DateTime.Today.AddDays(4);WorkspacePump(view);
            WorkspaceClick(view,"Daily");((WC.ComboBox)view.FindName("StartTimeMinute")).SelectedIndex=14;
            WorkspaceClick(view,"ScheduleSave");Check(schedule.Settings.Daily&&schedule.Settings.StartMinute==74&&schedule.Settings.OnceStart.Date==DateTime.Today.AddDays(4),"daily settings validated and saved");
        }
        WorkspaceEntryPages(main);
    }
}
