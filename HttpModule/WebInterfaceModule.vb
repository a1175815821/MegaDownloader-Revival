Imports System
Imports HttpServer
Imports System.IO
Imports HttpServer.Sessions
Imports HttpServer.HttpModules
Imports System.IO.Compression
Imports System.Collections.Generic


Public Class WebInterfaceModule
    Inherits HttpModule


    ' P0-3：只依赖 IDownloaderService（9 方法 + DownloaderEstado），不再持有 Main 窗体实例。
    ' 实现仍是 Main（ServidorWebController.StartWebServer 传入 Me），行为不变。
    Public Downloader As IDownloaderService


    Public Const PaginaLogin As String = "/login"
    Public Const PaginaLogout As String = "/logout"
    Public Const PaginaMain As String = "/main"
    Public Const PaginaCSS As String = "/style.css"
    Public Const PaginaFavIcon As String = "/favicon.ico"
    Public Const PaginaAjaxStatus As String = "/ajax_status"
    Public Const PaginaAjaxStop As String = "/ajax_stopdownload"
    Public Const PaginaAjaxPlay As String = "/ajax_resumedownload"
    Public Const PaginaAjaxAddLink As String = "/ajax_addlink"
    ' Web 远控 2.0: 队列 JSON 快照与单任务动作(POST + CSRF)。
    Public Const PaginaAjaxQueue As String = "/ajax_queue"
    Public Const PaginaAjaxAction As String = "/ajax_action"
    Public Const PaginaAjaxLimit As String = "/ajax_limit"
    Public Const PaginaAjaxPreview As String = "/ajax_preview"
    Public Const PaginaAjaxLog As String = "/ajax_log"

    Public Const CONST_CONTENT As String = "%CONTENT%"
    Public Const CONST_HEAD As String = "%HEAD%"
    Public Const CONST_JAVASCRIPT As String = "%JAVASCRIPT%"
    Public Const CONST_TITLE As String = "%TITLE%"
    Public Const CONST_ERROR As String = "%ERROR%"

    ' 自管会话 cookie:HttpServer 自带会话 cookie 无法附加 HttpOnly/SameSite,
    ' 改由 WebAuthSessionStore 下发 Sd_remote_auth(带 HttpOnly + SameSite=Lax)。
    Private Const AuthCookieName As String = "Sd_remote_auth"


    Public XmlTemplateData As Xml.XmlDocument = Nothing
    ' Per-request state. The HttpServer framework dispatches each request on a
    ' thread-pool thread inside an isolated ExecutionContext, so AsyncLocal keeps
    ' concurrent requests from overwriting each other's response (a plain instance
    ' field is shared by every request because the module is constructed once).
    Private Shared _RespuestaAjaxLocal As New System.Threading.AsyncLocal(Of String)

    ' 登录口令校验。旧实现存无盐 MD5——同样的哈希可被彩虹表直接反查。
    ' 现改为：每次启动生成随机 salt，内存中仅保留 PBKDF2 派生值；salt 是
    ' 进程内随机数，彩虹表/预计算完全失效，比对用常量时间比较。
    Private _PasswordSalt As Byte()
    Private _PasswordHash As Byte()
    Private ReadOnly _Sessions As WebAuthSessionStore

    Private Shared Function DeriveLoginHash(ByVal password As String, ByVal salt As Byte()) As Byte()
        Using pbkdf2 As New Security.Cryptography.Rfc2898DeriveBytes(password, salt, 100000)
            Return pbkdf2.GetBytes(32)
        End Using
    End Function

    ' 登录限速:每次登录尝试都在请求线程上同步执行 PBKDF2(100k 次),
    ' 无限速的 POST 轰炸会打满线程池使整个 Web 服务不可用。
    ' 两道闸:并发上限 + 按来源 IP 分桶的滑动窗口失败锁定(避免单一来源把所有人锁死)。
    Private Shared ReadOnly _LoginRateLock As New Object
    Private Shared ReadOnly _LoginFailuresByClient As New Dictionary(Of String, List(Of Date))(StringComparer.Ordinal)
    Private Shared _ActiveLogins As Integer = 0
    Private Const MaxConcurrentLogins As Integer = 4
    Private Const MaxLoginFailuresPerWindow As Integer = 10
    Private Const LoginFailureWindowSeconds As Integer = 60
    Private Const MaxTrackedLoginClients As Integer = 256

    Private Shared Function LoginClientKey(ByRef request As HttpServer.IHttpRequest) As String
        Try
            If request IsNot Nothing AndAlso request.RemoteEndPoint IsNot Nothing AndAlso request.RemoteEndPoint.Address IsNot Nothing Then
                Return request.RemoteEndPoint.Address.ToString()
            End If
        Catch
        End Try
        Return "unknown"
    End Function

    ''' <summary>失败锁定窗口检查(按来源 IP):窗口内失败次数达到上限则拒绝服务</summary>
    Private Shared Function LoginLockedOut(ByVal clientKey As String) As Boolean
        SyncLock _LoginRateLock
            Dim cutoff As Date = Now.AddSeconds(-LoginFailureWindowSeconds)
            PruneLoginClients(cutoff)
            Dim list As List(Of Date) = Nothing
            If Not _LoginFailuresByClient.TryGetValue(clientKey, list) Then Return False
            list.RemoveAll(Function(d) d < cutoff)
            If list.Count = 0 Then
                _LoginFailuresByClient.Remove(clientKey)
                Return False
            End If
            Return list.Count >= MaxLoginFailuresPerWindow
        End SyncLock
    End Function

    Private Shared Sub RecordLoginFailure(ByVal clientKey As String)
        SyncLock _LoginRateLock
            Dim list As List(Of Date) = Nothing
            If Not _LoginFailuresByClient.TryGetValue(clientKey, list) Then
                list = New List(Of Date)
                _LoginFailuresByClient(clientKey) = list
            End If
            list.Add(Now)
        End SyncLock
    End Sub

    Private Shared Sub PruneLoginClients(ByVal cutoff As Date)
        If _LoginFailuresByClient.Count < MaxTrackedLoginClients Then Return
        Dim stale As New List(Of String)
        For Each pair As KeyValuePair(Of String, List(Of Date)) In _LoginFailuresByClient
            pair.Value.RemoveAll(Function(d) d < cutoff)
            If pair.Value.Count = 0 Then stale.Add(pair.Key)
        Next
        For Each key As String In stale
            _LoginFailuresByClient.Remove(key)
        Next
    End Sub

    Private Shared Function FixedTimeEquals(ByVal a As Byte(), ByVal b As Byte()) As Boolean
        If a Is Nothing OrElse b Is Nothing OrElse a.Length <> b.Length Then Return False
        Dim diff As Byte = 0
        For i As Integer = 0 To a.Length - 1
            diff = diff Or (a(i) Xor b(i))
        Next
        Return diff = 0
    End Function
    Private _TitlePersonalizado As String
    Private _TimeoutSesion As Integer
    Private _Language As String
    ' 用户自带模板可能仍引用外部 CDN 脚本;严格的 CSP 只用于内置自包含页面,
    ' 避免把既有的自定义模板一刀切拦掉。
    Private _PlantillaPersonalizada As Boolean

    ' 页面文案键:服务端渲染主页面时注入 var L10N={...},JS 按 L(key, fallback) 取。
    ' 缺失的键由 Language.GetText 回落到 en-US;新增键已同步进 11 个语言包。
    Private Shared ReadOnly L10nKeys As String() = {
        "Start", "Stop", "Pause", "Password", "Quota_RetryNow",
        "WebRemote_Refresh", "WebRemote_Logout", "WebRemote_Active", "WebRemote_Queued", "WebRemote_Failed",
        "WebRemote_Done", "WebRemote_SpeedLimit", "WebRemote_Apply", "WebRemote_AddLinks", "WebRemote_PackageName",
        "WebRemote_CreateDirectory", "WebRemote_Preview", "WebRemote_PreviewSummary", "WebRemote_PreviewFolders",
        "WebRemote_PreviewFiles", "WebRemote_PreviewInvalid", "WebRemote_PreviewFailed", "WebRemote_Queue",
        "WebRemote_FilterName", "WebRemote_FilterAria", "WebRemote_FilterGroup", "WebRemote_All",
        "WebRemote_RetryAllFailed", "WebRemote_CleanCompleted", "WebRemote_NoTasks", "WebRemote_NoTasksMatch",
        "WebRemote_NoFiles", "WebRemote_Resume", "WebRemote_Retry", "WebRemote_Remove",
        "WebRemote_RemoveTaskConfirm", "WebRemote_RemovePackageConfirm", "WebRemote_RemoveCompletedConfirm",
        "WebRemote_ConnLost", "WebRemote_QuotaWait", "WebRemote_QuotaFailed", "WebRemote_Schedule",
        "WebRemote_ScheduleActiveNow", "WebRemote_ScheduleOutsideWindow", "WebRemote_Starting", "WebRemote_Stopping",
        "WebRemote_Adding", "WebRemote_OrderFailed", "WebRemote_PasteLink", "WebRemote_CouldNotAdd",
        "WebRemote_ActionFailed", "WebRemote_InvalidLimit", "WebRemote_LimitRemoved", "WebRemote_LimitSet",
        "WebRemote_LimitPill", "WebRemote_Working", "WebRemote_Unnamed", "WebRemote_PackageFallback",
        "WebRemote_StateVerifying", "WebRemote_StatePreparing", "WebRemote_StateDownloading", "WebRemote_StatePaused",
        "WebRemote_StateDone", "WebRemote_StateVerifyingMd5", "WebRemote_StateExtracting", "WebRemote_StateFailed",
        "WebRemote_StateWaitingVolumes", "WebRemote_StateStopped", "WebRemote_PermanentError", "WebRemote_DownloadFailed",
        "WebRemote_ETA", "WebRemote_EnableNotifications", "WebRemote_NotificationsOn", "WebRemote_NotifyDone",
        "WebRemote_NotifyFailed", "WebRemote_NotifyQuota", "WebRemote_RecentLog", "WebRemote_LogEmpty",
        "WebRemote_LogUnavailable", "WebRemote_Login", "WebRemote_LinksAdded", "WebRemote_AnnounceFailed",
        "WebRemote_AnnounceDone", "WebRemote_PresetAria", "WebRemote_SpeedLimitAria", "WebRemote_SpeedLimitTitle",
        "WebRemote_FailedCount"
    }

    Public Sub New(ByVal Downloader As IDownloaderService, _
                   ByVal TemplatePath As String, _
                   ByVal Password As String, _
                   ByVal TituloVentana As String, _
                   ByVal TimeOutSesion As Integer, _
                   ByVal LanguageCode As String)
        _PlantillaPersonalizada = Not String.IsNullOrEmpty(TemplatePath) AndAlso File.Exists(TemplatePath)
        If String.IsNullOrEmpty(TemplatePath) OrElse Not File.Exists(TemplatePath) Then

            For Each resname As String In Reflection.Assembly.GetExecutingAssembly().GetManifestResourceNames
                If resname.EndsWith("XmlTemplateData.xml") Then
                    Using stream As Stream = Reflection.Assembly.GetExecutingAssembly.GetManifestResourceStream(resname)
                        Using reader As New StreamReader(stream)
                            XmlTemplateData = New Xml.XmlDocument
                            XmlTemplateData.LoadXml(reader.ReadToEnd)
                        End Using
                    End Using
                    Exit For
                End If
            Next
        Else
            XmlTemplateData = New Xml.XmlDocument
            XmlTemplateData.Load(TemplatePath)
        End If


        CheckTemplate()

        If String.IsNullOrEmpty(TituloVentana) Then
            Me._TitlePersonalizado = InternalConfiguration.ObtenerNombreApp & InternalConfiguration.ObtenerValueFromInternalConfig("VERSION_MEGADOWNLOADER")
        Else
            Me._TitlePersonalizado = TituloVentana
        End If
        Me.Downloader = Downloader
        Me._TimeoutSesion = TimeOutSesion
        Me._Language = LanguageCode
        Me._Sessions = New WebAuthSessionStore(AuthCookieName, TimeOutSesion)
        Dim salt(15) As Byte
        Using rng As New Security.Cryptography.RNGCryptoServiceProvider()
            rng.GetBytes(salt)
        End Using
        Me._PasswordSalt = salt
        Me._PasswordHash = DeriveLoginHash(Password, salt)
    End Sub

    Private Sub CheckTemplate()
        If XmlTemplateData Is Nothing Then Throw New ApplicationException("Error template not found")
        If XmlTemplateData.DocumentElement.SelectSingleNode("Template/HtmlTemplate") Is Nothing Then
            Throw New ApplicationException("Template is not correct, missing node Template/HtmlTemplate")
        End If
        If XmlTemplateData.DocumentElement.SelectSingleNode("Template/FavIcon") Is Nothing Then
            Throw New ApplicationException("Template is not correct, missing node Template/FavIcon")
        End If
        If XmlTemplateData.DocumentElement.SelectSingleNode("Template/FavIconMimeType") Is Nothing Then
            Throw New ApplicationException("Template is not correct, missing node Template/FavIconMimeType")
        End If
        If XmlTemplateData.DocumentElement.SelectSingleNode("Content/HeadMain") Is Nothing Then
            Throw New ApplicationException("Template is not correct, missing node Content/HeadMain")
        End If
        If XmlTemplateData.DocumentElement.SelectSingleNode("Content/BodyMain") Is Nothing Then
            Throw New ApplicationException("Template is not correct, missing node Content/BodyMain")
        End If
        If XmlTemplateData.DocumentElement.SelectSingleNode("Content/BodyJavaScript") Is Nothing Then
            Throw New ApplicationException("Template is not correct, missing node Content/BodyJavaScript")
        End If
        If XmlTemplateData.DocumentElement.SelectSingleNode("Content/BodyLogin") Is Nothing Then
            Throw New ApplicationException("Template is not correct, missing node Content/BodyLogin")
        End If
        If XmlTemplateData.DocumentElement.SelectSingleNode("Content/CSS") Is Nothing Then
            Throw New ApplicationException("Template is not correct, missing node Content/CSS")
        End If

    End Sub



    Public Overrides Function Process(request As HttpServer.IHttpRequest, response As HttpServer.IHttpResponse, session As HttpServer.Sessions.IHttpSession) As Boolean

        SetHeaders(request, response)

        ResetRequestVar(request)

        ' 静态资源不建会话:避免每个 CSS/图标请求都产生一条会话记录,也不下发多余 cookie。
        Dim ruta As String = request.Uri.LocalPath
        Dim authSession As HttpServer.Sessions.IHttpSession = Nothing
        If ruta <> PaginaCSS AndAlso ruta <> PaginaFavIcon Then
            authSession = _Sessions.Resolve(request, response)
        End If

        If Not ComprobarAcceso(request, response, authSession) Then Return True
        If Not ProcesarPagina(request, response, authSession) Then Return True
        PintarPagina(request, response, authSession)

        Return True
    End Function

#Region "Funciones varias privadas"
    Private Shared _ErrorLocal As New System.Threading.AsyncLocal(Of String)
    Private Function IsPostBack(ByRef request As HttpServer.IHttpRequest) As Boolean
        Return request.Method = "POST"
    End Function

    ''' <summary>请求是否接受 JSON 响应(新页面所有 fetch 都带 Accept: application/json;
    ''' 旧自定义模板不发送该头,继续走原来的 HTML 片段输出以保持兼容)。</summary>
    Private Shared Function WantsJson(ByRef request As HttpServer.IHttpRequest) As Boolean
        Try
            Dim types As String() = request.AcceptTypes
            If types IsNot Nothing Then
                For Each t As String In types
                    If Not String.IsNullOrEmpty(t) AndAlso t.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
                Next
            End If
            Dim headers As System.Collections.Specialized.NameValueCollection = request.Headers
            If headers IsNot Nothing Then
                For Each key As String In headers.AllKeys
                    If String.Equals(key, "Accept", StringComparison.OrdinalIgnoreCase) Then
                        Dim value As String = headers(key)
                        If Not String.IsNullOrEmpty(value) AndAlso value.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
                    End If
                Next
            End If
        Catch
        End Try
        Return False
    End Function

    Private Shared Function JsonOk(Optional ByVal message As String = Nothing) As String
        If String.IsNullOrEmpty(message) Then Return "{""ok"":true}"
        Return Newtonsoft.Json.JsonConvert.SerializeObject(New With {.ok = True, .message = message})
    End Function

    Private Shared Function JsonError(ByVal message As String) As String
        Return Newtonsoft.Json.JsonConvert.SerializeObject(New With {.ok = False, .error = If(message, "")})
    End Function

    Private Sub ResetRequestVar(ByRef request As HttpServer.IHttpRequest)
        If Not IsPostBack(request) Then ' Pedimos datos; si es un POST, es que enviamos al servidor
            _ErrorLocal.Value = ""
        End If
    End Sub

    Private Sub SetHeaders(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse)
        response.AddHeader("Server", "Internal")
        ' Web 远控 2.0 加固:页面自包含,只允许同源资源与内联脚本/样式。
        ' 禁止被嵌入(点击劫持)、禁止 MIME 嗅探、不泄漏 Referer。
        response.AddHeader("X-Content-Type-Options", "nosniff")
        response.AddHeader("X-Frame-Options", "DENY")
        response.AddHeader("Referrer-Policy", "no-referrer")
        If Not _PlantillaPersonalizada Then
            response.AddHeader("Content-Security-Policy",
                "default-src 'none'; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; " &
                "connect-src 'self'; img-src 'self' data:; form-action 'self'; base-uri 'none'; frame-ancestors 'none'")
        End If
        ' 动态页面/JSON 不允许缓存(队列快照含任务名与错误文本);CSS 与图标仍走长期缓存。
        Dim ruta As String = request.Uri.LocalPath
        If ruta <> PaginaCSS AndAlso ruta <> PaginaFavIcon Then
            response.AddHeader("Cache-Control", "no-store")
        End If
    End Sub
    Private Sub SetCSSControlCache(ByRef response As HttpServer.IHttpResponse)
        response.AddHeader("Cache-Control", "public, max-age=604800") ' Una semana, 3600*24*7
    End Sub


    Private Function UsuarioLogueado(ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        If session Is Nothing Then Return False
        Dim resultado As Boolean = (session("Logueado") IsNot Nothing AndAlso CStr(session("Logueado")) = "1")
        If resultado And Me._TimeoutSesion > 0 Then
            ' 登录时记双时钟:LoginDate=本次登录时刻(绝对上限基准),IdleSince=最近一次
            ' 已认证活动时刻。远程主页面每 2.5s 自动轮询,若每次轮询都续期同一个
            ' LoginDate,绝对上限会被无限滑动——页面开着会话永不过期,设置的「超时
            ' 会话」等于没生效。改为 idle 滑动 + absolute 封顶:主页面轮询仍能保持
            ' 活跃会话不被踢,但从登录起超过上限时长必须重新登录。
            Dim loginDate As Date? = Nothing
            If session("LoginDate") IsNot Nothing AndAlso TypeOf (session("LoginDate")) Is Date Then
                loginDate = CDate(session("LoginDate"))
            End If
            Dim idleSince As Date = loginDate.GetValueOrDefault(Now)
            If session("IdleSince") IsNot Nothing AndAlso TypeOf (session("IdleSince")) Is Date Then
                idleSince = CDate(session("IdleSince"))
            End If
            Dim absoluteExpired As Boolean = loginDate.HasValue AndAlso
                loginDate.Value.AddSeconds(Me._TimeoutSesion) <= Now
            Dim idleExpired As Boolean = idleSince.AddSeconds(Me._TimeoutSesion) <= Now
            If absoluteExpired OrElse idleExpired Then
                session("Logueado") = Nothing
                session("LoginDate") = Nothing
                session("IdleSince") = Nothing
                resultado = False
            Else
                ' 活动续期只刷 idle 时钟(绝对上限那只钟不动)。
                session("IdleSince") = Now
                ' 旧会话兼容:没有 IdleSince 时先种上;LoginDate 缺失时不当场判定过期,
                ' 本次活动即成为它的起点(下一次验证起双时钟齐备)。
                If Not loginDate.HasValue Then session("LoginDate") = Now
            End If
        End If
        Return resultado
    End Function

#End Region


    ''' <summary>
    ''' Examina el usuario y la página solicitada para redirigir a donde haga falta.
    ''' </summary>
    ''' <param name="request"></param>
    ''' <param name="response"></param>
    ''' <param name="session"></param>
    ''' <returns>Devuelve true si se puede que continuar, false si hay que abortar</returns>
    ''' <remarks></remarks>
    Private Function ComprobarAcceso(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean


        ' Miramos si hace falta loguearse
        Dim PaginaRequiereLogueo As Boolean = False
        Dim PaginaAjax As Boolean = False
        Select Case request.Uri.LocalPath
            Case PaginaMain
                PaginaRequiereLogueo = True
            Case PaginaAjaxStatus, PaginaAjaxStop, PaginaAjaxPlay, PaginaAjaxAddLink, PaginaAjaxQueue, PaginaAjaxAction, PaginaAjaxLimit, PaginaAjaxPreview, PaginaAjaxLog
                PaginaRequiereLogueo = True
                PaginaAjax = True
        End Select


        If PaginaRequiereLogueo AndAlso Not UsuarioLogueado(session) Then
            If PaginaAjax Then
                ' R-P3-1: UTF8Encoding(False) 明确不写 BOM(照抄 StreamingLibraryModule.vb:202)。
                ' Encoding.UTF8 静态实例带 preamble,会把 EF BB BF 写进响应体开头,
                ' 严格 JSON 解析的前端逻辑会失败。
                Using writer As New StreamWriter(response.Body, New System.Text.UTF8Encoding(False), 1024, leaveOpen:=True)
                    Dim ruta As String = request.Uri.LocalPath
                    If ruta = PaginaAjaxQueue OrElse ruta = PaginaAjaxAction OrElse ruta = PaginaAjaxLimit _
                       OrElse ruta = PaginaAjaxPreview OrElse ruta = PaginaAjaxLog Then
                        ' JSON 端点始终回 JSON,前端按 ok 字段处理 401。
                        response.Status = Net.HttpStatusCode.Unauthorized
                        writer.Write("{""ok"":false,""error"":""Error, session expired""}")
                    Else
                        writer.Write(ErrorAjax(Language.GetText("Error, session expired")))
                    End If
                    writer.Flush()
                End Using
                Return False
            Else
                response.Redirect(PaginaLogin)
                Return False
            End If

        Else

            ' Comprobamos que la página sea válida, sino lo enviamos a main
            Select Case request.Uri.LocalPath
                Case PaginaLogin, PaginaLogout, PaginaMain, PaginaCSS, PaginaFavIcon, _
                     PaginaAjaxStatus, PaginaAjaxPlay, PaginaAjaxStop, PaginaAjaxAddLink, _
                     PaginaAjaxQueue, PaginaAjaxAction, PaginaAjaxLimit, PaginaAjaxPreview, PaginaAjaxLog
                    Return True
                Case Else
                    response.Redirect(PaginaMain)
                    Return False
            End Select
        End If

    End Function

    Private Function ProcesarPagina(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        Select Case request.Uri.LocalPath
            Case PaginaLogin
                Return ProcesoLogin(request, response, session)
            Case PaginaLogout
                Return ProcesoLogout(request, response, session)
            Case PaginaAjaxAddLink
                Return ProcesoAddLinks(request, response, session)
            Case PaginaAjaxStop
                Return ProcesoStop(request, response, session)
            Case PaginaAjaxPlay
                Return ProcesoPlay(request, response, session)
            Case PaginaAjaxStatus
                Return ProcesoStatus(request, response, session)
            Case PaginaAjaxQueue
                Return ProcesoQueue(request, response, session)
            Case PaginaAjaxAction
                Return ProcesoAction(request, response, session)
            Case PaginaAjaxLimit
                Return ProcesoLimit(request, response, session)
            Case PaginaAjaxPreview
                Return ProcesoPreview(request, response, session)
            Case PaginaAjaxLog
                Return ProcesoLog(request, response, session)
        End Select
        Return True
    End Function

    Private Sub PintarPagina(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession)
        ' Icono: (no es texto así que lo tratamos de forma distinta)
        Select Case request.Uri.LocalPath
            Case PaginaFavIcon
                response.AddHeader("Content-Type", FavIconMimeType)
                Dim writer As New BinaryWriter(response.Body)
                writer.Write(Convert.FromBase64String(FavIconBase64))
                writer.Flush()
                SetCSSControlCache(response)
                Exit Sub
        End Select


        Dim responseBody As New System.Text.StringBuilder


        Select Case request.Uri.LocalPath
            Case PaginaAjaxStatus, PaginaAjaxPlay, PaginaAjaxStop, PaginaAjaxAddLink
                ' 旧端点:新页面带 Accept: application/json 时回 JSON,旧模板保持 HTML 片段。
                If WantsJson(request) Then response.AddHeader("Content-Type", "application/json; charset=utf-8")
                responseBody.Append(CargarAjax)
            Case PaginaAjaxQueue, PaginaAjaxAction, PaginaAjaxLimit, PaginaAjaxPreview, PaginaAjaxLog
                response.AddHeader("Content-Type", "application/json; charset=utf-8")
                responseBody.Append(CargarAjax)
            Case PaginaCSS
                response.AddHeader("Content-Type", "text/css")
                responseBody.Append(CSS)
                SetCSSControlCache(response)
            Case PaginaLogin
                responseBody.Append(PintarPaginaLogin)
            Case PaginaMain
                responseBody.Append(PintarPaginaMain(session))

        End Select

        ComprimirRespuesta(request, response, responseBody.ToString)
    End Sub

    Private Sub ComprimirRespuesta(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef ResponseBody As String)

        Dim acceptEncoding As String = request.Headers("Accept-Encoding")

        If Not String.IsNullOrEmpty(acceptEncoding) AndAlso acceptEncoding.ToLower.Contains("gzip") Then
            response.AddHeader("Content-Encoding", "gzip")


            Dim bytes As Byte() = Text.UTF8Encoding.UTF8.GetBytes(ResponseBody)
            Using memWriter As New MemoryStream
                Using writer As New GZipStream(memWriter, CompressionMode.Compress)
                    writer.Write(bytes, 0, bytes.Length)
                    writer.Flush()
                End Using
                bytes = memWriter.ToArray
                response.Body.Write(bytes, 0, bytes.Length)
            End Using
        Else
            ' R-P3-1: UTF8Encoding(False) 明确不写 BOM(与 gzip 分支的 GetBytes 路径及
            ' StreamingLibraryModule.vb:202 行为一致);Encoding.UTF8 静态实例会带
            ' preamble 写入响应体。
            Using writer As New StreamWriter(response.Body, New System.Text.UTF8Encoding(False), 1024, leaveOpen:=True)
                writer.Write(ResponseBody)
                writer.Flush()
            End Using
        End If
    End Sub

#Region "Proceso páginas"

    Private Function ProcesoStatus(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        If WantsJson(request) Then
            Dim estadoJson As String = "parado"
            Select Case Downloader.ControlRemotoObtenerEstado
                Case DownloaderEstado.Descargando : estadoJson = "descargando"
                Case DownloaderEstado.Pausa : estadoJson = "pausa"
            End Select
            _RespuestaAjaxLocal.Value = Newtonsoft.Json.JsonConvert.SerializeObject(New With {
                .ok = True,
                .estado = estadoJson,
                .velocidad = Downloader.ControlRemotoObtenerVelocidad,
                .activas = Downloader.ControlRemotoObtenerDescargasActivas,
                .enCola = Downloader.ControlRemotoObtenerDescargasEnCola,
                .erroneas = Downloader.ControlRemotoObtenerDescargasErroneas,
                .completadas = Downloader.ControlRemotoObtenerDescargasCompletadas,
                .hora = Now.ToString("HH:mm:ss")
            })
            Return True
        End If
        _RespuestaAjaxLocal.Value = "<span class='StatusMuyImportante'><strong>" & Language.GetText("Status") & "</strong>: "
        Select Case Downloader.ControlRemotoObtenerEstado
            Case DownloaderEstado.Descargando
                _RespuestaAjaxLocal.Value &= "<span class='iconPlay'>" & Language.GetText("Downloading") & "</span>"
            Case DownloaderEstado.Parado
                _RespuestaAjaxLocal.Value &= "<span class='iconPause'>" & Language.GetText("Stopped") & "</span>"
            Case DownloaderEstado.Pausa
                _RespuestaAjaxLocal.Value &= "<span class='iconPause'>" & Language.GetText("Paused") & "</span>"

        End Select
        _RespuestaAjaxLocal.Value &= "</span><br/>" & vbNewLine
        _RespuestaAjaxLocal.Value &= "<span class='StatusImportante'><strong>" & Language.GetText("Speed") & "</strong>: "
        Dim v As Decimal? = Downloader.ControlRemotoObtenerVelocidad
        If v.HasValue Then
            _RespuestaAjaxLocal.Value &= PintarVelocidadDescarga(v.Value)
        Else
            _RespuestaAjaxLocal.Value &= "-"
        End If
        _RespuestaAjaxLocal.Value &= "</span><br/>" & vbNewLine
        _RespuestaAjaxLocal.Value &= "<span class='StatusImportante'><strong>" & Language.GetText("Active downloads") & "</strong>: "
        Dim da As Integer? = Downloader.ControlRemotoObtenerDescargasActivas
        If da.HasValue Then
            _RespuestaAjaxLocal.Value &= da.Value.ToString
        Else
            _RespuestaAjaxLocal.Value &= "-"
        End If
        _RespuestaAjaxLocal.Value &= "</span><br/>" & vbNewLine
        _RespuestaAjaxLocal.Value &= "<span><strong>" & Language.GetText("Queued, error, completed") & "</strong>: <span style='white-space:nowrap;'>"
        Dim dec As Integer? = Downloader.ControlRemotoObtenerDescargasEnCola
        Dim de As Integer? = Downloader.ControlRemotoObtenerDescargasErroneas
        Dim dc As Integer? = Downloader.ControlRemotoObtenerDescargasCompletadas
        If dec.HasValue Then
            _RespuestaAjaxLocal.Value &= dec.Value.ToString & " / "
        Else
            _RespuestaAjaxLocal.Value &= "- / "
        End If
        If de.HasValue Then
            _RespuestaAjaxLocal.Value &= de.Value.ToString & " / "
        Else
            _RespuestaAjaxLocal.Value &= "- / "
        End If
        If dc.HasValue Then
            _RespuestaAjaxLocal.Value &= dc.Value.ToString
        Else
            _RespuestaAjaxLocal.Value &= "-"
        End If
        _RespuestaAjaxLocal.Value &= "</span></span><br/>" & vbNewLine
        _RespuestaAjaxLocal.Value &= "<span><strong>" & Language.GetText("Hour") & "</strong>: "
        _RespuestaAjaxLocal.Value &= Now.ToString("HH:mm:ss")
        _RespuestaAjaxLocal.Value &= "</span>"

        Return True
    End Function

    ' Web 远控 2.0: 队列快照(JSON)。Downloader 实现返回完整 JSON 文本;
    ' 任何异常都转成 JSON 错误而不是让请求悬空(HttpServer 在异常逃逸时不写响应)。
    Private Function ProcesoQueue(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        Try
            _RespuestaAjaxLocal.Value = Downloader.ControlRemotoObtenerCola()
        Catch ex As Exception
            Log.WriteError("Remote queue snapshot failed: " & Log.SafeException(ex))
            response.Status = Net.HttpStatusCode.InternalServerError
            _RespuestaAjaxLocal.Value = JsonError("Queue unavailable")
        End Try
        Return True
    End Function

    ' Web 远控 2.0: 单任务动作(POST + CSRF)。成功 {"ok":true},失败 {"ok":false,"error":...}。
    Private Function ProcesoAction(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        If Not IsPostBack(request) OrElse Not ValidateCsrf(request, session) Then
            _RespuestaAjaxLocal.Value = JsonError("Forbidden")
            Return True
        End If
        Dim id As String = ""
        Dim accion As String = ""
        If request.Param IsNot Nothing Then
            If request.Param.Item("id") IsNot Nothing Then id = request.Param.Item("id").Value
            If request.Param.Item("action") IsNot Nothing Then accion = request.Param.Item("action").Value
        End If
        Dim errorTexto As String = ""
        Try
            errorTexto = Downloader.ControlRemotoAccionCola(id, accion)
        Catch ex As Exception
            Log.WriteError("Remote queue action failed: " & Log.SafeException(ex))
            errorTexto = "Action failed"
        End Try
        _RespuestaAjaxLocal.Value = If(String.IsNullOrEmpty(errorTexto), JsonOk(), JsonError(errorTexto))
        Return True
    End Function

    ' Web 远控 2.0: 远程调整全局限速(POST + CSRF)。成功 {"ok":true},失败 {"ok":false,"error":...}。
    Private Function ProcesoLimit(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        If Not IsPostBack(request) OrElse Not ValidateCsrf(request, session) Then
            _RespuestaAjaxLocal.Value = JsonError("Forbidden")
            Return True
        End If
        Dim texto As String = ""
        If request.Param IsNot Nothing AndAlso request.Param.Item("limit") IsNot Nothing Then
            texto = request.Param.Item("limit").Value
        End If
        Dim kbs As Integer
        If Not Integer.TryParse(If(texto, "").Trim(), kbs) OrElse kbs < 0 Then
            _RespuestaAjaxLocal.Value = JsonError(Language.GetText("Invalid speed limit"))
            Return True
        End If
        Dim errorTexto As String = ""
        Try
            errorTexto = Downloader.ControlRemotoFijarLimite(kbs)
        Catch ex As Exception
            Log.WriteError("Remote speed limit failed: " & Log.SafeException(ex))
            errorTexto = "Action failed"
        End Try
        _RespuestaAjaxLocal.Value = If(String.IsNullOrEmpty(errorTexto), JsonOk(), JsonError(errorTexto))
        Return True
    End Function

    ' Web 远控 2.0: 加链预览(POST + CSRF)。只解析/展开,不创建包或文件。
    Private Function ProcesoPreview(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        If Not IsPostBack(request) OrElse Not ValidateCsrf(request, session) Then
            _RespuestaAjaxLocal.Value = JsonError("Forbidden")
            Return True
        End If
        Dim links As String = ""
        If request.Param IsNot Nothing AndAlso request.Param.Item("links") IsNot Nothing Then
            links = request.Param.Item("links").Value
        End If
        If String.IsNullOrWhiteSpace(links) Then
            _RespuestaAjaxLocal.Value = JsonError(Language.GetText("Invalid links"))
            Return True
        End If
        Try
            _RespuestaAjaxLocal.Value = Downloader.ControlRemotoPrevisualizarLinks(links)
        Catch ex As Exception
            Log.WriteError("Remote link preview failed: " & Log.SafeException(ex))
            response.Status = Net.HttpStatusCode.InternalServerError
            _RespuestaAjaxLocal.Value = JsonError("Preview failed")
        End Try
        Return True
    End Function

    ' Web 远控 2.0: 最近日志(只读,GET,需登录)。文本已在 Log 写入时脱敏。
    Private Function ProcesoLog(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        Try
            Dim entries As List(Of Log.RecentLogEntry) = Log.GetRecentEntries(100)
            Dim items As New List(Of Object)
            For Each e As Log.RecentLogEntry In entries
                items.Add(New With {.hora = e.Hora, .nivel = e.Nivel, .texto = e.Texto})
            Next
            _RespuestaAjaxLocal.Value = Newtonsoft.Json.JsonConvert.SerializeObject(New With {.ok = True, .entries = items})
        Catch ex As Exception
            Log.WriteError("Remote log read failed: " & Log.SafeException(ex))
            _RespuestaAjaxLocal.Value = JsonError("Log unavailable")
        End Try
        Return True
    End Function

    Private Shared Function PintarVelocidadDescarga(vel As Decimal) As String
        Dim Dato As String = "KB/s"
        If vel > 1024 Then
            Dato = "MB/s"
            vel = vel / 1024
        End If
        Return vel.ToString("F2") & " " & Dato
    End Function

    Private Function EnsureCsrf(ByRef session As HttpServer.Sessions.IHttpSession) As String
        If session("csrf") Is Nothing OrElse String.IsNullOrEmpty(CStr(session("csrf"))) Then
            session("csrf") = Guid.NewGuid().ToString("N")
        End If
        Return CStr(session("csrf"))
    End Function

    Private Function ValidateCsrf(ByRef request As HttpServer.IHttpRequest, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        If session Is Nothing Then Return False
        Dim expected As String = EnsureCsrf(session)
        If request.Param Is Nothing OrElse request.Param.Item("csrf") Is Nothing Then Return False
        Return String.Equals(request.Param.Item("csrf").Value, expected, StringComparison.Ordinal)
    End Function

    Private Function ProcesoStop(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        Dim asJson As Boolean = WantsJson(request)
        If Not IsPostBack(request) OrElse Not ValidateCsrf(request, session) Then
            _RespuestaAjaxLocal.Value = If(asJson, JsonError("Forbidden"), ErrorAjax("Forbidden"))
            Return True
        End If
        Downloader.ControlRemotoParar()
        Dim mensaje As String = Language.GetText("Download stopped")
        _RespuestaAjaxLocal.Value = If(asJson, JsonOk(mensaje), mensaje)
        Return True
    End Function

    Private Function ProcesoPlay(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        Dim asJson As Boolean = WantsJson(request)
        If Not IsPostBack(request) OrElse Not ValidateCsrf(request, session) Then
            _RespuestaAjaxLocal.Value = If(asJson, JsonError("Forbidden"), ErrorAjax("Forbidden"))
            Return True
        End If
        Dim blocked As String = Downloader.ControlRemotoDescargar()
        If String.IsNullOrEmpty(blocked) Then
            Dim mensaje As String = Language.GetText("Download started")
            _RespuestaAjaxLocal.Value = If(asJson, JsonOk(mensaje), mensaje)
        Else
            _RespuestaAjaxLocal.Value = If(asJson, JsonError(blocked),
                                            "<span class='error'>" & System.Web.HttpUtility.HtmlEncode(blocked) & "</span>")
        End If
        Return True
    End Function

    Private Function ProcesoLogin(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        If request.Param IsNot Nothing Then
            If request.Param.Item("Password") IsNot Nothing And IsPostBack(request) Then
                Dim clientKey As String = LoginClientKey(request)
                ' 登录限速:失败锁定(按来源 IP)或并发超限时直接拒绝,不执行 PBKDF2
                If LoginLockedOut(clientKey) Then
                    SetError(Language.GetText("Too many login attempts, please try again later"))
                    Return True
                End If
                If System.Threading.Interlocked.Increment(_ActiveLogins) > MaxConcurrentLogins Then
                    System.Threading.Interlocked.Decrement(_ActiveLogins)
                    SetError(Language.GetText("Too many login attempts, please try again later"))
                    Return True
                End If
                Try
                    Dim submittedPassword As String = If(request.Param.Item("Password").Value, "")
                    If FixedTimeEquals(DeriveLoginHash(submittedPassword, Me._PasswordSalt), Me._PasswordHash) Then
                        session("Logueado") = "1"
                        session("LoginDate") = Now
                        session("IdleSince") = Now
                        ' 每次登录轮换 CSRF token,避免登录前拿到的旧 token 被沿用(固定攻击)。
                        session("csrf") = Guid.NewGuid().ToString("N")
                        response.Redirect(PaginaMain)
                        Return False
                    Else
                        RecordLoginFailure(clientKey)
                        SetError(Language.GetText("Invalid password"))
                    End If
                Finally
                    System.Threading.Interlocked.Decrement(_ActiveLogins)
                End Try
            End If
        End If
        Return True
    End Function

    Private Function ProcesoLogout(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        ' 登出是状态变更:必须 POST + CSRF,否则第三方页面可用 <img src="/logout"> 把用户踢下线。
        ' GET /logout 不再登出,只按当前登录状态跳转。
        If IsPostBack(request) AndAlso ValidateCsrf(request, session) Then
            _Sessions.Destroy(session, request, response)
            response.Redirect(PaginaLogin)
            Return False
        End If
        If UsuarioLogueado(session) Then
            response.Redirect(PaginaMain)
        Else
            response.Redirect(PaginaLogin)
        End If
        Return False
    End Function

    Private Function ProcesoAddLinks(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        Dim asJson As Boolean = WantsJson(request)
        Dim invalidLinks As String = Language.GetText("Invalid links")
        _RespuestaAjaxLocal.Value = If(asJson, JsonError(invalidLinks), ErrorAjax(invalidLinks)) ' Por defecto mostramos un error, si va bien lo cambiamos
        If request.Param IsNot Nothing Then
            If request.Param.Item("links") IsNot Nothing And _
               request.Param.Item("pckname") IsNot Nothing And _
               request.Param.Item("createdirpck") IsNot Nothing And _
               IsPostBack(request) AndAlso ValidateCsrf(request, session) Then

                Dim links As String = request.Param.Item("links").Value
                Dim createdirpck As String = request.Param.Item("createdirpck").Value
                Dim pckname As String = request.Param.Item("pckname").Value

                If String.IsNullOrEmpty(links) Then
                    _RespuestaAjaxLocal.Value = If(asJson, JsonError(invalidLinks), ErrorAjax(invalidLinks))
                ElseIf createdirpck = "true" And String.IsNullOrEmpty(pckname) Then
                    Dim invalidName As String = Language.GetText("Invalid package name")
                    _RespuestaAjaxLocal.Value = If(asJson, JsonError(invalidName), ErrorAjax(invalidName))
                Else
                    Try
                        Dim respuesta As String = Downloader.ControlRemotoAgregarLinks(links, pckname, createdirpck = "true")
                        If String.IsNullOrEmpty(respuesta) Then
                            Dim okMsg As String = Language.GetText("Links added successfully")
                            _RespuestaAjaxLocal.Value = If(asJson, JsonOk(okMsg), okMsg)
                        Else
                            _RespuestaAjaxLocal.Value = If(asJson, JsonError(respuesta), ErrorAjax(respuesta))
                        End If
                    Catch ex As Exception
                        ' HttpServer does not send a response when the service exception escapes.
                        Log.WriteError("Remote add links failed: " & Log.SafeException(ex))
                        response.Status = Net.HttpStatusCode.InternalServerError
                        _RespuestaAjaxLocal.Value = If(asJson, JsonError("Could not add links"), ErrorAjax("Could not add links"))
                    End Try

                End If
            End If
        End If
        Return True
    End Function


#End Region

#Region "Pintado"

    Private Function PintarComun(ByRef str As String) As String
        Return str.Replace(CONST_CONTENT, "").Replace(CONST_ERROR, _ErrorLocal.Value).Replace(CONST_HEAD, "").Replace(CONST_JAVASCRIPT, "").Replace(CONST_TITLE, "")
    End Function

    ''' <summary>当前界面语言下的页面文案表(JSON),JS 侧按 L(key, fallback) 读取。</summary>
    Private Function BuildL10nJson() As String
        Dim map As New Dictionary(Of String, String)(StringComparer.Ordinal)
        For Each key As String In L10nKeys
            map(key) = Language.GetText(key)
        Next
        Dim json As String = Newtonsoft.Json.JsonConvert.SerializeObject(map)
        ' 防止 </script> 或 HTML 实体把注入的 JSON 截断/曲解。
        Return json.Replace("<", "\u003c").Replace(">", "\u003e").Replace("&", "\u0026")
    End Function

    Private Function PintarPaginaLogin() As String
        Dim body As String = BodyLogin() _
            .Replace("%PASSWORD_LABEL%", System.Web.HttpUtility.HtmlEncode(Language.GetText("Password"))) _
            .Replace("%LOGIN_BUTTON%", System.Web.HttpUtility.HtmlEncode(Language.GetText("WebRemote_Login")))
        Dim titulo As String = System.Web.HttpUtility.HtmlEncode(Language.GetText("WebRemote_Login"))
        Return PintarComun(Template.Replace(CONST_CONTENT, body).Replace(CONST_HEAD, HeadMain(False)).Replace(CONST_TITLE, titulo))
    End Function
    Private Function PintarPaginaMain(ByRef session As HttpServer.Sessions.IHttpSession) As String
        Dim csrf As String = EnsureCsrf(session)
        Dim bodyScript As String = BodyJavaScript()
        Dim js As String
        If bodyScript.IndexOf("<script", StringComparison.OrdinalIgnoreCase) >= 0 Then
            ' Legacy custom templates keep <script>...</script> inside BodyJavaScript:
            ' put CSRF/L10N in their own script block ahead of it so neither leaks as page text.
            js = "<script>" & vbNewLine &
                 "var CSRF_TOKEN='" & csrf & "';" & vbNewLine &
                 "var L10N=" & BuildL10nJson() & ";" & vbNewLine &
                 "</script>" & vbNewLine & bodyScript
        Else
            js = "<script>" & vbNewLine &
                 "var CSRF_TOKEN='" & csrf & "';" & vbNewLine &
                 "var L10N=" & BuildL10nJson() & ";" & vbNewLine &
                 bodyScript & vbNewLine &
                 "</script>"
        End If
        Dim titulo As String = System.Web.HttpUtility.HtmlEncode(If(Me._TitlePersonalizado, ""))
        Return PintarComun(Template.Replace( _
                            CONST_CONTENT, BodyMain).Replace( _
                            CONST_JAVASCRIPT, js).Replace( _
                            CONST_HEAD, HeadMain(True)).Replace( _
                            CONST_TITLE, titulo))
    End Function

#End Region

#Region "Carga templates y ficheros"

    Private Function FavIconMimeType() As String
        Return XmlTemplateData.DocumentElement.SelectSingleNode("Template/FavIconMimeType").InnerText
    End Function
    Private Function FavIconBase64() As String
        Return XmlTemplateData.DocumentElement.SelectSingleNode("Template/FavIcon").InnerText
    End Function

    Private Function CSS() As String
        Return XmlTemplateData.DocumentElement.SelectSingleNode("Content/CSS").InnerText
    End Function

    Private Function Template() As String
        Return XmlTemplateData.DocumentElement.SelectSingleNode("Template/HtmlTemplate").InnerText
    End Function


    Private Function HeadMain(ByVal Logueado As Boolean) As String
        Dim str As String = ""
        If Logueado Then
            str &= "<link rel=""shortcut icon"" href=""/favicon.ico"" type=""" & FavIconMimeType() & """ />" & vbNewLine
        End If
        str &= XmlTemplateData.DocumentElement.SelectSingleNode("Content/HeadMain").InnerText
        Return str
    End Function
    Private Function BodyJavaScript() As String
        Return XmlTemplateData.DocumentElement.SelectSingleNode("Content/BodyJavaScript").InnerText
    End Function
    Private Function BodyMain() As String
        Return XmlTemplateData.DocumentElement.SelectSingleNode("Content/BodyMain").InnerText
    End Function

    Private Function BodyLogin() As String
        Return XmlTemplateData.DocumentElement.SelectSingleNode("Content/BodyLogin").InnerText
    End Function




    Private Function CargarAjax() As String
        Return If(_RespuestaAjaxLocal.Value, "")   ' the old field defaulted to "", keep that
    End Function


    Private Sub SetError(ByVal msj As String)
        _ErrorLocal.Value = "<br/><div class='error'>" & System.Web.HttpUtility.HtmlEncode(If(msj, "")) & "</div><br/>"
    End Sub

    Private Function ErrorAjax(msj As String) As String
        Return "<span class='error'>" & System.Web.HttpUtility.HtmlEncode(If(msj, "")) & "</span>"
    End Function
#End Region




End Class
