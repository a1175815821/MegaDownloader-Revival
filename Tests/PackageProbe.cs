using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Forms.Integration;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

// Executed outside the repository/build directories; no reference to application
// types at compile time and no access to the user's queue or saved login.
public static class PackageProbe {
    static readonly BindingFlags Shared=BindingFlags.Static|BindingFlags.NonPublic;
    static readonly BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    [STAThread]
    public static int Main(string[] args) {
        AppDomain domain=null;
        try {
            var setup=new AppDomainSetup { ApplicationBase=Path.GetDirectoryName(args[0]),
                ConfigurationFile=args[1]=="Single"?Assembly.GetExecutingAssembly().Location+".config":args[0]+".config" };
            domain=AppDomain.CreateDomain("Package verification",null,setup);
            var runner=(PackageRuntimeProbe)domain.CreateInstanceFromAndUnwrap(Assembly.GetExecutingAssembly().Location,typeof(PackageRuntimeProbe).FullName);
            runner.Run(args[0],args[1]=="Single",args.Length>2?args[2]:"");
            return 0;
        }
        catch(Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { if(domain!=null)AppDomain.Unload(domain); }
    }
    static void Require(bool condition,string message) { if(!condition)throw new Exception(message); }
    public static void Verify(string exe,bool single,string mode) {
        var assembly=Assembly.LoadFrom(exe);
        var loader=assembly.GetType("MegaDownloader.DependencyLoader",true);
        Require((bool)loader.GetField("IsSingleFile",Shared).GetRawConstantValue()==single,"Wrong package flavor");
        var appType=assembly.GetType("MegaDownloader.My.MyApplication",true);
        var app=Activator.CreateInstance(appType,true);
        var resolver=(ResolveEventHandler)Delegate.CreateDelegate(typeof(ResolveEventHandler),app,appType.GetMethod("ResolveBundledAssembly",Hidden));
        if(single)AppDomain.CurrentDomain.AssemblyResolve+=resolver;
        try {
            if(mode=="native-reject") {
                var serviceType=assembly.GetType("MegaDownloader.MegaAccountService",true);
                Require((int)serviceType.GetMethod("Availability",Shared).Invoke(null,null)==-1000,"Damaged native dependency was not rejected");
                Require(!System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>()
                    .Any(m=>string.Equals(m.ModuleName,"MegaAccountBridge.dll",StringComparison.OrdinalIgnoreCase)),"Rejected native module was loaded");
                Console.WriteLine("Verified fail-closed native dependency loading.");
                return;
            }
            var resolved=single?resolver(null,new ResolveEventArgs("Fadd")):Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(exe),"Fadd.dll"));
            Require(resolved!=null && !string.IsNullOrEmpty(resolved.Location) && File.Exists(resolved.Location),"Dependencies must have a file location");
            var options=Activator.CreateInstance(assembly.GetType("MegaDownloader.ConfiguracionUI",true),true);
            var viewType=assembly.GetType("MegaDownloader.WorkspaceUi",true);
            string[] names={"Desktop","Preflight","Dialog","Status"};
            string[] elements={"QueueList","Files","PageContent","StatusText"};
            for(int i=0;i<names.Length;i++)using(var host=new ElementHost()) {
                var view=Activator.CreateInstance(viewType,new object[]{names[i],options});
                var root=(FrameworkElement)viewType.GetField("Root",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).GetValue(view);
                host.Child=root;
                root.Measure(new Size(1080,720));root.Arrange(new Rect(0,0,1080,720));
                Require(root.FindName(elements[i])!=null && root.ActualWidth>0,"Cannot lay out view "+names[i]);
            }
            var service=assembly.GetType("MegaDownloader.MegaAccountService",true);
            Require((int)service.GetMethod("Availability",Shared).Invoke(null,null)==0,"Native account module unavailable");
            var native=assembly.GetType("MegaDownloader.MegaAccountNative",true);
            string directory=(string)loader.GetMethod("PrepareNativeDirectory",Shared).Invoke(null,null);
            var module=System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>()
                .Single(m=>string.Equals(m.ModuleName,"MegaAccountBridge.dll",StringComparison.OrdinalIgnoreCase));
            Require(string.Equals(Path.GetFullPath(module.FileName),Path.Combine(directory,"MegaAccountBridge.dll"),StringComparison.OrdinalIgnoreCase),"Native module loaded from an unexpected directory");
            string cache=Path.Combine(Path.GetTempPath(),"MegaDownloader-sdk-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(cache);
            try {
                var handle=(System.Runtime.InteropServices.SafeHandle)native.GetMethod("md_open",Shared).Invoke(null,new object[]{"",cache,"","",""});
                using(handle)Require(!handle.IsInvalid,"Native SDK client could not open");
            } finally {
                string full=Path.GetFullPath(cache);
                Require(string.Equals(Path.GetDirectoryName(full),Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase) &&
                    Path.GetFileName(full).StartsWith("MegaDownloader-sdk-",StringComparison.Ordinal),"Invalid fixture cleanup path");
                Directory.Delete(full,true);
            }
            using(var dialog=(System.Windows.Forms.Form)Activator.CreateInstance(assembly.GetType("MegaDownloader.MegaAccountForm",true),true)) {
                var actions=dialog.Controls.Find("MegaAccountAction",true);
                Require(actions.Length==1 && actions[0].Enabled,"Sign-in action unavailable");
            }
            if(mode=="main")using(var main=(System.Windows.Forms.Form)Activator.CreateInstance(assembly.GetType("MegaDownloader.Main",true))) {
                Require(main.Controls.Count>0,"Main form construction failed");
            }
            Console.WriteLine("Verified "+(single?"single EXE":"portable folder")+": disk-based managed loading, four WPF views, exact native module path, SDK client and sign-in dialog.");
        } finally { if(single)AppDomain.CurrentDomain.AssemblyResolve-=resolver; }
    }
}

public sealed class PackageRuntimeProbe:MarshalByRefObject {
    public void Run(string exe,bool single,string mode) { PackageProbe.Verify(exe,single,mode); }
}
