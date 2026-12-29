using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

public partial class RegressionTests {
    static void DependencyCacheCases() {
        var type=typeof(MegaDownloader.Main).Assembly.GetType("MegaDownloader.DependencyLoader",true);
        var cache=type.GetMethod("CacheFile",shared);
        var verify=type.GetMethod("OpenVerifiedFile",shared);
        byte[] bytes=Encoding.UTF8.GetBytes("verified dependency fixture");
        string hash;
        using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        string directory=Path.Combine(root,"dependency-cache");
        Func<string,byte[],string> publish=(folder,payload)=> {
            using(var source=new MemoryStream(payload))
                return (string)cache.Invoke(null,new object[]{folder,"fixture.dll",source,hash});
        };
        string file=publish(directory,bytes);
        Check(File.ReadAllBytes(file).SequenceEqual(bytes),"dependency cache publishes verified bytes");
        DateTime stamp=File.GetLastWriteTimeUtc(file);
        Check(publish(directory,bytes)==file && File.GetLastWriteTimeUtc(file)==stamp,"valid cache is reused without rewriting");
        File.WriteAllBytes(file,Enumerable.Repeat((byte)0,bytes.Length).ToArray());
        Check(publish(directory,bytes)==file && File.ReadAllBytes(file).SequenceEqual(bytes),"same-length cache corruption is repaired");
        using(var locked=(FileStream)verify.Invoke(null,new object[]{file,hash})) {
            bool denied=false;
            try { File.WriteAllBytes(file,new byte[bytes.Length]); } catch(IOException) { denied=true; }
            Check(denied,"verified dependency remains locked against writes during load");
        }
        bool bad=false;
        try { publish(Path.Combine(root,"dependency-invalid"),new byte[bytes.Length]); }
        catch(TargetInvocationException e) { bad=Unwrap(e) is InvalidDataException; }
        Check(bad && !File.Exists(Path.Combine(root,"dependency-invalid","fixture.dll")),"invalid bundled bytes cannot be published");
        Check(!Directory.GetFiles(Path.Combine(root,"dependency-invalid"),"*.tmp").Any(),"rejected payload leaves no temporary file");
        bool traversal=false;
        using(var source=new MemoryStream(bytes))try {
            cache.Invoke(null,new object[]{directory,"..\\outside.dll",source,hash});
        } catch(TargetInvocationException e) { traversal=Unwrap(e) is ArgumentException; }
        Check(traversal,"dependency file names cannot escape the cache");
        string concurrent=Path.Combine(root,"dependency-concurrent");
        Parallel.For(0,8,i=>publish(concurrent,bytes));
        Check(File.ReadAllBytes(Path.Combine(concurrent,"fixture.dll")).SequenceEqual(bytes) &&
              !Directory.GetFiles(concurrent,"*.tmp").Any(),"concurrent publication preserves bytes and cleans temporary files");
    }

    static void AccountMetadataRestoreCases() {
        var assembly=typeof(MegaDownloader.Main).Assembly;
        var serviceType=assembly.GetType("MegaDownloader.MegaAccountService",true);
        var native=assembly.GetType("MegaDownloader.MegaAccountNative",true);
        var ready=native.GetField("nativeReady",shared);
        Check((int)ready.GetValue(null)==0,"account metadata test starts before SDK initialization");
        foreach(string accounts in new[]{"[]","[{\"Email\":\"alias@example.invalid\",\"AliasName\":\"Alias only\",\"Session\":\"\"}]"}) {
            string folder=Path.Combine(root,"metadata-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
            string json="{\"DefaultEmail\":\"alias@example.invalid\",\"Accounts\":"+accounts+"}";
            File.WriteAllBytes(Path.Combine(folder,"accounts.dat"),ProtectedData.Protect(Encoding.UTF8.GetBytes(json),null,DataProtectionScope.CurrentUser));
            var service=Activator.CreateInstance(serviceType,hidden,null,new object[]{folder},null);
            int result=((Task<int>)serviceType.GetMethod("RestoreAsync",hidden).Invoke(service,null)).GetAwaiter().GetResult();
            Check(result==0 && (int)ready.GetValue(null)==0,"empty or alias-only account store restores without initializing SDK");
            var statuses=((System.Collections.IEnumerable)serviceType.GetMethod("GetAccounts",hidden).Invoke(service,null)).Cast<object>().ToArray();
            Check(statuses.Length==(accounts=="[]"?0:1),"metadata-only restore preserves saved account entries");
            if(statuses.Length>0) {
                var status=statuses.GetValue(0);
                Check((string)status.GetType().GetField("AliasName",hidden).GetValue(status)=="Alias only" &&
                      !(bool)status.GetType().GetField("Remember",hidden).GetValue(status),"alias survives without acquiring an SDK session");
            }
        }
    }
}
