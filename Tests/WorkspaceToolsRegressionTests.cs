using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms.Integration;
using WC=System.Windows.Controls;
using WF=System.Windows.Forms;
using MegaDownloader;
using MegaDownloader.Stegano;

public partial class RegressionTests {
    static void WorkspaceTools(Main main) {
        using(var about=new Credits()) {
            var view=ShowWorkspacePage(about,main);
            Check(((WC.Button)view.FindName("ProjectSite")).ToolTip.ToString().Contains("2.7.0"),"about shows new version");
            WorkspaceRender(view,"about");
            var link=(WC.Button)view.FindName("ProjectSite");var paint=link.Foreground;
            main.Config.ConfigUI.Accent="Jade";InvokeMain(main,"UpdateWorkspaceTheme");WorkspacePump(view);
            Check(link.Foreground!=paint&&link.Foreground==view.Resources["Accent"],"open WPF tools update their accent in place");
            main.Config.ConfigUI.Accent="Rose";InvokeMain(main,"UpdateWorkspaceTheme");WorkspaceClick(view,"ClosePage");
        }
        using(var info=new PantallaMsg{Text="信息",TextoError="测试内容",MostrarCodificarEnlaces=true}) {
            var view=ShowWorkspacePage(info,main);var text=(WC.TextBox)view.FindName("txtDatos");
            Check(text.Text=="测试内容"&&text.IsReadOnly&&view.FindName("OpenELC")!=null,"link viewer is selectable");
            WorkspaceToggle(view,(WC.CheckBox)view.FindName("chkCodificarEnlaces"));WorkspaceClick(view,"ClosePage");
        }
        using(var status=new Descompresor()) {
            var view=ShowWorkspacePage(status,main);
            Check(((WC.TextBox)view.FindName("txtCola")).IsReadOnly&&view.FindName("ExtractProgress")!=null,"extract status and queue");
            WorkspaceRender(view,"extract");WorkspaceClick(view,"ClosePage");
        }
        using(var encoder=new EncodeLinksForm{MainForm=main}) {
            var view=ShowWorkspacePage(encoder,main);
            ((WC.TextBox)view.FindName("txtOriginalLinks")).Text="保留原始说明";
            var output=(WC.TextBox)view.FindName("txtEncodedLinks");
            Check(PumpStartupUntil(()=>output.Text=="保留原始说明")&&output.IsReadOnly,"live link converter output updates");WorkspaceClick(view,"ClosePage");
        }
        main.Config.ServidorStreamingActivo=false;
        using(var stream=new StreamingForm{MainForm=main,Config=main.Config}) {
            var view=ShowWorkspacePage(stream,main);
            Check(!((WC.TextBox)view.FindName("txtUrlMEGA")).IsEnabled&&!((WC.Button)view.FindName("btnLanzarVLC")).IsEnabled,"stream launcher disabled when unavailable");
            WorkspaceRender(view,"streaming");
            WorkspaceSettingsShortcut(main,view,"StreamingSettings","txtStreamingPort");
            WorkspaceClick(view,"ClosePage");
        }
        using(var elc=new ELCForm{MainForm=main,MegaURLs="示例文本"}) {
            var view=ShowWorkspacePage(elc,main);
            Check(((WC.TextBox)view.FindName("txtMegaURLs")).Text=="示例文本"&&!((WC.Button)view.FindName("btnSaveFile")).IsEnabled,"ELC draft and disabled save");
            Check(!elc.TopMost&&!((WC.Button)view.FindName("btnCrearELC")).IsEnabled,"empty account list has inline configuration prompt");
            WorkspaceRender(view,"container");
            WorkspaceSettingsShortcut(main,view,"ContainerSettings","ElcAccounts");
            WorkspaceClick(view,"ClosePage");
        }
        using(var load=new SteganoWizardLoad{MainForm=main,Config=main.Config}) {
            var view=ShowWorkspacePage(load,main);
            Check(view.FindName("txtPassword") is WC.PasswordBox&&view.AllowDrop,"image read input and masked password");
            WorkspaceRender(view,"image-read");WorkspaceClick(view,"btCancel");
        }
        using(var save=new SteganoWizardSave{MainForm=main,Config=main.Config}) {
            var view=ShowWorkspacePage(save,main);
            Check(view.FindName("txtPassword") is WC.PasswordBox&&view.AllowDrop&&view.FindName("txtImageOutput") is WC.TextBox,"separate image output");
            WorkspaceRender(view,"image-save");WorkspaceClick(view,"btCancel");
        }
        using(var protocol=new MegaProtocolPromptForm()) {
            var view=ShowWorkspacePage(protocol,main);WorkspaceRender(view,"protocol");WorkspaceClick(view,"Skip");
            Check(protocol.Choice==MegaProtocolPromptForm.PromptChoice.Skip,"skip protocol without touching the registry");
        }
        var desktop=(WC.UserControl)main.Controls.OfType<ElementHost>().Single().Child;
        WorkspaceSettingsShortcut(main,desktop,"SettingsButton","txtRuta");
        var cached=(Configuration)WorkspaceField(main,"_settingsForm");
        cached.Dispose();WorkspaceSet(main,"_settingsForm",null);
        WorkspaceModalSettings(main);
    }
    static void WorkspaceNotices(Main main) {
        var assembly=typeof(Main).Assembly;
        var promptType=assembly.GetType("MegaDownloader.WorkspacePrompt",true);
        for(int i=0;i<7;i++) {
            var choices=i==0?WF.MessageBoxButtons.OK:i<3?WF.MessageBoxButtons.YesNo:i==3?WF.MessageBoxButtons.OKCancel:WF.MessageBoxButtons.YesNoCancel;
            var expected=new[]{WF.DialogResult.OK,WF.DialogResult.No,WF.DialogResult.Yes,WF.DialogResult.Cancel,WF.DialogResult.No,WF.DialogResult.Cancel,WF.DialogResult.No}[i];
            var selection=new[]{"ChooseOK",null,"ChooseYes","ChooseCancel",null,"ChooseCancel","ChooseNo"}[i];
            var message=i==0?String.Join(Environment.NewLine,Enumerable.Repeat("文件名或目标目录无效。请检查路径后重试。",100)):
                i==3?"停止订阅这个文件夹？已下载的内容会保留。":i>=4?"发现新版本，是否立即更新？":"确定要移除选中任务吗？";
            using(var dialog=(WF.Form)Activator.CreateInstance(promptType,hidden,null,new object[]{message,"确认",choices,WF.MessageBoxIcon.Warning,null,
                    i==3?"取消订阅":null,i==3?"保留订阅":null,i>=4},null)) {
                dialog.Location=new System.Drawing.Point(-30000,-30000);dialog.StartPosition=WF.FormStartPosition.Manual;
                dialog.Location=new System.Drawing.Point(-30000,-30000);dialog.Opacity=0;
                PrepareWorkspacePage(dialog,main);
                Exception failure=null;bool visited=false;
                dialog.Shown+=(sender,args)=>dialog.BeginInvoke(new Action(()=>{
                    try {
                        var host=dialog.Controls.OfType<ElementHost>().Single();var view=(WC.UserControl)host.Child;WorkspacePump(view);
                        var content=(WC.TextBox)view.FindName("PromptText");visited=true;
                        Check(content.Text.Length>0&&content.IsReadOnly,"selectable prompt");
                        if(i==0)Check(content.ExtentHeight>content.ViewportHeight,"long messages scroll");
                        if(i==3||i==4)WorkspaceRender(view,i==3?"unsubscribe-confirmation":"update-reminder");
                        if(selection!=null)WorkspaceClick(view,selection);
                    }catch(Exception ex){failure=ex;}finally{if(dialog.Visible)dialog.Close();}
                }));
                var result=dialog.ShowDialog(main);if(failure!=null)throw failure;
                Check(visited&&result==expected,"prompt "+i+" expected "+expected+", actual "+result);
            }
        }
        var statusType=assembly.GetType("MegaDownloader.WorkspaceStatus",true);
        var attach=statusType.GetMethod("Attach",BindingFlags.Static|BindingFlags.Public);
        foreach(string kind in new[]{"SplashScreen","Cerrando","ToastForm"}) {
            var type=assembly.GetType("MegaDownloader."+kind,true);bool toast=kind=="ToastForm";
            string message=toast?"已将 3 条链接保存到资源收件箱。":kind=="SplashScreen"?"正在加载，请稍候…":"正在关闭，请稍候…";
            using(var window=(WF.Form)Activator.CreateInstance(type,toast?new object[]{message}:new object[0])) {
                window.StartPosition=WF.FormStartPosition.Manual;window.Location=new System.Drawing.Point(-30000,-30000);
                window.Opacity=0;window.TopMost=false;
                var status=attach.Invoke(null,new object[]{window,main.Config.ConfigUI,message,toast});
                Check(status!=null,"WPF status attached: "+kind);window.Show();WF.Application.DoEvents();
                var host=window.Controls.OfType<ElementHost>().Single();var view=(WC.UserControl)host.Child;WorkspacePump(view);
                Check(WorkspaceText(view,"StatusText")==message&&host.Bounds==window.ClientRectangle,"status area "+kind);
                WorkspaceRender(view,"status-"+kind,250,42);
                if(toast) {
                    var before=window.Height;var longer=String.Concat(Enumerable.Repeat(message,10));
                    statusType.GetMethod("Update").Invoke(status,new object[]{longer,main.Config.ConfigUI});WorkspacePump(view);
                    Check(window.Height>before&&WorkspaceText(view,"StatusText")==longer,"toast adapts to long messages");
                }
                window.Close();
            }
        }
    }
    static void WorkspaceSettingsShortcut(Main main,WC.UserControl sender,string command,string expected) {
        var dialog=(Configuration)WorkspaceField(main,"_settingsForm");
        if(dialog==null) {
            dialog=new Configuration{MainForm=main,Config=main.Config};
            ShowWorkspacePage(dialog,main);dialog.Hide();WorkspaceSet(main,"_settingsForm",dialog);
        }
        Exception error=null;bool visited=false;
        main.BeginInvoke(new Action(()=>{
            var active=WF.Application.OpenForms.OfType<Configuration>().FirstOrDefault(f=>f.Visible);
            try {
                Check(active==dialog&&active.Modal,"same settings modal used by "+command);
                var host=active.Controls.OfType<ElementHost>().Single();var view=(WC.UserControl)host.Child;WorkspacePump(view);
                Check(host.Visible&&((System.Windows.FrameworkElement)view.FindName(expected)).IsVisible,"opens the right WPF section from "+command);
                visited=true;WorkspaceClick(view,"SettingsCancel");
            }catch(Exception ex){error=ex;}finally{if(active!=null&&active.Visible)active.Close();}
        }));
        WorkspaceClick(sender,command);
        if(error!=null)throw error;
        Check(visited&&!dialog.Visible&&!dialog.IsDisposed,"closing settings returns to "+command);
    }
    static void WorkspaceModalSettings(Main main) {
        using(var dlg=new Configuration{MainForm=main,Config=main.Config}) {
            dlg.ShowInTaskbar=false;dlg.StartPosition=WF.FormStartPosition.Manual;
            dlg.Location=new System.Drawing.Point(-30000,-30000);dlg.Opacity=0;
            for(int i=0;i<2;i++) {
                typeof(Configuration).GetMethod("PrepareForReopen",hidden).Invoke(dlg,null);
                PrepareWorkspacePage(dlg,main);
                Exception error=null;bool visited=false;
                main.BeginInvoke(new Action(()=>{
                    try {
                        var host=dlg.Controls.OfType<ElementHost>().Single();var view=(WC.UserControl)host.Child;
                        Check(dlg.Visible&&host.Visible&&((WC.TextBox)view.FindName("txtRuta")).Text==main.Config.RutaDefecto,"modal draft reset on open "+i);
                        ((WC.TextBox)view.FindName("txtRuta")).Text=@"D:\Abandoned";
                        visited=true;WorkspaceClick(view,"SettingsCancel");
                    }catch(Exception ex){error=ex;}finally{if(dlg.Visible)dlg.Close();}
                }));
                dlg.ShowDialog(main);
                if(error!=null)throw error;
                Check(visited&&!dlg.Visible&&!dlg.IsDisposed&&main.Config.RutaDefecto==@"D:\Downloads","reusable settings modal closed without writing");
            }
        }
    }
}
