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
    static void WorkspacePageLocales(Main main) {
        var assembly=typeof(Main).Assembly;
        var browserType=assembly.GetType("MegaDownloader.MegaDriveForm",true);
        var reportType=assembly.GetType("MegaDownloader.MegaDriveSubscriptionsForm",true);
        var serviceType=assembly.GetType("MegaDownloader.MegaAccountService",true);
        var service=Activator.CreateInstance(serviceType,hidden,null,new object[]{Path.Combine(root,"workspace-compact-account")},null);
        var clipped=new List<string>();
        foreach(var code in WorkspaceLanguageCodes) {
            WorkspaceCulture(code);
            using(var report=(WF.Form)Activator.CreateInstance(reportType,hidden,null,new object[]{null,service,null,null},null)) {
                var view=ShowWorkspacePage(report,main);
                report.Size=report.MinimumSize;WorkspacePump(view);
                CheckPageControls(view,code,"SubscriptionSource","EditSubscription","RefreshSubscriptions","CheckAll","CheckFolder","SelectPending","ClearSelection","QueueReport","CloseSubscriptions");
                Check(((WC.ComboBox)view.FindName("SubscriptionSource")).ActualWidth>=135,"subscription source fits "+code);
                var fileHeight=((WC.ListBox)view.FindName("SubscriptionFiles")).ActualHeight;
                var folderHeight=((WC.ListBox)view.FindName("SubscriptionFolders")).ActualHeight;
                Console.WriteLine("Subscription rows "+code+" "+folderHeight+" / "+fileHeight);
                if(fileHeight<66||folderHeight<48)clipped.Add(code+" "+folderHeight+"/"+fileHeight);
                if(CaptureScreenshots&&(code=="ru-RU"||code=="de-DE"||code=="zh-CN"))WorkspaceRender(view,"subscriptions-small-"+code);
                report.Hide();
            }
            using(var browser=(WF.Form)Activator.CreateInstance(browserType,hidden,null,new object[]{null,main.Config,service,null},null)) {
                var view=ShowWorkspacePage(browser,main);
                ((WC.Button)view.FindName("CheckFolder")).Visibility=W.Visibility.Visible;
                browser.Size=browser.MinimumSize;WorkspacePump(view);
                CheckPageControls(view,code,"MegaDriveSource","MegaDriveAccount","Favorites","CheckFolder","MegaDriveSearch","MegaDriveScope","MegaDriveType","SortDrive","CloseDrive","DriveSelection","ReviewDrive","DownloadDrive");
                Check(((WC.ComboBox)view.FindName("MegaDriveSource")).ActualWidth>=138&&((WC.ListBox)view.FindName("DriveFiles")).ActualHeight>=82,"usable drive at minimum size "+code);
                if(CaptureScreenshots&&(code=="ru-RU"||code=="de-DE"))WorkspaceRender(view,"drive-small-"+code);
                browser.Hide();
            }
            using(var settings=new Configuration{MainForm=main,Config=main.Config}) {
                var view=ShowWorkspacePage(settings,main);
                settings.Size=settings.MinimumSize;WorkspacePump(view);
                CheckPageControls(view,code,"SettingsSearch","SettingsSection0","SettingsSection6","txtRuta","SettingsSave","SettingsCancel");
                if(CaptureScreenshots&&(code=="ru-RU"||code=="de-DE"||code=="zh-CN"))WorkspaceRender(view,"settings-small-"+code);
                settings.Hide();
            }
        }
        Check(clipped.Count==0,"usable report lists "+String.Join(", ",clipped));
    }
    static void CheckPageControls(W.FrameworkElement view,string code,params string[] names) {
        foreach(string name in names) {
            var control=(W.FrameworkElement)view.FindName(name);
            var pt=control.TranslatePoint(new W.Point(),view);
            Check(control.IsVisible&&control.ActualWidth>=34&&control.ActualHeight>=20&&pt.X>=-1&&pt.Y>=-1&&pt.X+control.ActualWidth<=view.ActualWidth+1&&pt.Y+control.ActualHeight<=view.ActualHeight+1,
                "reachable "+code+" "+name+" at "+pt+" "+control.RenderSize+" within "+view.RenderSize);
        }
    }
    static void WorkspaceCloud(Main main) {
        var assembly=typeof(Main).Assembly;
        var browserType=assembly.GetType("MegaDownloader.MegaDriveForm",true);
        var serviceType=assembly.GetType("MegaDownloader.MegaAccountService",true);
        var service=Activator.CreateInstance(serviceType,hidden,null,new object[]{Path.Combine(root,"workspace-drive-account")},null);
        var snapshot=MakeDriveFixture();
        var config=main.Config;
        using(var form=(System.Windows.Forms.Form)Activator.CreateInstance(browserType,hidden,null,new object[]{null,config,service,null},null)) {
            var view=ShowWorkspacePage(form,main);
            var fixtureEmail="drive@example.invalid";
            var entry=SeedMegaAccount(service,fixtureEmail,"示例账号",false);
            var accountStatus=entry.GetType().GetField("Value",hidden).GetValue(entry);
            var accountSelector=(System.Windows.Forms.ComboBox)form.Controls.Find("MegaDriveAccount",true).Single();
            var choiceType=browserType.GetNestedType("AccountChoice",BindingFlags.NonPublic);
            browserType.GetField("changingAccount",hidden).SetValue(form,true);
            accountSelector.Items.Add(Activator.CreateInstance(choiceType,hidden,null,new[]{accountStatus},null));
            accountSelector.SelectedIndex=0;
            browserType.GetField("changingAccount",hidden).SetValue(form,false);
            var preferences=serviceType.GetMethod("GetDrivePreferences",hidden).Invoke(service,new object[]{fixtureEmail});
            var driveType=browserType.GetNestedType("AccountDrive",BindingFlags.NonPublic);
            var drive=Activator.CreateInstance(driveType,hidden,null,new[]{preferences},null);
            driveType.GetField("Snapshot",hidden).SetValue(drive,snapshot);
            browserType.GetField("drive",hidden).SetValue(form,drive);
            browserType.GetField("currentEmail",hidden).SetValue(form,fixtureEmail);
            browserType.GetMethod("Navigate",hidden).Invoke(form,new object[]{2UL,null});WorkspacePump(view);
            var list=(WC.ListBox)view.FindName("DriveFiles");
            var filter=(WC.ComboBox)view.FindName("MegaDriveType");
            Check(list.Items.Count==3&&filter.IsEnabled,"drive snapshot visible");
            WorkspaceRender(view,"drive");filter.SelectedIndex=1;WorkspacePump(view);
            Check(list.Items.Count==2,"video filter with folders");
            browserType.GetMethod("SelectVisible",hidden).Invoke(form,new object[]{true});WorkspaceClick(view,"ReviewDrive");
            Check(list.Items.Count==1&&WorkspaceVisual<WC.CheckBox>(list).IsChecked==true,"review actual selection");
            WorkspaceClick(view,"ReviewDrive");filter.SelectedIndex=0;WorkspacePump(view);
            ((WC.TextBox)view.FindName("MegaDriveSearch")).Text="剪辑";
            ((WC.ComboBox)view.FindName("MegaDriveScope")).SelectedIndex=1;WorkspacePump(view);
            Check(list.Items.Count==2,"search across drive");
            form.ClientSize=new System.Drawing.Size(700,455);WorkspaceRender(view,"drive-small");form.Hide();
        }
        var plan=snapshot.GetType().GetMethod("PlanDownload",hidden).Invoke(snapshot,new object[]{new[]{4UL,5UL,7UL},null});
        var confirmType=assembly.GetType("MegaDownloader.MegaDriveDownloadForm",true);
        using(var confirm=(WF.Form)Activator.CreateInstance(confirmType,hidden,null,new object[]{plan,"课程素材",config.RutaDefecto,new[]{4UL}},null)) {
            var view=ShowWorkspacePage(confirm,main);
            var files=(WC.ListBox)view.FindName("DrivePreview");
            Check(files.Items.Count==3,"selected drive items");
            var skip=(WC.CheckBox)view.FindName("MegaDriveSkipQueued");
            if(skip.IsChecked!=true)WorkspaceToggle(view,skip);
            var confirmed=confirmType.GetProperty("ConfirmedPlan",hidden).GetValue(confirm,null);
            Check((decimal)confirmed.GetType().GetField("TotalBytes",hidden).GetValue(confirmed)==3072M,"drive confirmation updates skip plan");
            WorkspaceRender(view,"drive-confirm");confirm.Hide();
        }
        var subType=assembly.GetType("MegaDownloader.MegaDriveSubscription",true);
        var fileType=assembly.GetType("MegaDownloader.MegaDriveSubscriptionFile",true);
        Action<object,string,object> set=(o,k,v)=>o.GetType().GetProperty(k).SetValue(o,v,null);
        var reports=(System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(subType));
        for(int i=0;i<2;i++) {
            var subscription=Activator.CreateInstance(subType,true);reports.Add(subscription);
            set(subscription,"Folder",(ulong)(i+1));set(subscription,"Name",i==0?"工作资料":"城市影像");
            set(subscription,"Destination",config.RutaDefecto);set(subscription,"Extensions","mp4, jpg");
            set(subscription,"PublicShareUrl","https://mega.nz/folder/Sample01#"+new string('a',22));
            set(subscription,"LastCheckedUtc",DateTime.UtcNow);set(subscription,"CheckMinutes",540);
            var files=(System.Collections.IList)subType.GetProperty("Files").GetValue(subscription,null);
            for(int n=0;n<3-i;n++) {
                var file=Activator.CreateInstance(fileType,true);files.Add(file);set(file,"Handle",(ulong)(n+2));
                set(file,"Name",new[]{"山路.mp4","长焦样片.jpg","街角.jpg"}[n]);set(file,"RelativePath","镜头");set(file,"Bytes",(long)(4096*(n+1)));
                set(file,"Status",Enum.ToObject(fileType.GetProperty("Status").PropertyType,n));
            }
        }
        var editType=assembly.GetType("MegaDownloader.MegaDriveSubscriptionSettingsForm",true);
        using(var edit=(WF.Form)Activator.CreateInstance(editType,hidden,null,new object[]{reports[0]},null)) {
            var view=ShowWorkspacePage(edit,main);
            Check(((WC.ComboBox)view.FindName("CheckTimeHour")).SelectedIndex==9,"daily check time");
            var daily=(WC.CheckBox)view.FindName("Daily");WorkspaceToggle(view,daily);
            Check(!((WC.ComboBox)view.FindName("CheckTimeHour")).IsEnabled,"time disabled for manual check");
            WorkspaceToggle(view,daily);((WC.ComboBox)view.FindName("QueueMode")).SelectedIndex=1;
            Check(((WF.RadioButton)editType.GetField("automatic",hidden).GetValue(edit)).Checked,"queue mode reaches draft");
            WorkspaceRender(view,"subscription-edit");edit.Hide();
        }
        var reportType=assembly.GetType("MegaDownloader.MegaDriveSubscriptionsForm",true);
        using(var report=(WF.Form)Activator.CreateInstance(reportType,hidden,null,new object[]{null,service,null,null},null)) {
            var view=ShowWorkspacePage(report,main);
            reportType.GetMethod("ShowReports",hidden).Invoke(report,new object[]{reports,1UL});
            reportType.GetMethod("UpdateActions",hidden).Invoke(report,null);WorkspacePump(view);
            var folders=(WC.ListBox)view.FindName("SubscriptionFolders");var files=(WC.ListBox)view.FindName("SubscriptionFiles");
            Check(files.Items.Count==3&&folders.SelectedIndex==0,"report follows selection");
            WorkspaceClick(view,"SelectPending");
            var queue=(WC.Button)view.FindName("QueueReport");Check(queue.IsEnabled&&WorkspaceVisual<WC.CheckBox>(files).IsChecked==true,"pending files selected");
            WorkspaceRender(view,"subscriptions");folders.SelectedIndex=1;WorkspacePump(view);
            Check(files.Items.Count==2&&!queue.IsEnabled,"selection resets for different public folder");
            files.SelectedIndex=1;WorkspacePump(view);
            var check=WorkspaceVisual<WC.CheckBox>(files.ItemContainerGenerator.ContainerFromIndex(0));WorkspaceToggle(view,check);
            Check(files.SelectedIndex==0,"a single click checks and selects a different row");
            Check(queue.IsEnabled&&check.IsChecked==true,"check a pending file");WorkspaceClick(view,"ClearSelection");
            Check(!queue.IsEnabled&&check.IsChecked==false,"clear updates visible rows");report.Hide();
        }
    }
}
