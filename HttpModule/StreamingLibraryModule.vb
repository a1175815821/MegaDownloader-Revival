Imports System
Imports HttpServer
Imports System.IO
Imports HttpServer.Sessions
Imports HttpServer.HttpModules
Imports System.IO.Compression


Public Class StreamingLibraryModule
    Inherits HttpModule


    ' P0-3：与 WebInterfaceModule 保持一致，不再引用 Main 类型。
    ' 当前本模块未调用 ControlRemoto* 成员，仅保留引用以备后用。
    Public Downloader As IDownloaderService
    Public Config As Configuracion


    Public Const PaginaMain As String = "/library"
    Public Const PaginaManagement As String = "/manage"
    Public Const PaginaAjax As String = "/ajax"
    Public Const PaginaLogin As String = "/login"
    Public Const PaginaVendorJQuery As String = "/vendor/jquery-1.8.2.min.js"
    Public Const PaginaVendorDataTablesJs As String = "/vendor/jquery.dataTables.min.js"
    Public Const PaginaVendorDataTablesCss As String = "/vendor/jquery.dataTables.css"
    Public Const PaginaVendorCookie As String = "/vendor/jquery.cookie.js"


    Public TemplateManagerData As String
    Public TemplateData As String
    Public TemplateLogin As String
    Private _VendorJQuery As String
    Private _VendorDataTablesJs As String
    Private _VendorDataTablesCss As String
    Private _VendorCookie As String
    ' AsyncLocal isolates the value per async/await execution context. The HttpServer
    ' framework dispatches each request on a thread-pool thread inside an isolated
    ' ExecutionContext, so concurrent requests no longer overwrite each other's
    ' AJAX response (previously a shared instance field caused cross-request pollution).
    Private Shared _RespuestaAjax As System.Threading.AsyncLocal(Of String) = New System.Threading.AsyncLocal(Of String)()
    Private _TimeoutSesion As Integer
    ' 自管会话 cookie(带 HttpOnly + SameSite=Lax),取代 HttpServer 自带的无属性会话 cookie。
    Private Const AuthCookieName As String = "Sd_stream_auth"
    Private ReadOnly _Sessions As WebAuthSessionStore

    Public Sub New(ByVal Downloader As IDownloaderService, ByRef Config As Configuracion)

        For Each resname As String In Reflection.Assembly.GetExecutingAssembly.GetManifestResourceNames
            If resname.EndsWith("StreamingLibraryManagerTemplateData.htm") Then
                Dim stream As Stream = Reflection.Assembly.GetExecutingAssembly.GetManifestResourceStream(resname)
                Dim reader As New StreamReader(stream)
                TemplateManagerData = reader.ReadToEnd
            ElseIf resname.EndsWith("StreamingLibraryTemplateData.htm") Then
                Dim stream As Stream = Reflection.Assembly.GetExecutingAssembly.GetManifestResourceStream(resname)
                Dim reader As New StreamReader(stream)
                TemplateData = reader.ReadToEnd
            ElseIf resname.EndsWith("StreamingLibraryTemplateLogin.htm") Then
                Dim stream As Stream = Reflection.Assembly.GetExecutingAssembly.GetManifestResourceStream(resname)
                Dim reader As New StreamReader(stream)
                TemplateLogin = reader.ReadToEnd
            ElseIf resname.EndsWith("jquery-1.8.2.min.js") Then
                Dim stream As Stream = Reflection.Assembly.GetExecutingAssembly.GetManifestResourceStream(resname)
                Dim reader As New StreamReader(stream)
                _VendorJQuery = reader.ReadToEnd
            ElseIf resname.EndsWith("jquery.dataTables.min.js") Then
                Dim stream As Stream = Reflection.Assembly.GetExecutingAssembly.GetManifestResourceStream(resname)
                Dim reader As New StreamReader(stream)
                _VendorDataTablesJs = reader.ReadToEnd
            ElseIf resname.EndsWith("jquery.dataTables.css") Then
                Dim stream As Stream = Reflection.Assembly.GetExecutingAssembly.GetManifestResourceStream(resname)
                Dim reader As New StreamReader(stream)
                _VendorDataTablesCss = reader.ReadToEnd
            ElseIf resname.EndsWith("jquery.cookie.js") Then
                Dim stream As Stream = Reflection.Assembly.GetExecutingAssembly.GetManifestResourceStream(resname)
                Dim reader As New StreamReader(stream)
                _VendorCookie = reader.ReadToEnd
            End If
        Next


        Me._TimeoutSesion = StreamingTimeoutSeconds(Config)
        Me._Sessions = New WebAuthSessionStore(AuthCookieName, Me._TimeoutSesion)
        Me.Downloader = Downloader
        Me.Config = Config
    End Sub

    ''' <summary>流媒体库会话超时(秒)。配置项 ServidorStreamingTimeout 以分钟计,默认 7 天。</summary>
    Private Shared Function StreamingTimeoutSeconds(ByVal config As Configuracion) As Integer
        Dim minutes As Integer = 7 * 24 * 60
        If config IsNot Nothing AndAlso config.ServidorStreamingTimeout > 0 Then minutes = config.ServidorStreamingTimeout
        Dim seconds As Long = CLng(minutes) * 60L
        If seconds > Integer.MaxValue Then seconds = Integer.MaxValue
        Return CInt(seconds)
    End Function

   

    Public Overrides Function Process(request As HttpServer.IHttpRequest, response As HttpServer.IHttpResponse, session As HttpServer.Sessions.IHttpSession) As Boolean

        Try
            SetHeaders(request, response)

            ResetRequestVar(request)

            ' 静态 vendor 资源不建会话,避免每个脚本/CSS 请求都生成会话记录与多余 cookie。
            Dim ruta As String = request.Uri.LocalPath
            Dim authSession As HttpServer.Sessions.IHttpSession = Nothing
            If Not EsRecursoVendor(ruta) Then
                authSession = _Sessions.Resolve(request, response)
            End If

            If Not ComprobarAcceso(request, response, authSession) Then Return False
            If Not ProcesarPagina(request, response, authSession) Then Return True
            PintarPagina(request, response, authSession)

            Return True
        Catch ex As StreamingLibrarySaveException
            _RespuestaAjax.Value = "{""error"":" & LibraryElement.JsonString(ex.Message) & ",""pendingSave"":true}"
            PintarPagina(request, response, session)
            Return True
        Catch ex As Exception
            Log.WriteError("Error in StreamingLibraryModule: " & ex.ToString)
            ' 同 StreamingModule:抛回 HttpServer 等于不发送任何响应(它未订阅 ExceptionThrown
            ' 时只写日志就 return),页面与 AJAX 会一直转圈。这里兜底写回 5xx。
            Try
                If Not response.HeadersSent Then
                    response.Status = System.Net.HttpStatusCode.InternalServerError
                    response.Body.SetLength(0)
                    StreamingModule.WriteTextResponse(request, response, "Internal server error")
                End If
            Catch sendEx As Exception
                Log.WriteError("StreamingLibraryModule: could not send the error response: " & sendEx.ToString)
            End Try
            Return True
        End Try
    End Function

#Region "Funciones varias privadas"
    Private Shared _ErrorLocal As New System.Threading.AsyncLocal(Of String)
    Private Function IsPostBack(ByRef request As HttpServer.IHttpRequest) As Boolean
        Return request.Method = "POST"
    End Function

    ''' <summary>获取(必要时生成)当前会话的 CSRF token</summary>
    Private Function EnsureCsrf(ByRef session As HttpServer.Sessions.IHttpSession) As String
        If session("csrf") Is Nothing OrElse String.IsNullOrEmpty(CStr(session("csrf"))) Then
            session("csrf") = Guid.NewGuid().ToString("N")
        End If
        Return CStr(session("csrf"))
    End Function

    Private Function ValidateCsrf(ByRef request As HttpServer.IHttpRequest, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        Dim expected As String = EnsureCsrf(session)
        If request.Param Is Nothing OrElse request.Param.Item("csrf") Is Nothing Then Return False
        Return String.Equals(request.Param.Item("csrf").Value, expected, StringComparison.Ordinal)
    End Function



    Private Sub ResetRequestVar(ByRef request As HttpServer.IHttpRequest)
        If Not IsPostBack(request) Then ' Pedimos datos; si es un POST, es que enviamos al servidor
            _ErrorLocal.Value = ""
        End If
    End Sub

    Private Shared Function EsRecursoVendor(ByVal ruta As String) As Boolean
        Return ruta = PaginaVendorJQuery OrElse ruta = PaginaVendorDataTablesJs OrElse ruta = PaginaVendorDataTablesCss OrElse ruta = PaginaVendorCookie
    End Function

    Private Sub SetHeaders(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse)
        response.AddHeader("Server", "Internal")
        ' 与 Web 远控 2.0 对齐的安全响应头:禁止 MIME 嗅探/嵌入/Referer 泄漏。
        response.AddHeader("X-Content-Type-Options", "nosniff")
        response.AddHeader("X-Frame-Options", "DENY")
        response.AddHeader("Referrer-Policy", "no-referrer")
        response.AddHeader("Content-Security-Policy",
            "default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " &
            "img-src 'self' data: http: https:; media-src 'self' http: https:; object-src 'self'; " &
            "connect-src 'self'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'")
        ' 动态页面/JSON 不允许缓存(含影片库数据);vendor 资源保留 7 天缓存。
        If Not EsRecursoVendor(request.Uri.LocalPath) Then
            response.AddHeader("Cache-Control", "no-store")
        End If
    End Sub
    Private Sub SetCSSControlCache(ByRef response As HttpServer.IHttpResponse)
        response.AddHeader("Cache-Control", "public, max-age=604800") ' Una semana, 3600*24*7
    End Sub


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

        ' Vendor 静态脚本/CSS 不建会话(见 Process),因此也不能要求 session 登录态;
        ' 与 WebInterfaceModule 对 style.css 的处理一致,直接按白名单精确放行。
        If EsRecursoVendor(request.Uri.LocalPath) Then Return True

        ' Miramos si hace falta loguearse
        If Not String.IsNullOrEmpty(Me.Config.ServidorStreamingPassword) AndAlso Not UsuarioLogueado(session) AndAlso request.Uri.LocalPath <> PaginaLogin Then
            response.Redirect(PaginaLogin)
            Return False
        End If

        Select Case request.Uri.LocalPath
            Case PaginaMain, PaginaManagement, PaginaAjax, PaginaLogin, PaginaVendorJQuery, PaginaVendorDataTablesJs, PaginaVendorDataTablesCss, PaginaVendorCookie
                Return True
            Case Else
                response.Redirect(PaginaMain)
                Return False
        End Select

    End Function

    Private Function UsuarioLogueado(ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        If session Is Nothing Then Return False
        Dim resultado As Boolean = (session("Logueado") IsNot Nothing AndAlso CStr(session("Logueado")) = "1")
        Dim timeoutSeconds As Integer = StreamingTimeoutSeconds(Me.Config)
        If resultado And timeoutSeconds > 0 Then
            ' 双时钟:LoginDate 是绝对上限,IdleSince 是最近一次已认证活动。
            ' 此前只有固定 7 天的 LoginDate、既不滑动也不受配置控制;现在改为可配置
            ' (ServidorStreamingTimeout 分钟)+ idle 滑动 + 绝对封顶。
            Dim loginDate As Date? = Nothing
            If session("LoginDate") IsNot Nothing AndAlso TypeOf (session("LoginDate")) Is Date Then
                loginDate = CDate(session("LoginDate"))
            End If
            Dim idleSince As Date = loginDate.GetValueOrDefault(Now)
            If session("IdleSince") IsNot Nothing AndAlso TypeOf (session("IdleSince")) Is Date Then
                idleSince = CDate(session("IdleSince"))
            End If
            Dim absoluteExpired As Boolean = loginDate.HasValue AndAlso loginDate.Value.AddSeconds(timeoutSeconds) <= Now
            Dim idleExpired As Boolean = idleSince.AddSeconds(timeoutSeconds) <= Now
            If absoluteExpired OrElse idleExpired Then
                session("Logueado") = Nothing
                session("LoginDate") = Nothing
                session("IdleSince") = Nothing
                resultado = False
            Else
                session("IdleSince") = Now
                If Not loginDate.HasValue Then session("LoginDate") = Now
            End If
        End If
        Return resultado
    End Function

    Private Function ProcesarPagina(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        Select Case request.Uri.LocalPath
            Case PaginaLogin
                Return ProcesoLogin(request, response, session)
            Case PaginaAjax
                Return ProcesoAjax(request, response, session)
        End Select
        Return True
    End Function

    Private Sub PintarPagina(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession)

        Dim responseBody As New System.Text.StringBuilder


        Select Case request.Uri.LocalPath
            Case PaginaManagement
                ' 渲染时注入 CSRF token,页面内所有 AJAX 请求(见模板 $.ajaxSetup)会自动携带
                responseBody.Append(TemplateManagerData.Replace("%CSRF_TOKEN%", EnsureCsrf(session)))
            Case PaginaMain
                responseBody.Append(TemplateData.Replace("%CSRF_TOKEN%", EnsureCsrf(session)))
            Case PaginaAjax
                response.ContentType = "application/json; charset=utf-8"
                responseBody.Append(CargarAjax)
            Case PaginaLogin
                responseBody.Append(TemplateLogin.Replace("%ERROR%", _ErrorLocal.Value))
            Case PaginaVendorJQuery
                SetCSSControlCache(response)
                response.ContentType = "application/javascript; charset=utf-8"
                responseBody.Append(_VendorJQuery)
            Case PaginaVendorDataTablesJs
                SetCSSControlCache(response)
                response.ContentType = "application/javascript; charset=utf-8"
                responseBody.Append(_VendorDataTablesJs)
            Case PaginaVendorDataTablesCss
                SetCSSControlCache(response)
                response.ContentType = "text/css; charset=utf-8"
                responseBody.Append(_VendorDataTablesCss)
            Case PaginaVendorCookie
                SetCSSControlCache(response)
                response.ContentType = "application/javascript; charset=utf-8"
                responseBody.Append(_VendorCookie)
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
            ' leaveOpen 保证响应流不被关闭(框架负责其生命周期),同时确定性释放 writer;
            ' UTF8Encoding(False) 明确不写 BOM
            Using writer As New StreamWriter(response.Body, New System.Text.UTF8Encoding(False), 1024, leaveOpen:=True)
                writer.Write(ResponseBody)
                writer.Flush()
            End Using
        End If
    End Sub

#Region "Proceso páginas"

    Private Function CargarAjax() As String
        Return _RespuestaAjax.Value
    End Function


    ' 登录限速:与 WebInterfaceModule 对齐。此前本页密码 POST 无任何限制,
    ' 虽然服务只监听 127.0.0.1,本机任意进程仍可无限速爆破流媒体库口令。
    ' 两道闸:并发上限(防打满线程池) + 按来源 IP 分桶的滑动窗口失败锁定。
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
            If _LoginFailuresByClient.Count >= MaxTrackedLoginClients Then
                Dim stale As New List(Of String)
                For Each pair As KeyValuePair(Of String, List(Of Date)) In _LoginFailuresByClient
                    pair.Value.RemoveAll(Function(d) d < cutoff)
                    If pair.Value.Count = 0 Then stale.Add(pair.Key)
                Next
                For Each key As String In stale
                    _LoginFailuresByClient.Remove(key)
                Next
            End If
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

    Private Function ProcesoLogin(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean
        If request.Param IsNot Nothing Then
            If request.Param.Item("Password") IsNot Nothing AndAlso IsPostBack(request) Then
                Dim clientKey As String = LoginClientKey(request)
                ' 限速:锁定期内或并发超限时直接拒绝,不执行口令比较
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
                    If Criptografia.FixedTimeEquals(Criptografia.Utf8BytesOrNull(request.Param.Item("Password").Value), _
                                                    Criptografia.Utf8BytesOrNull(Me.Config.ServidorStreamingPassword)) Then
                        session("Logueado") = "1"
                        session("LoginDate") = Now
                        session("IdleSince") = Now
                        ' 登录成功轮换 CSRF token,避免登录前拿到的旧 token 被沿用。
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


    Private Sub SetError(ByVal msj As String)
        _ErrorLocal.Value = "<br/><div class='error'>" & msj & "</div><br/>"
    End Sub


    Private Function ProcesoAjax(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByRef session As HttpServer.Sessions.IHttpSession) As Boolean

        Dim url As String = request.Uri.Authority

        If request.Param IsNot Nothing Then
            If request.Param.Item("Action") Is Nothing OrElse String.IsNullOrEmpty(request.Param.Item("Action").Value) Then
                PrepareAjaxResponse("Action not specified")
                Return True
            End If

            Dim actionName As String = request.Param.Item("Action").Value
            Dim mutating As Boolean = (actionName = "Delete" OrElse actionName = "Save" OrElse actionName = "OpenVLC" OrElse actionName = "ImportLinks" OrElse actionName = "ExportLinks")
            ' 状态变更操作除必须 POST 外,还要携带有效 CSRF token:
            ' 仅靠 IsPostBack 挡不住已登录用户被第三方页面 CSRF 删改流媒体库
            If mutating AndAlso (Not IsPostBack(request) OrElse Not ValidateCsrf(request, session)) Then
                PrepareAjaxResponse("Forbidden")
                Return True
            End If

            Select Case actionName

                Case "Load"
                    If request.Param.Item("Element") Is Nothing OrElse String.IsNullOrEmpty(request.Param.Item("Element").Value) Then
                        PrepareAjaxResponse("Element not specified")
                        Return True
                    End If

                    Dim Ele As LibraryElement = StreamingLibraryManager.GetElementByID(request.Param.Item("Element").Value)
                    If Ele Is Nothing Then
                        PrepareAjaxResponse("Element not found")
                        Return True
                    Else
                        PrepareAjaxResponse(url, Ele)
                    End If

                Case "Delete"

                    If request.Param.Item("ID") Is Nothing OrElse Not IsNumeric(request.Param.Item("ID").Value) Then
                        PrepareAjaxResponse("ID not specified")
                        Return True
                    End If

                    StreamingLibraryManager.RemoveElement(request.Param.Item("ID").Value)
                    PrepareAjaxResponse("")
                    Return True

                Case "Save"

                    If request.Param.Item("ID") Is Nothing Then
                        PrepareAjaxResponse("ID not specified") : Return True
                    ElseIf request.Param.Item("IMDB") Is Nothing Then
                        PrepareAjaxResponse("IMDB not specified") : Return True
                    ElseIf request.Param.Item("Allocine") Is Nothing Then
                        PrepareAjaxResponse("Allocine not specified") : Return True
                    ElseIf request.Param.Item("Filmaffinity") Is Nothing Then
                        PrepareAjaxResponse("Filmaffinity not specified") : Return True
                    ElseIf request.Param.Item("Name") Is Nothing Then
                        PrepareAjaxResponse("Name not specified") : Return True
                    ElseIf request.Param.Item("Desc") Is Nothing Then
                        PrepareAjaxResponse("Desc not specified") : Return True
                    ElseIf request.Param.Item("Poster") Is Nothing Then
                        PrepareAjaxResponse("Poster not specified") : Return True
                    ElseIf request.Param.Item("Comments") Is Nothing Then
                        PrepareAjaxResponse("Comments not specified") : Return True
                    ElseIf request.Param.Item("Link") Is Nothing OrElse String.IsNullOrEmpty(request.Param.Item("Link").Value) Then
                        PrepareAjaxResponse("Link not specified") : Return True
                    End If

                    If request.Param.Item("Link").Value <> LibraryElement.HIDDEN_LINK_DESC Then
                        If String.IsNullOrEmpty(Fichero.ExtraerFileID(request.Param.Item("Link").Value)) Then
                            PrepareAjaxResponse("Invalid link") : Return True
                        End If
                    End If

                    Dim LinkVisible As Boolean = True
                    Dim ID As String = request.Param.Item("ID").Value
                    Dim Name As String = request.Param.Item("Name").Value
                    Dim Desc As String = request.Param.Item("Desc").Value
                    Dim Comments As String = request.Param.Item("Comments").Value
                    Dim Poster As String = request.Param.Item("Poster").Value
                    Dim IMDB As String = request.Param.Item("IMDB").Value
                    Dim Filmaffinity As String = request.Param.Item("Filmaffinity").Value
                    Dim Allocine As String = request.Param.Item("Allocine").Value
                    Dim Link As String = request.Param.Item("Link").Value

                    ' Movie info services (IMDB/Allocine/Filmaffinity) have been removed because of API changes.
                    ' Only the ID values are stored for manual cataloging.

                    If IsNumeric(ID) Then
                        Dim Ele As LibraryElement = StreamingLibraryManager.ModifyElement( _
                                 ID, _
                                 Name, _
                                 Desc, _
                                 Comments, _
                                 Poster, _
                                 Link, _
                                 LinkVisible, _
                                 IMDB, _
                                 Allocine, _
                                 Filmaffinity)
                        If Ele Is Nothing Then
                            PrepareAjaxResponse("Element not found")
                            Return True
                        Else
                            PrepareAjaxResponse(url, Ele)
                        End If
                    Else
                        ' New element
                        Dim Ele As LibraryElement = StreamingLibraryManager.AddElement( _
                                 Name, _
                                 Desc, _
                                 Comments, _
                                 Poster, _
                                 Link, _
                                 LinkVisible, _
                                 IMDB, _
                                 Allocine, _
                                 Filmaffinity)
                        If Ele Is Nothing Then
                            PrepareAjaxResponse("Element not created")
                            Return True
                        Else
                            PrepareAjaxResponse(url, Ele)
                        End If
                    End If


                Case "LoadAll"

                    PrepareAjaxResponse(url, StreamingLibraryManager.GetElements)

                Case "OpenVLC"
                    If request.Param.Item("URL") Is Nothing OrElse String.IsNullOrEmpty(request.Param.Item("URL").Value) Then
                        PrepareAjaxResponse("URL not specified")
                        Return True
                    End If

                    If Not StreamingHelper.WatchOnline(Config.VLCPath, request.Param.Item("URL").Value) Then
                        PrepareAjaxResponse("VLC could not be loaded")
                    Else
                        ' The page script evaluates the body and reads .error off it, so an
                        ' empty success body throws a JS TypeError. Send the same success
                        ' envelope the Delete action already uses.
                        PrepareAjaxResponse("")
                    End If
                    Return True


                Case "ImportLinks"
                    If request.Param.Item("Links") Is Nothing Then
                        PrepareAjaxResponse("Links not specified")
                        Return True
                    End If

                    Dim links As String = request.Param.Item("Links").Value

                    If StreamingLibraryManager.IsImportedLibrary(links) Then
                        PrepareAjaxResponseImport(-1, StreamingLibraryManager.ImportLibrary(links))
                        Return True
                    Else
                        ' Guarded unescape (same pattern as URLExtractor.NormalizeLinkForExtraction):
                        ' a stray "%" not followed by 2 hex digits makes UnescapeDataString throw
                        ' UriFormatException, which would surface as HTTP 500 and leave the
                        ' frontend "importing" mask stuck. Fall back to the raw text on failure.
                        Dim plainLinks As String = links
                        Try
                            Dim unescaped As String = Uri.UnescapeDataString(links)
                            If Not String.IsNullOrEmpty(unescaped) Then plainLinks = unescaped
                        Catch
                        End Try
                        Dim URLs As Generic.List(Of String) = URLExtractor.ExtraerURLs(plainLinks)
                        PrepareAjaxResponseImport(URLs.Count, StreamingLibraryManager.ImportLinks(Me.Config, URLs))
                        Return True
                    End If
                 

                Case "ExportLinks"
                    If request.Param.Item("IDs") Is Nothing Then
                        PrepareAjaxResponse("IDs not specified")
                        Return True
                    End If

                    Dim HideLinks As Boolean = False
                    Dim PlainText As Boolean = False
                    If request.Param.Item("HideLinks") IsNot Nothing Then
                        Boolean.TryParse(request.Param.Item("HideLinks").Value, HideLinks)
                    End If
                    If request.Param.Item("PlainText") IsNot Nothing Then
                        Boolean.TryParse(request.Param.Item("PlainText").Value, PlainText)
                    End If

                    PrepareAjaxResponseExport(StreamingLibraryManager.ExportElements(request.Param.Item("IDs").Value.Split(";"c).ToList, HideLinks, PlainText))
                    Return True

                Case Else
                    PrepareAjaxResponse("Action " & request.Param.Item("Action").Value & " not recognized")
            End Select


        End If
        Return True
    End Function

    Private Sub PrepareAjaxResponseExport(code As String)
        _RespuestaAjax.Value = "{""error"":"""",""code"":" & LibraryElement.JsonString(code) & "}"
    End Sub

    Private Sub PrepareAjaxResponseImport(ByVal numReceived As Integer, ByVal numImported As Integer)
        _RespuestaAjax.Value = "{""error"":"""",""numR"":" & LibraryElement.JsonString(numReceived.ToString) & ",""numI"":" & LibraryElement.JsonString(numImported.ToString) & "}"
    End Sub
    Private Sub PrepareAjaxResponse(CurrentURL As String, ByVal ele As LibraryElement)
        _RespuestaAjax.Value = "{""error"":"""",""Data"":[" & ele.ToJSON(CurrentURL, Me.Config) & "]}"
    End Sub

    Private Sub PrepareAjaxResponse(CurrentURL As String, ByVal ele As IEnumerable(Of LibraryElement))
        Dim str As New System.Text.StringBuilder
        str.Append("{""error"":"""",""Data"":[")
        Dim primero As Boolean = True
        For Each e As LibraryElement In ele
            If Not primero Then str.Append(",")
            str.Append(e.ToJSON(CurrentURL, Me.Config))
            primero = False
        Next
        str.Append("]}")
        _RespuestaAjax.Value = str.ToString
    End Sub

    Private Sub PrepareAjaxResponse(ByVal ErrorMessage As String)
        _RespuestaAjax.Value = "{""error"":" & LibraryElement.JsonString(ErrorMessage) & "}"
    End Sub


#End Region




End Class
