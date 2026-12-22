using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using MegaDownloader;

public partial class RegressionTests {
    static object InvokeMain(Main main,string method,params object[] args) {
        return typeof(Main).GetMethod(method,hidden).Invoke(main,args);
    }
    static T FileBacked<T>(string path) {
        return (T)Activator.CreateInstance(typeof(T),hidden,null,new object[]{path},CultureInfo.InvariantCulture);
    }
    static void LibraryXmlImport() {
        var field=typeof(StreamingLibraryManager).GetField("_StreamingLibrary",shared);
        var previous=field.GetValue(null);
        var library=FileBacked<StreamingLibrary>(Path.Combine(root,"test-library-import.xml"));
        field.SetValue(null,library);
        try {
            const string xml="<ExportedXML><Elements><Element><Name>Film &amp; credits</Name></Element></Elements></ExportedXML>";
            var compress=typeof(StreamingLibraryManager).GetMethod("CompressString",shared);
            Func<string,string> pack=value=>"{MEGALIBRARY}"+Criptografia.base64urlencode((byte[])compress.Invoke(null,new object[]{value}))+"{:MEGALIBRARY}";
            Check(StreamingLibraryManager.ImportLibrary(pack("<!DOCTYPE ExportedXML>"+xml))==0 && library.Elements().Count==0,
                "library import rejects DTDs even in a compressed bundle");
            Check(StreamingLibraryManager.ImportLibrary(pack(xml))==1 && library.Elements().Single().Name=="Film & credits",
                "valid compressed library import still preserves literal metadata");
            library.Init();
            Check(StreamingLibraryManager.ImportLibrary(xml)==1 && library.Elements().Single().Name=="Film & credits",
                "valid plain XML library import still works");
        } finally { field.SetValue(null,previous); }
    }

    sealed class FailingRemoteDownloader : IDownloaderService {
        public decimal? ControlRemotoObtenerVelocidad() { return null; }
        public int? ControlRemotoObtenerDescargasActivas() { return null; }
        public int? ControlRemotoObtenerDescargasCompletadas() { return null; }
        public int? ControlRemotoObtenerDescargasErroneas() { return null; }
        public int? ControlRemotoObtenerDescargasEnCola() { return null; }
        public DownloaderEstado ControlRemotoObtenerEstado() { return DownloaderEstado.Parado; }
        public string ControlRemotoDescargar() { return ""; }
        public void ControlRemotoParar() { }
        public string ControlRemotoAgregarLinks(string links,string package,bool directory) {
            throw new IOException("test-only directory diagnostic");
        }
        public string ControlRemotoObtenerCola() { return "{\"ok\":true,\"paquetes\":[]}"; }
        public string ControlRemotoAccionCola(string id,string action) { return ""; }
        public string ControlRemotoFijarLimite(int kbs) { return ""; }
        public string ControlRemotoReintentarCuota() { return ""; }
        public string ControlRemotoPrevisualizarLinks(string links) { return "{\"ok\":false,\"error\":\"No valid URLs have been inserted\"}"; }
    }

    // ---------- Web remote 2.0: self-contained page, queue snapshot and task actions ----------
    static void RemoteQueueActions() {
        var main=(Main)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Main));
        GC.SuppressFinalize(main);
        main.Config=(Configuracion)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Configuracion));
        main.Config.DownloadSchedule=new DownloadScheduleSettings();
        var packages=new List<Paquete>();
        typeof(Main).GetField("ListaPaquetes",hidden).SetValue(main,packages);
        var package=new Paquete { Nombre="pkg-one", RutaLocal=root };
        var downloading=new Fichero("https://mega.nz/file/AAAAAAAA#BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB") { NombreFichero="alpha.bin" };
        downloading.FileID="AAAAAAAA"; downloading.FileKey="BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        downloading.EstadoDescarga=Estado.Descargando; downloading.Porcentaje=42.5m;
        downloading.TamanoBytes=1048576; downloading.BytesDescargados=445644; downloading.VelocidadKBs=512m;
        var failed=new Fichero("https://mega.nz/file/CCCCCCCC#DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD") { NombreFichero="beta.bin" };
        failed.FileID="CCCCCCCC"; failed.FileKey="DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD";
        failed.EstadoDescarga=Estado.Erroneo; failed.DescripcionError="boom <script>";
        package.AgregarFichero(downloading); package.AgregarFichero(failed);
        packages.Add(package);
        var package2=new Paquete { Nombre="pkg-two", RutaLocal=root };
        var downloading2=new Fichero("https://mega.nz/file/EEEEEEEE#FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF") { NombreFichero="gamma.bin" };
        downloading2.FileID="EEEEEEEE"; downloading2.FileKey="FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF";
        downloading2.EstadoDescarga=Estado.Descargando;
        var failed2=new Fichero("https://mega.nz/file/GGGGGGGG#HHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHH") { NombreFichero="delta.bin" };
        failed2.FileID="GGGGGGGG"; failed2.FileKey="HHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHHH";
        failed2.EstadoDescarga=Estado.Erroneo; failed2.DescripcionError="late";
        package2.AgregarFichero(downloading2); package2.AgregarFichero(failed2);
        packages.Add(package2);
        MegaQuotaManager.ClearQuota();
        int port=FreePort();
        var server=new HttpServer.HttpServer();
        server.Add(new WebInterfaceModule(main,null,"fixture","Test",5,"en-US"));
        server.Start(IPAddress.Loopback,port);
        try {
            var cookies=new CookieContainer();
            Func<string,string,HttpWebRequest> request=(path,form)=>{
                var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+path);
                req.Proxy=null;req.Timeout=5000;req.ReadWriteTimeout=5000;req.CookieContainer=cookies;
                if(form!=null) {
                    byte[] body=System.Text.Encoding.UTF8.GetBytes(form);
                    req.Method="POST";req.ContentType="application/x-www-form-urlencoded";req.ContentLength=body.Length;
                    using(var stream=req.GetRequestStream())stream.Write(body,0,body.Length);
                }
                return req;
            };
            Func<string,string,HttpWebResponse> send=(path,form)=>(HttpWebResponse)request(path,form).GetResponse();
            Func<string,string,string> read=(path,form)=>{
                using(var res=send(path,form))
                using(var reader=new StreamReader(res.GetResponseStream()))return reader.ReadToEnd();
            };
            string page; WebHeaderCollection pageHeaders;
            using(var res=send("/login","Password=fixture"))
            using(var reader=new StreamReader(res.GetResponseStream())) { page=reader.ReadToEnd(); pageHeaders=res.Headers; }
            string token=Regex.Match(page,"CSRF_TOKEN='([a-f0-9]+)'").Groups[1].Value;
            Check(token.Length==32,"remote queue fixture logs in through the real HTTP module");
            string csp=pageHeaders["Content-Security-Policy"] ?? "";
            Check(pageHeaders["X-Content-Type-Options"]=="nosniff" && pageHeaders["X-Frame-Options"]=="DENY" &&
                  csp.Contains("default-src 'none'") && csp.Contains("frame-ancestors 'none'") &&
                  pageHeaders["Cache-Control"]=="no-store",
                "remote control responses send hardening headers and are not cached");
            using(var css=send("/style.css",null))
                Check((css.Headers["Cache-Control"] ?? "").Contains("max-age=604800"),
                    "static style sheet keeps its long-lived cache policy");
            Check(!page.Contains("googleapis") && !page.Contains("aspnetcdn") && !page.Contains("jquery"),
                "remote control page is self-contained (no external CDN scripts)");
            Check(page.Contains("ajax_queue") && page.Contains("ajax_action") && page.Contains("ajax_limit") &&
                  page.Contains("txtLimit") && page.Contains("planLine") && page.Contains("chip") &&
                  page.Contains("btnRetryAll") && page.Contains("btnCleanDone"),
                "remote control page exposes queue actions, filters, speed limit and schedule info");
            string pageCss;
            using(var css=send("/style.css",null))
            using(var reader=new StreamReader(css.GetResponseStream()))pageCss=reader.ReadToEnd();
            Check(page.Contains("ajax_preview") && page.Contains("ajax_log") && page.Contains("btnPreview") &&
                  page.Contains("logDetails") && page.Contains("btnNotify") && page.Contains("limitPresets") &&
                  page.Contains("srAnnounce") && pageCss.Contains("env(safe-area-inset") && pageCss.Contains("font-size:16px"),
                "remote control page exposes link preview, recent log, notifications, speed presets and mobile details");
            Check(page.Contains("var L10N=") &&
                  page.Contains("\"WebRemote_Refresh\":\"" + Language.GetText("WebRemote_Refresh") + "\"") &&
                  page.Contains("\"WebRemote_QuotaFailed\":\"" + Language.GetText("WebRemote_QuotaFailed") + "\"") &&
                  page.Contains("data-l10n=\"WebRemote_Refresh\""),
                "remote control page injects the localized string table and marks static labels");
            var cookieProbe=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+"/login");
            cookieProbe.Proxy=null;cookieProbe.Timeout=5000;
            using(var cookieRes=(HttpWebResponse)cookieProbe.GetResponse()) {
                string setCookie=cookieRes.Headers["Set-Cookie"] ?? "";
                Check(setCookie.Contains("Sd_remote_auth=") && setCookie.Contains("HttpOnly") &&
                      setCookie.Contains("SameSite=Lax") && !setCookie.Contains("Sd_session="),
                    "remote session cookie is HttpOnly/SameSite and the framework session cookie is no longer issued");
                using(var reader=new StreamReader(cookieRes.GetResponseStream()))reader.ReadToEnd();
            }
            {
                var titled=new WebInterfaceModule(main,null,"fixture","<b>A&B</b>",5,"en-US");
                string titledPage=(string)typeof(WebInterfaceModule).GetMethod("PintarPaginaMain",hidden).Invoke(titled,new object[]{new FakeWebSession()});
                Check(titledPage.Contains("&lt;b&gt;A&amp;B&lt;/b&gt;") && !titledPage.Contains("<b>A&B</b>"),
                    "remote page HTML-encodes the configured title in title and heading");
                var loginModule=new WebInterfaceModule(main,null,"fixture","Test",5,"en-US");
                string loginHtml=(string)typeof(WebInterfaceModule).GetMethod("PintarPaginaLogin",hidden).Invoke(loginModule,null);
                Check(loginHtml.Contains(System.Net.WebUtility.HtmlEncode(Language.GetText("WebRemote_Login"))) &&
                      loginHtml.Contains(System.Net.WebUtility.HtmlEncode(Language.GetText("Password"))),
                    "login page labels come from the active language pack");
            }
            {
                var lockedMethod=typeof(WebInterfaceModule).GetMethod("LoginLockedOut",shared);
                var recordMethod=typeof(WebInterfaceModule).GetMethod("RecordLoginFailure",shared);
                for(int i=0;i<10;i++) recordMethod.Invoke(null,new object[]{"198.51.100.7"});
                Check((bool)lockedMethod.Invoke(null,new object[]{"198.51.100.7"}) &&
                      !(bool)lockedMethod.Invoke(null,new object[]{"198.51.100.8"}),
                    "login failure lockout is tracked per client address");
                var failures=(System.Collections.IDictionary)typeof(WebInterfaceModule).GetField("_LoginFailuresByClient",shared).GetValue(null);
                failures.Clear();
            }
            string queue=read("/ajax_queue",null);
            Check(queue.Contains("\"ok\":true") && queue.Contains("\"nombre\":\"pkg-one\"") &&
                  queue.Contains("\"nombre\":\"alpha.bin\"") && queue.Contains("\"estado\":\"descargando\"") &&
                  queue.Contains("\"porcentaje\":42.5") && queue.Contains("\"error\":\"boom <script>\""),
                "queue snapshot exposes package, files, progress and error text as JSON");
            Check(queue.Contains("\"planActivo\":false") && queue.Contains("\"planPermitido\":true") &&
                  queue.Contains("\"limiteKBs\":0") && queue.Contains("\"ficherosTotal\":2") &&
                  queue.Contains("\"ficherosCompletados\":0") && queue.Contains("\"ficherosConError\":1") &&
                  queue.Contains("\"ficherosActivos\":1"),
                "queue snapshot exposes schedule state, speed limit and per-package counters");
            string alphaJson=Regex.Match(queue,"\\{[^{}]*\"nombre\":\"alpha\\.bin\"[^{}]*\\}").Value;
            string betaJson=Regex.Match(queue,"\\{[^{}]*\"nombre\":\"beta\\.bin\"[^{}]*\\}").Value;
            Check(alphaJson.Contains("\"pausable\":true") && alphaJson.Contains("\"reanudable\":false") &&
                  betaJson.Contains("\"reintentable\":true") && betaJson.Contains("\"reanudable\":true") &&
                  betaJson.Contains("\"pausable\":false"),
                "queue snapshot flags match the server-side action rules per file");
            string pkgJson=queue.Substring(0,queue.IndexOf("\"ficheros\":["));
            Check(pkgJson.Contains("\"carpeta\":") && pkgJson.Contains("\"pausable\":true") &&
                  pkgJson.Contains("\"reanudable\":true") && pkgJson.Contains("\"reintentable\":true"),
                "queue snapshot aggregates package flags and folder");
            int pkgId=int.Parse(Regex.Match(queue,"\"id\":(\\d+),\"nombre\":\"pkg-one\"").Groups[1].Value);
            int downloadingId=int.Parse(Regex.Match(queue,"\"id\":(\\d+),\"nombre\":\"alpha.bin\"").Groups[1].Value);
            int failedId=int.Parse(Regex.Match(queue,"\"id\":(\\d+),\"nombre\":\"beta.bin\"").Groups[1].Value);
            int pkg2Id=int.Parse(Regex.Match(queue,"\"id\":(\\d+),\"nombre\":\"pkg-two\"").Groups[1].Value);
            Check(pkgId!=downloadingId && downloadingId!=failedId && pkg2Id!=pkgId,"queue snapshot assigns distinct task ids");

            // Schedule gate: an enabled schedule outside its window must block remote resume.
            main.Config.DownloadSchedule=new DownloadScheduleSettings { Enabled=true, Daily=false,
                OnceStart=DateTime.Now.AddDays(-2), OnceEnd=DateTime.Now.AddDays(-1) };
            string scheduled=read("/ajax_queue",null);
            Check(scheduled.Contains("\"planActivo\":true") && scheduled.Contains("\"planPermitido\":false") &&
                  scheduled.Contains("\"planTexto\":\""),
                "queue snapshot reports an active schedule that is outside its window");
            string outsideResume=read("/ajax_action","id="+downloadingId+"&action=reanudar&csrf="+token);
            Check(outsideResume.Contains("\"ok\":false") &&
                  (outsideResume.Contains("Schedule_Outside") || outsideResume.Contains("scheduled download window")),
                "remote resume is blocked outside the scheduled window");
            main.Config.DownloadSchedule=new DownloadScheduleSettings();

            // Remote global speed limit.
            string limitForbidden=read("/ajax_limit","limit=512&csrf=wrong");
            Check(limitForbidden.Contains("\"ok\":false") && main.Config.LimiteVelocidadKBs==0,
                "remote speed limit rejects a wrong CSRF token");
            string limitBad=read("/ajax_limit","limit=abc&csrf="+token);
            Check(limitBad.Contains("\"ok\":false") && main.Config.LimiteVelocidadKBs==0,
                "remote speed limit rejects a non-numeric value");
            var controller=ThrottledStreamController.GetController();
            var globalField=typeof(ThrottledStreamController).GetField("_globalMaxSpeed",hidden);
            string limitSet=read("/ajax_limit","limit=512&csrf="+token);
            Check(limitSet.Contains("\"ok\":true") && main.Config.LimiteVelocidadKBs==512 &&
                  (long)globalField.GetValue(controller)==512*1024,
                "remote speed limit updates the configuration and the global throttle");
            string limitClear=read("/ajax_limit","limit=0&csrf="+token);
            Check(limitClear.Contains("\"ok\":true") && main.Config.LimiteVelocidadKBs==0 &&
                  (long)globalField.GetValue(controller)==0,
                "remote speed limit 0 removes the global throttle");

            // File-level actions.
            string forbidden=read("/ajax_action","id="+downloadingId+"&action=pausar&csrf=wrong");
            Check(forbidden.Contains("\"ok\":false") && !downloading.PausaIndividual,
                "remote task action rejects a wrong CSRF token");
            string paused=read("/ajax_action","id="+downloadingId+"&action=pausar&csrf="+token);
            Check(paused.Contains("\"ok\":true") && downloading.PausaIndividual,
                "remote pause marks the downloading file as individually paused");
            string retried=read("/ajax_action","id="+failedId+"&action=reintentar&csrf="+token);
            Check(retried.Contains("\"ok\":true") && failed.EstadoDescarga==Estado.EnCola && !failed.PausaIndividual,
                "remote retry resets a failed file back to the queue");
            string removed=read("/ajax_action","id="+failedId+"&action=eliminar&csrf="+token);
            Check(removed.Contains("\"ok\":true") && !package.ListaFicheros.Contains(failed),
                "remote remove drops the task from the list without touching the file");

            // Package-level actions use the package id from the same snapshot.
            string pausedPkg=read("/ajax_action","id="+pkg2Id+"&action=pausar&csrf="+token);
            Check(pausedPkg.Contains("\"ok\":true") && downloading2.PausaIndividual,
                "remote pause on a package id pauses its downloading files");
            downloading2.EstadoDescarga=Estado.Pausado; // Pause() only flips this when a live downloader exists.
            failed2.EsErrorPermanente=true; // keep the package resume from starting a real worker for the failed file in this fixture
            string resumedPkg=read("/ajax_action","id="+pkg2Id+"&action=reanudar&csrf="+token);
            failed2.EsErrorPermanente=false;
            Check(resumedPkg.Contains("\"ok\":true") && !downloading2.PausaIndividual && downloading2.DescargaIndividual,
                "remote resume on a package id resumes its paused files");
            string retriedPkg=read("/ajax_action","id="+pkg2Id+"&action=reintentar&csrf="+token);
            Check(retriedPkg.Contains("\"ok\":true") && failed2.EstadoDescarga==Estado.EnCola && !failed2.PausaIndividual,
                "remote retry on a package id resets its failed files to the queue");
            string removedPkg=read("/ajax_action","id="+pkg2Id+"&action=eliminar&csrf="+token);
            Check(removedPkg.Contains("\"ok\":true") && !packages.Contains(package2),
                "remote remove on a package id drops the package from the queue");

            // Queue-level bulk actions (id is ignored).
            var package3=new Paquete { Nombre="pkg-three", RutaLocal=root };
            var done3=new Fichero("https://mega.nz/file/IIIIIIII#"+new string('J',43)) { NombreFichero="omega.bin" };
            done3.FileID="IIIIIIII"; done3.FileKey=new string('J',43);
            done3.EstadoDescarga=Estado.Completado;
            var failed3=new Fichero("https://mega.nz/file/KKKKKKKK#"+new string('L',43)) { NombreFichero="sigma.bin" };
            failed3.FileID="KKKKKKKK"; failed3.FileKey=new string('L',43);
            failed3.EstadoDescarga=Estado.Erroneo; failed3.DescripcionError="late";
            package3.AgregarFichero(done3); package3.AgregarFichero(failed3);
            packages.Add(package3);
            string retryAll=read("/ajax_action","id=0&action=reintentarfallidos&csrf="+token);
            Check(retryAll.Contains("\"ok\":true") && failed3.EstadoDescarga==Estado.EnCola && done3.EstadoDescarga==Estado.Completado,
                "remote retry-all resets non-permanent failures and leaves completed tasks alone");
            string cleanDone=read("/ajax_action","id=0&action=limpiarcompletados&csrf="+token);
            Check(cleanDone.Contains("\"ok\":true") && !package3.ListaFicheros.Contains(done3) &&
                  package3.ListaFicheros.Contains(failed3),
                "remote clean-completed drops completed tasks from the list without touching the files");

            string missing=read("/ajax_action","id=99999999&action=pausar&csrf="+token);
            Check(missing.Contains("\"ok\":false") && missing.Contains("Task not found"),
                "remote action on an unknown id reports a JSON error");

            // Quota-failed files: flagged in the snapshot and retried via the controlled action.
            var package4=new Paquete { Nombre="pkg-quota", RutaLocal=root };
            var quotaFile=new Fichero("https://mega.nz/file/QQQQQQQQ#"+new string('R',43)) { NombreFichero="quota.bin" };
            quotaFile.FileID="QQQQQQQQ"; quotaFile.FileKey=new string('R',43);
            quotaFile.EstadoDescarga=Estado.Erroneo; quotaFile.FailedByQuota=true; quotaFile.DescripcionError="quota";
            package4.AgregarFichero(quotaFile); packages.Add(package4);
            string quotaSnap=read("/ajax_queue",null);
            Check(quotaSnap.Contains("\"nombre\":\"quota.bin\"") && quotaSnap.Contains("\"cuota\":true"),
                "queue snapshot flags quota-failed files");
            string quotaRetry=read("/ajax_action","id=0&action=reintentarcuota&csrf="+token);
            Check(quotaRetry.Contains("\"ok\":true") && quotaFile.EstadoDescarga==Estado.EnCola && !quotaFile.FailedByQuota,
                "remote quota retry clears the quota failure and requeues the file");

            // Add-link preview: resolves valid links and reports invalid line numbers.
            string preview=read("/ajax_preview","links="+Uri.EscapeDataString("https://mega.nz/file/AAAAAAAA#"+new string('B',43)+"\nnot-a-link")+"&csrf="+token);
            Check(preview.Contains("\"ok\":true") && preview.Contains("\"total\":1") && preview.Contains("\"invalid\":[2]") &&
                  preview.Contains("AAAAAAAA"),
                "remote link preview reports resolved files and invalid line numbers");
            string previewForbidden=read("/ajax_preview","links=fixture&csrf=wrong");
            Check(previewForbidden.Contains("\"ok\":false") && previewForbidden.Contains("Forbidden"),
                "remote link preview rejects a wrong CSRF token");

            // Recent log: read-only JSON with links redacted.
            var logLevelField=typeof(Log).GetField("_LogLevel",shared);
            object savedLevel=logLevelField.GetValue(null);
            try {
                logLevelField.SetValue(null,Log.LevelLogType.Normal);
                Log.WriteWarning("remote-log-fixture https://mega.nz/file/YYYYYYYY#"+new string('Z',43));
            } finally { logLevelField.SetValue(null,savedLevel); }
            string logJson=read("/ajax_log",null);
            Check(logJson.Contains("\"ok\":true") && logJson.Contains("remote-log-fixture") && !logJson.Contains(new string('Z',43)),
                "remote log endpoint returns recent entries with links redacted");

            // Logout is a state change: GET must not end the session, POST + CSRF must.
            using(send("/logout",null)) { }
            Check(read("/ajax_queue",null).Contains("\"ok\":true"),
                "GET logout does not end the session");
            using(send("/logout","csrf="+token)) { }
            string afterLogout;
            try { afterLogout=read("/ajax_queue",null); }
            catch(WebException ex) {
                using(var response=(HttpWebResponse)ex.Response)
                using(var reader=new StreamReader(response.GetResponseStream())) {
                    Check(response.StatusCode==HttpStatusCode.Unauthorized,"logged-out queue request returns HTTP 401");
                    afterLogout=reader.ReadToEnd();
                }
            }
            Check(afterLogout.Contains("\"ok\":false") && afterLogout.Contains("session expired"),
                "POST logout with CSRF clears the session");
        } finally { server.Stop(); MegaQuotaManager.ClearQuota(); }
    }

    static void RemoteAddLinksError() {
        int port=FreePort();
        var server=new HttpServer.HttpServer();
        server.Add(new WebInterfaceModule(new FailingRemoteDownloader(),null,"fixture","Test",5,"en-US"));
        server.Start(IPAddress.Loopback,port);
        try {
            var cookies=new CookieContainer();
            Func<string,string,HttpWebRequest> request=(path,form)=>{
                var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+path);
                req.Proxy=null;req.Timeout=5000;req.ReadWriteTimeout=5000;req.CookieContainer=cookies;
                if(form!=null) {
                    byte[] body=System.Text.Encoding.UTF8.GetBytes(form);
                    req.Method="POST";req.ContentType="application/x-www-form-urlencoded";req.ContentLength=body.Length;
                    using(var stream=req.GetRequestStream())stream.Write(body,0,body.Length);
                }
                return req;
            };
            string page;
            using(var res=request("/login","Password=fixture").GetResponse())
            using(var reader=new StreamReader(res.GetResponseStream()))page=reader.ReadToEnd();
            string token=System.Text.RegularExpressions.Regex.Match(page,"CSRF_TOKEN='([a-f0-9]+)'").Groups[1].Value;
            Check(token.Length==32,"loopback remote-control login returned a CSRF token");
            try {
                using(var res=request("/ajax_addlink","links=fixture&pckname=fixture&createdirpck=true&csrf="+token).GetResponse())
                    Check(false,"remote download failure should be an HTTP error");
            } catch(WebException ex) {
                using(var response=(HttpWebResponse)ex.Response) {
                    Check(response!=null && response.StatusCode==HttpStatusCode.InternalServerError,
                        "remote add failure returns HTTP 500 instead of leaving the request unanswered");
                    using(var reader=new StreamReader(response.GetResponseStream())) {
                        string body=reader.ReadToEnd();
                        Check(body.Contains("Could not add links") && !body.Contains("test-only directory diagnostic"),
                            "remote add returns an error without exposing the internal exception");
                    }
                }
            }
            // JSON mode: the new page sends Accept: application/json and expects JSON envelopes.
            Func<string,string,string> postJson=(path,form)=>{
                var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+path);
                req.Proxy=null;req.Timeout=5000;req.ReadWriteTimeout=5000;req.CookieContainer=cookies;
                req.Accept="application/json";
                byte[] bytes=System.Text.Encoding.UTF8.GetBytes(form);
                req.Method="POST";req.ContentType="application/x-www-form-urlencoded";req.ContentLength=bytes.Length;
                using(var stream=req.GetRequestStream())stream.Write(bytes,0,bytes.Length);
                try {
                    using(var res=(HttpWebResponse)req.GetResponse())
                    using(var reader=new StreamReader(res.GetResponseStream()))return reader.ReadToEnd();
                } catch(WebException ex) {
                    using(var res=(HttpWebResponse)ex.Response)
                    using(var reader=new StreamReader(res.GetResponseStream()))return reader.ReadToEnd();
                }
            };
            string jsonAdd=postJson("/ajax_addlink","links=fixture&pckname=fixture&createdirpck=true&csrf="+token);
            Check(jsonAdd.Contains("\"ok\":false") && jsonAdd.Contains("Could not add links") && !jsonAdd.Contains("test-only directory diagnostic"),
                "remote add failure returns a JSON error envelope when the page asks for JSON");
            string jsonStop=postJson("/ajax_stopdownload","csrf="+token);
            Check(jsonStop.Contains("\"ok\":true") && jsonStop.Contains("\"message\":"),
                "legacy stop endpoint returns JSON when Accept asks for it");
            string jsonPlay=postJson("/ajax_resumedownload","csrf="+token);
            Check(jsonPlay.Contains("\"ok\":true") && jsonPlay.Contains("\"message\":"),
                "legacy play endpoint returns JSON when Accept asks for it");
            string jsonForbidden=postJson("/ajax_stopdownload","csrf=wrong");
            Check(jsonForbidden.Contains("\"ok\":false") && jsonForbidden.Contains("Forbidden"),
                "JSON stop endpoint rejects a wrong CSRF token");
            string jsonPreview=postJson("/ajax_preview","links=&csrf="+token);
            Check(jsonPreview.Contains("\"ok\":false"), "remote preview rejects empty links with a JSON error");
            string jsonLog=postJson("/ajax_log","");
            Check(jsonLog.Contains("\"ok\":true") && jsonLog.Contains("\"entries\":"),
                "remote log endpoint is available to a logged-in session");
        } finally { server.Stop(); }
    }

    static void LinkContainerRead() {
        var read=typeof(Main).GetMethod("ReadLinkContainer",shared);
        string first=Path.Combine(root,"first.ELC"),second=Path.Combine(root,"second.elc"),old=Path.Combine(root,"legacy.dlc");
        File.WriteAllText(first,"first batch"); File.WriteAllText(second,"second batch"); File.WriteAllText(old,"legacy batch");
        Func<string,Tuple<string,string>> readFile=path=>(Tuple<string,string>)read.Invoke(null,new object[]{path});
        var batch1=Task.Run(()=>readFile(first));
        var batch2=Task.Run(()=>readFile(second));
        Task.WaitAll(batch1,batch2);
        Check(batch1.Result.Item1.EndsWith("first batch",StringComparison.Ordinal) && batch1.Result.Item2==null &&
              batch2.Result.Item1.EndsWith("second batch",StringComparison.Ordinal) && batch2.Result.Item2==null,
            "container reads carry their own path and result");
        var unsupported=readFile(old);
        Check(unsupported.Item1==null && !string.IsNullOrEmpty(unsupported.Item2),"obsolete DLC format still reports an error");
    }

    static void SpeedLimitRoundTrips() {
        var previous=Thread.CurrentThread.CurrentCulture;
        var format=typeof(Utils).GetMethod("FormatSpeedLimit",shared);
        var parse=typeof(Utils).GetMethod("TryParseSpeedLimit",shared);
        try {
            foreach(string culture in new[]{"de-DE","es-ES","fr-FR","en-US","zh-CN"}) {
                Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo(culture);
                foreach(int kb in new[]{1,2,3,128,384,640,896,1152,1536,2048,104857600}) {
                    string text=(string)format.Invoke(null,new object[]{kb});
                    object[] args={text,0};
                    Check((bool)parse.Invoke(null,args)&&(int)args[1]==kb,"saved speed round-trips unchanged: "+culture+" "+kb+" KB/s");
                }
                foreach(bool packageMode in new[]{false,true})using(var file=new Fichero())using(var dialog=new PropiedadesDescarga()) {
                    file.FileID="SPEED128";file.NombreFichero="speed.bin";file.RutaLocal=root;file.LimiteVelocidad=128;
                    var package=new Paquete{Nombre="speed",RutaLocal=root};package.AgregarFichero(file);
                    dialog.Descarga=packageMode?(IDescarga)package:file;
                    InvokePrivate(dialog,"PropiedadesDescarga_Load",null,EventArgs.Empty);
                    string shown=dialog.Controls.Find("txtLimiteVelocidad",true).Single().Text;
                    object[] args={shown,0};
                    Check((bool)parse.Invoke(null,args)&&(int)args[1]==128,"properties show a saveable speed: "+culture+" package="+packageMode);
                    InvokePrivate(dialog,"btnGuardar_Click",null,EventArgs.Empty);
                    Check(file.LimiteVelocidad==128,"saving untouched properties preserves the speed: "+culture+" package="+packageMode);
                }
            }
        } finally { Thread.CurrentThread.CurrentCulture=previous; }
    }

    static void StopWhileRequestIsPending(byte[] plain,string key,byte[] encrypted) {
        object previousConfig=typeof(InternalConfiguration).GetField("XML_CONFIG",shared).GetValue(null);
        var previousContext=SynchronizationContext.Current;
        var pump=new CallbackPump();SynchronizationContext.SetSynchronizationContext(pump);
        using(var entered=new ManualResetEvent(false))using(var release=new ManualResetEvent(false))
        using(var slow=new LocalFileServer(encrypted))using(var api=new LocalFileServer(encrypted))using(var file=new Fichero()) {
            slow.HeadEntered=entered;slow.HeadRelease=release;
            api.ApiResponse="[{\"s\":"+plain.Length+",\"at\":\""+EncryptedName("retry.bin")+"\",\"g\":\""+api.Url+"\"}]";
            var internalXml=new XmlDocument();
            internalXml.LoadXml("<Config><URL_MEGA_API_DOWN_GET_G>"+api.Url+"</URL_MEGA_API_DOWN_GET_G><URL_MEGA_API_DOWN_GET_EU>"+api.Url+"</URL_MEGA_API_DOWN_GET_EU></Config>");
            typeof(InternalConfiguration).GetField("XML_CONFIG",shared).SetValue(null,internalXml);
            var config=(Configuracion)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Configuracion));
            config.ListaPreSharedKeys=new List<SecureString>();config.DownloadSchedule=new DownloadScheduleSettings();
            config.TamanoBufferKB=750;config.TamanoPaqueteKB=50;config.ConexionesPorFichero=1;config.DescargasSimultaneas=1;
            string directory=Path.Combine(root,"stop-pending-http");Directory.CreateDirectory(directory);
            file.FileID="TESTFILE";file.FileKey=key;file.RutaLocal=directory;file.NombreFichero="retry.bin";file.DescargaProcesada=true;
            var old=new FileDownloader(false);old.LocalDirectory=directory;old.DeleteFilesAfterCancel=false;
            old.AddFileInfo(file.FileID,key,slow.Url,file.NombreFichero,null,file.PartialFileName);
            typeof(Fichero).GetField("_Downloader",hidden).SetValue(file,old);
            int cancellations=0;file.CancellationComplete+=(s,e)=>Interlocked.Increment(ref cancellations);
            old.Started+=(s,e)=>InvokePrivate(file,"downloader_Started",s,e);
            old.CancelRequested+=(s,e)=>InvokePrivate(file,"downloader_CancelRequested",s,e);
            old.Canceled+=(s,e)=>{
                Check(!old.CanStart,"a stopped worker remains unavailable while cancellation callbacks are running");
                file.Stop();
                Check(cancellations==0&&file.EstadoDescarga!=Estado.EnCola,"a stop during the cancellation callback cannot publish a premature queue state");
            };
            old.Canceled+=(s,e)=>InvokePrivate(file,"downloader_Canceled",s,e);
            var main=QueueFixture(file);main.Config=config;
            typeof(Main).GetField("scheduleController",hidden).SetValue(main,new DownloadScheduleController());
            typeof(Main).GetField("scheduleActionLock",hidden).SetValue(main,new object());
            typeof(Main).GetField("NumeroConexionesMaxima",hidden).SetValue(main,10);
            try {
                old.Start();Check(entered.WaitOne(5000),"stop/restart fixture entered an actual HTTP request");
                main.StopDownload();InvokeMain(main,"PararDescargaFicheros");InvokeMain(main,"PararDescargaFicheros");
                Check(!old.CanStart&&cancellations==0,"repeated stop waits for the pending worker instead of announcing completion");
                main.StartDownload();InvokeMain(main,"PonerFicherosADescargar");
                Check(file.EstadoDescarga!=Estado.Erroneo&&api.ApiCalls==0,"play during cancellation does not start a second generation");
                release.Set();
                Check(pump.Until(()=>typeof(Fichero).GetField("_Downloader",hidden).GetValue(file)==null&&file.EstadoDescarga==Estado.EnCola),"cancelled downloader is detached before becoming queueable");
                Check(cancellations==1,"pending cancellation completes once");
                InvokeMain(main,"PonerFicherosADescargar");
                Check(pump.Until(()=>file.EstadoDescarga==Estado.Completado),"play resumes after cancellation has actually finished");
                Check(File.ReadAllBytes(Path.Combine(directory,"retry.bin")).SequenceEqual(plain),"restarted download delivers exact content");
                Check(api.ApiCalls==1,"completed cancellation permits one metadata refresh for the new generation");
                Check(pump.Until(()=>typeof(Fichero).GetField("_bgArranque",hidden).GetValue(file)==null),"restarted startup worker is drained");
            } finally {
                release.Set();
                typeof(InternalConfiguration).GetField("XML_CONFIG",shared).SetValue(null,previousConfig);
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }
        }
    }

    sealed class InertStartupWorker:BackgroundWorker {
        public int Starts;
        protected override void OnDoWork(DoWorkEventArgs e) { Interlocked.Increment(ref Starts); }
    }
    static void DeferredConfigurationStartup() {
        object previousInternal=typeof(InternalConfiguration).GetField("XML_CONFIG",shared).GetValue(null);
        var previousProxy=WebRequest.DefaultWebProxy;
        var xml=new XmlDocument();xml.LoadXml("<Config><VERSION_UPDATE>0.0.0.0</VERSION_UPDATE></Config>");
        typeof(InternalConfiguration).GetField("XML_CONFIG",shared).SetValue(null,xml);
        try {
            foreach(bool autoStart in new[]{false,true}) {
                string path=Path.Combine(root,"deferred-config-"+autoStart+".xml");int port=FreePort();
                File.WriteAllText(path,"<Configuration><CondicionesAceptadas>true</CondicionesAceptadas><ComenzarDescargando>"+autoStart.ToString()+"</ComenzarDescargando><ServidorStreamingActivo>true</ServidorStreamingActivo><ServidorStreamingPuerto>"+port+"</ServidorStreamingPuerto><MaxConexionesGuardadas>7</MaxConexionesGuardadas><ResetearErroresMigratedV25>true</ResetearErroresMigratedV25></Configuration>");
                using(var main=new PresentationMain()) {
                    var workers=new List<InertStartupWorker>();
                    foreach(string name in new[]{"_bgwComprobarMaxConexiones","_bgwActualizadorListaDescargas","_bgwActualizadorDatosDisco","_bgwDescompresor"}) {
                        var worker=new InertStartupWorker();workers.Add(worker);typeof(Main).GetField(name,hidden).SetValue(main,worker);
                    }
                    typeof(Main).GetField("ListaPaquetes",hidden).SetValue(main,new List<Paquete>());
                    try {
                        using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None)) {
                            main.Config=FileBacked<Configuracion>(path);
                            Check(main.Config.LoadTransientError,"locked configuration remains pending");
                            InvokeMain(main,"CompleteStartup");main.StartDownload();InvokeMain(main,"ScheduleTick",null,EventArgs.Empty);
                            Check(!(bool)typeof(Main).GetField("_startupReady",hidden).GetValue(main)&&workers.All(w=>w.Starts==0),"no business workers start before configuration recovery");
                            Check(typeof(Main).GetField("EstadoAplicacion",hidden).GetValue(main).ToString()!="Descargando","unknown startup preferences do not start the queue");
                        }
                        Check(main.Config.TryRecoverFromTransientLock(),"actual configuration reload succeeds after unlock");
                        InvokeMain(main,"ResumeAfterConfigurationRecovery");
                        Check(SpinWait.SpinUntil(()=>workers.All(w=>w.Starts==1),5000),"recovery starts each worker once");
                        Check((typeof(Main).GetField("EstadoAplicacion",hidden).GetValue(main).ToString()=="Descargando")==autoStart,"recovery honors the saved automatic-start preference: "+autoStart);
                        Check((int)typeof(Main).GetField("NumeroConexionesMaxima",hidden).GetValue(main)==7,"recovery applies the saved connection budget");
                        var listeners=System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                        Check(main.Config.ServidorStreamingActivo&&listeners.Any(p=>p.Port==port),"recovered streaming settings create the actual listener");
                        InvokeMain(main,"CompleteStartup");
                        Check(workers.All(w=>w.Starts==1),"startup completion is idempotent after recovery");
                    } finally {
                        ServidorWebController.StopWebServer();
                        var timer=typeof(Main).GetField("_recoveryTimer",hidden).GetValue(main) as System.Windows.Forms.Timer;
                        if(timer!=null)timer.Dispose();
                        foreach(var worker in workers)worker.Dispose();
                    }
                }
            }
        } finally {
            WebRequest.DefaultWebProxy=previousProxy;
            typeof(InternalConfiguration).GetField("XML_CONFIG",shared).SetValue(null,previousInternal);
        }
    }

    static LibraryElement LibraryEntry(string name) { return new LibraryElement{Name=name,Link=new SecureString()}; }
    static void RecoverConcurrentLibraryEdits() {
        string path=Path.Combine(root,"concurrent-library.xml");
        File.WriteAllText(path,"<XML><Elements nextID='102'><Element><ID>100</ID><Name>disk-a</Name></Element><Element><ID>101</ID><Name>disk-b</Name></Element></Elements></XML>");
        var library=FileBacked<StreamingLibrary>(path);
        using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))library.LoadXML();
        Check(library.LoadTransientError,"library enters recovery for a locked source");
        bool responsive;
        lock(typeof(StreamingLibrary).GetField("_sync",hidden).GetValue(library)) {
            var status=Task.Run(()=>library.LoadTransientError);
            responsive=status.Wait(1000);
        }
        Check(responsive,"the UI recovery heartbeat does not wait for library serialization");
        var before=LibraryEntry("before");var removed=LibraryEntry("removed");library.AddNewElement(before);library.AddNewElement(removed);
        using(var entered=new ManualResetEvent(false))using(var release=new ManualResetEvent(false)) {
            var document=new XmlDocument();document.Load(path);
            Func<XmlDocument> loader=()=>{entered.Set();release.WaitOne(5000);return document;};
            var recovery=Task.Run(()=>(bool)typeof(StreamingLibrary).GetMethod("RecoverUsing",hidden).Invoke(library,new object[]{loader}));
            try {
                Check(entered.WaitOne(5000),"library recovery is suspended during the document load");
                var during=LibraryEntry("during");library.AddNewElement(during);
                Check(library.RemoveElement(removed),"library removal during recovery succeeds");
                library.SaveXML();
                Check(File.ReadAllText(path).Contains("disk-a")&&!File.ReadAllText(path).Contains("during"),"pending edits cannot replace the locked-source snapshot before recovery commits");
                release.Set();Check(recovery.Wait(5000)&&recovery.Result,"concurrent library recovery completes");
                string[] expected={"before","disk-a","disk-b","during"};
                Check(library.Elements().Select(e=>e.Name).OrderBy(x=>x).SequenceEqual(expected.OrderBy(x=>x)),"recovery merges live additions and preserves live removals");
                var saved=new XmlDocument();saved.Load(path);
                Check(saved.SelectNodes("XML/Elements/Element/Name").Cast<XmlNode>().Select(n=>n.InnerText).OrderBy(x=>x).SequenceEqual(expected.OrderBy(x=>x)),"the merged library is persisted without losing the concurrent edit");
                var after=LibraryEntry("after");library.AddNewElement(after);library.SaveXML();
                Check(library.Elements().Select(e=>e.ID).Distinct().Count()==5&&int.Parse(after.ID)>int.Parse(during.ID),"new entries use unique IDs after the merged library is committed");
            } finally { release.Set();recovery.Wait(5000); }
        }
    }

    static void RecoverLockedBackups() {
        Type atomic=typeof(Main).Assembly.GetType("MegaDownloader.AtomicFile");
        var load=atomic.GetMethod("TryLoadXmlWithRecoveryInfo",shared);
        var reload=atomic.GetMethod("TryReloadAfterTransientFailure",shared);
        foreach(bool missingPrimary in new[]{false,true}) {
            string path=Path.Combine(root,"backup-only-"+missingPrimary+".xml");
            if(!missingPrimary)File.WriteAllText(path,"<State>broken");
            File.WriteAllText(path+".bak","<State source='backup'/>");
            object[] args={path,null,false,false,null,1,0};
            using(var locked=new FileStream(path+".bak",FileMode.Open,FileAccess.Read,FileShare.None)) {
                Check(!(bool)load.Invoke(null,args)&&(bool)args[3],"a backup lock is classified as transient: missing="+missingPrimary);
            }
            object[] recovered={path,args[4],null};
            Check((bool)reload.Invoke(null,recovered)&&((XmlDocument)recovered[2]).DocumentElement.GetAttribute("source")=="backup","backup recovery retries the source that was actually locked: missing="+missingPrimary);
        }
        {
            string path=Path.Combine(root,"primary-lock-policy.xml");
            File.WriteAllText(path,"<State source='primary'/>");File.WriteAllText(path+".bak","<State source='stale'/>");
            object[] args={path,null,false,false,null,1,0};
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))Check(!(bool)load.Invoke(null,args)&&(bool)args[3],"primary lock is classified as transient");
            File.WriteAllText(path,"<State>broken");object[] recovered={path,args[4],null};
            Check(!(bool)reload.Invoke(null,recovered),"a previously locked primary never silently falls back to a stale backup");
        }
        var previousProxy=WebRequest.DefaultWebProxy;
        try {
            string path=Path.Combine(root,"config-backup-recovery.xml");
            File.WriteAllText(path,"<Configuration>broken");
            File.WriteAllText(path+".bak","<Configuration><RutaDefecto>backup-path</RutaDefecto><ResetearErroresMigratedV25>true</ResetearErroresMigratedV25></Configuration>");
            Configuracion config;
            using(var locked=new FileStream(path+".bak",FileMode.Open,FileAccess.Read,FileShare.None))config=FileBacked<Configuracion>(path);
            Check(config.LoadTransientError&&config.TryRecoverFromTransientLock()&&config.RutaDefecto=="backup-path","configuration recovers from an unlocked backup through its public recovery path");
            config.GuardarXML(true);var saved=new XmlDocument();saved.Load(path);
            Check(saved.DocumentElement.SelectSingleNode("RutaDefecto").InnerText=="backup-path","recovered configuration can be saved without writing defaults");
            string libraryPath=Path.Combine(root,"library-backup-recovery.xml");
            File.WriteAllText(libraryPath,"<XML>broken");File.WriteAllText(libraryPath+".bak","<XML><Elements nextID='2'><Element><ID>1</ID><Name>backup-movie</Name></Element></Elements></XML>");
            var library=FileBacked<StreamingLibrary>(libraryPath);
            using(var locked=new FileStream(libraryPath+".bak",FileMode.Open,FileAccess.Read,FileShare.None))library.LoadXML();
            library.AddNewElement(LibraryEntry("pending-movie"));
            Check(library.TryRecoverFromTransientLock()&&!library.LoadTransientError&&library.Elements().Count==2,"library backup recovery retains pending additions");
            var persisted=new XmlDocument();persisted.Load(libraryPath);
            Check(persisted.SelectNodes("XML/Elements/Element").Count==2,"library backup recovery writes both saved and pending entries");
        } finally { WebRequest.DefaultWebProxy=previousProxy; }
        var fields=new[]{"_LoadTransientError","_LoadCorruptError","_PreserveBackupOnNextSave","_LastSavedXML","_TransientSkipLogged"}.Select(n=>typeof(Paquete).GetField(n,shared)).ToArray();
        object[] originals=fields.Select(f=>f.GetValue(null)).ToArray();
        try {
            string path=Path.Combine(root,"queue-backup-recovery.xml");
            File.WriteAllText(path,"<ListaPaquetes>broken");File.WriteAllText(path+".bak","<ListaPaquetes><Paquete><Nombre>backup-package</Nombre><ListaFicheros/></Paquete></ListaPaquetes>");
            using(var locked=new FileStream(path+".bak",FileMode.Open,FileAccess.Read,FileShare.None))typeof(Paquete).GetMethod("CargarDesdeRuta",shared).Invoke(null,new object[]{path});
            var restored=(List<Paquete>)typeof(Paquete).GetMethod("TryReloadFromPath",shared).Invoke(null,new object[]{path});
            Check(restored.Count==1&&restored[0].Nombre=="backup-package"&&Paquete.HasTransientLoadError,"queue backup is recovered with protection retained until merge");
            Paquete.CommitTransientRecovery();Check(!Paquete.HasTransientLoadError,"queue backup recovery unlocks writes only at commit");
        } finally { for(int i=0;i<fields.Length;i++)fields[i].SetValue(null,originals[i]); }
    }
}
