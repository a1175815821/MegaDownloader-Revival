Imports System.Net
Imports System.IO
Imports System.Xml
Imports System.Net.Security
Imports System.ComponentModel

Public Class Conexion

    ' 是否使用 Global CDN (G 后缀的 URL) 还是 EU 区域 (E 后缀)。
    ' 保留硬编码 True 的原因:Global CDN 通常更快、对全球用户更友好;
    ' 改为可配置会让用户面对不熟悉的术语,误选 EU 反而拖慢速度。
    Private Shared useGlobalCDN As Boolean = True

    ' 进程内自增序列号,保证每次请求得到不同的 %SEQ% / %ID%
    ' (原实现用 DateTime.Now.Millisecond 的 ticks,毫秒部分只有 0-999,
    '  短时间内并发请求会得到完全相同的值,不是真正的序列号)
    Private Shared _seqCounter As Integer = 0

    Private Shared Function GetSequenceId() As String
        Dim seq As Integer = System.Threading.Interlocked.Increment(_seqCounter)
        Return (seq And Integer.MaxValue).ToString
    End Function

    ''' <summary>
    ''' 防御性 JSON 字符串转义:FileID 来自链接解析,正常应为 base64url 字符集,
    ''' 但畸形输入直接拼进 JSON 会产生非法请求,这里转义引号与反斜杠。
    ''' </summary>
    Private Shared Function JsonEscapeString(s As String) As String
        If String.IsNullOrEmpty(s) Then Return ""
        Return s.Replace("\", "\\").Replace("""", "\""")
    End Function


    Public Enum TipoError
        SinErrores
        UsuarioInvalido
        ErrorConexion
        Otros
        ''' <summary>v2.5 beta: MEGA 配额耗尽(HTTP 509 / API -17)。调度器据此熔断而非普通重试。</summary>
        QuotaExceeded
    End Enum

    Public Class InformacionFichero
        Public URL As String
        Public FileID As String
        Public FileKey As String
        Public Nombre As String
        Public MD5 As String
        Public Tamano As Long
        Public Err As TipoError = TipoError.SinErrores
        Public Errtxt As String
    End Class

    Friend Class Respuesta
        Public Status As HttpStatusCode
        Public Mensaje As String
        Public Excepcion As Exception
        Public Cookies As String
    End Class

    Friend Class ProxySettings
        Public ReadOnly Address As Uri
        Public ReadOnly Username As String
        Public ReadOnly Password As String

        Public Sub New(address As Uri, username As String, password As String)
            Me.Address = address
            Me.Username = username
            Me.Password = password
        End Sub
    End Class

    Private Shared _proxy As ProxySettings

    Public Shared Sub SetProxy(Config As Configuracion)
        Dim settings As ProxySettings = Nothing
        If Config.UsarProxy Then
            Dim address As Uri = Nothing
            Dim host As String = NormalizeProxyHost(Config.ProxyIP)
            Dim port As Integer = If(Config.ProxyPort > 65535, 65535, If(Config.ProxyPort < 1, 8080, Config.ProxyPort))
            If host IsNot Nothing Then TryCreateProxyAddress(host, port, address)
            settings = New ProxySettings(address, Config.ProxyUser, Config.ProxyPassword)
        End If
        Dim previous = GetMegaAccountProxy()
        If previous Is Nothing AndAlso settings Is Nothing Then Return
        If previous IsNot Nothing AndAlso settings IsNot Nothing AndAlso
           Object.Equals(previous.Address, settings.Address) AndAlso previous.Username = settings.Username AndAlso previous.Password = settings.Password Then Return
        System.Threading.Volatile.Write(_proxy, settings)
        MegaAccountService.Current.UpdateProxies()
    End Sub

    Friend Shared Function GetMegaAccountProxy() As ProxySettings
        Return System.Threading.Volatile.Read(_proxy)
    End Function

    ''' <summary>Accepts a host, IP, or HTTP proxy address. The separate port field takes precedence.
    ''' An inline port ("127.0.0.1:8000", "[::1]:8000") is stripped; the configured port wins.</summary>
    Friend Shared Function NormalizeProxyHost(value As String) As String
        If String.IsNullOrWhiteSpace(value) Then Return Nothing
        Dim host As String = value.Trim()
        If host.StartsWith("http://", StringComparison.OrdinalIgnoreCase) Then host = host.Substring(7)
        If host.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then host = host.Substring(8)
        host = host.TrimEnd("/"c, "\"c)
        If host.IndexOfAny(New Char() {"/"c, "\"c, "?"c, "#"c, "@"c}) >= 0 OrElse host.Any(AddressOf Char.IsWhiteSpace) Then Return Nothing

        ' [IPv6]:port → [IPv6]
        If host.StartsWith("[", StringComparison.Ordinal) Then
            Dim close As Integer = host.IndexOf("]"c)
            If close < 0 Then Return Nothing
            host = host.Substring(0, close + 1)
        Else
            Dim firstColon As Integer = host.IndexOf(":"c)
            If firstColon >= 0 Then
                Dim secondColon As Integer = host.IndexOf(":"c, firstColon + 1)
                If secondColon < 0 Then
                    If firstColon = 0 Then Return Nothing ' ":8000" is not a host
                    host = host.Substring(0, firstColon)
                End If
            End If
        End If
        If String.IsNullOrEmpty(host) Then Return Nothing

        Dim ip As IPAddress = Nothing
        If Not host.StartsWith("[", StringComparison.Ordinal) AndAlso IPAddress.TryParse(host, ip) AndAlso
           ip.AddressFamily = System.Net.Sockets.AddressFamily.InterNetworkV6 Then host = "[" & host & "]"

        Dim address As Uri = Nothing
        If Not Uri.TryCreate("http://" & host, UriKind.Absolute, address) OrElse address.HostNameType = UriHostNameType.Unknown OrElse
           address.UserInfo.Length <> 0 OrElse address.AbsolutePath <> "/" Then Return Nothing
        Dim bare As String = address.Host
        Dim bracket As Integer = bare.IndexOf("["c)
        If bracket >= 0 AndAlso bare.EndsWith("]") Then bare = bare.Substring(bracket + 1, bare.Length - bracket - 2)
        Return bare
    End Function

    Private Shared Function TryCreateProxyAddress(host As String, port As Integer, ByRef address As Uri) As Boolean
        Dim authority As String = If(host.StartsWith("[", StringComparison.Ordinal), host,
                                     If(host.IndexOf(":"c) >= 0, "[" & host & "]", host))
        Return Uri.TryCreate("http://" & authority & ":" & port.ToString(Globalization.CultureInfo.InvariantCulture), UriKind.Absolute, address)
    End Function

    ' P1-6: SecurityProtocol and DefaultConnectionLimit are process-wide switches, not
    ' per-request settings. Setting them on every request writes shared state again and
    ' again for no benefit. Applied once at startup (and lazily for tests/tools that
    ' call CreateHttpWebRequest without the app entry point).
    Private Shared ReadOnly _networkSettingsSync As New Object()
    Private Shared _globalNetworkSettingsApplied As Integer

    Friend Shared Sub EnsureGlobalNetworkSettings()
        If System.Threading.Volatile.Read(_globalNetworkSettingsApplied) <> 0 Then Exit Sub
        SyncLock _networkSettingsSync
            If _globalNetworkSettingsApplied <> 0 Then Exit Sub
            Try
                System.Net.ServicePointManager.SecurityProtocol = Net.SecurityProtocolType.Tls12
                System.Net.ServicePointManager.DefaultConnectionLimit = 10000
                System.Threading.Volatile.Write(_globalNetworkSettingsApplied, 1)
            Catch ex As Exception
                ' Never let a global network tweak abort request creation; retry next time.
                Log.WriteWarning("EnsureGlobalNetworkSettings failed: " & Log.SafeException(ex))
            End Try
        End SyncLock
    End Sub

    Public Shared Function CreateHttpWebRequest(ByVal Url As String) As HttpWebRequest
        EnsureGlobalNetworkSettings()

        Dim webrq As HttpWebRequest = CType(Net.WebRequest.Create(Url), HttpWebRequest)
        webrq.Timeout = 60000
        webrq.ReadWriteTimeout = 120000

        Dim settings As ProxySettings = System.Threading.Volatile.Read(_proxy)
        If settings IsNot Nothing Then
            If settings.Address Is Nothing Then Throw New UriFormatException("Invalid proxy address.")
            Dim proxy As New WebProxy(settings.Address)
            If Not String.IsNullOrEmpty(settings.Username) Then
                proxy.Credentials = New NetworkCredential(settings.Username, settings.Password)
            End If
            webrq.Proxy = proxy
        End If

        Return webrq
    End Function

    Public Shared Function Get_MEGA_API_Url(ByVal Session As String) As String

        Dim Url As String
        If String.IsNullOrEmpty(Session) Then
            Url = InternalConfiguration.ObtenerValueFromInternalConfig(If(useGlobalCDN, "URL_MEGA_API_NOSESION_G", "URL_MEGA_API_NOSESION_EU"))
            If Not Url.ToUpper.StartsWith("HTTP") Then Url = Criptografia.AES_DecryptString(Url, keyUrl)
        Else
            Url = InternalConfiguration.ObtenerValueFromInternalConfig(If(useGlobalCDN, "URL_MEGA_API_SESION_G", "URL_MEGA_API_SESION_EU"))
            If Not Url.ToUpper.StartsWith("HTTP") Then Url = Criptografia.AES_DecryptString(Url, keyUrl)
            Url = Url.Replace("%SESSION%", Session)
        End If

        Url = Url.Replace("%SEQ%", GetSequenceId())
        Return Url
    End Function

    Friend Shared Function SendJSON(ByVal URL As String, ByVal JSON As String, Optional ByVal ContentType As String = "", Optional ByVal SendAppId As Boolean = True, Optional ByVal ct As System.Threading.CancellationToken = Nothing) As Respuesta


        Dim webRQ As HttpWebRequest = Nothing
        Dim webRS As HttpWebResponse = Nothing
        Dim inStream As StreamReader = Nothing

        Dim Resultado As New Respuesta
        Resultado.Status = HttpStatusCode.Unused
        Resultado.Excepcion = Nothing
        Resultado.Mensaje = ""

        ' 真取消：net48 的 HttpWebRequest 不认 CancellationToken，阻塞在 GetResponse /
        ' ReadToEnd 里的几十秒（超时 60s + 读写 120s，黑洞代理下打满）协作式取消根本进不来，
        ' 文件夹解析窗表现为"一直在转且取消键无效"。此处用 ct.Register 调 Abort()
        ' 把阻塞调用炸出来，转为 OperationCanceledException 走正常取消路径。
        ' 不传 ct 的调用方（下载/更新等）行为与原来完全一致。
        Dim abortReg As System.Threading.CancellationTokenRegistration = Nothing
        Dim hasAbortReg As Boolean = False
        Try
            ' 请求构造必须在 Try 内：非法代理串会让 New WebProxy 抛 UriFormatException，
            ' 逸出后验证流程既不置错误态也不停止重选，整个队列会永久卡在"验证中"。
            webRQ = CreateHttpWebRequest(URL)
            webRQ.Method = "POST"

            Dim data As Byte() = System.Text.Encoding.UTF8.GetBytes(JSON)

            webRQ.ContentLength = data.Length
            If Not String.IsNullOrEmpty(ContentType) Then
                webRQ.ContentType = ContentType
            End If

            If ct.CanBeCanceled Then
                Dim reqToAbort As HttpWebRequest = webRQ
                abortReg = ct.Register(Sub()
                                           Try
                                               reqToAbort.Abort()
                                           Catch
                                           End Try
                                       End Sub)
                hasAbortReg = True
            End If
            Using newStream = webRQ.GetRequestStream()
                newStream.Write(data, 0, data.Length)
            End Using

            webRS = CType(webRQ.GetResponse, HttpWebResponse)

            inStream = New StreamReader(webRS.GetResponseStream())
            Resultado.Mensaje = inStream.ReadToEnd()
            Resultado.Status = webRS.StatusCode

            Resultado.Cookies = webRS.Headers("Set-Cookie")

        Catch ex As WebException
            If ct.IsCancellationRequested Then
                Throw New OperationCanceledException("Request aborted by user.", ex)
            End If
            Dim errorResponse As HttpWebResponse = TryCast(ex.Response, HttpWebResponse)
            If errorResponse IsNot Nothing Then
                Try
                    Resultado.Status = errorResponse.StatusCode
                    Using Stream = errorResponse.GetResponseStream()
                        Using reader = New StreamReader(Stream)
                            Resultado.Mensaje = reader.ReadToEnd()
                        End Using
                    End Using
                Catch exc As Exception
                    ' 读取错误响应体失败（连接重置/截断）不得逸出 SendJSON：调用方按 Respuesta 处理错误。
                    Log.WriteDebug("SendJSON: could not read the HTTP error response: " & Log.SafeException(exc))
                Finally
                    Try
                        errorResponse.Close()
                    Catch
                    End Try
                End Try
            End If
            Log.WriteError("Error accessing the URL: " & Log.SafeException(ex) & " - Message received: " & Log.Redact(Resultado.Mensaje))
            Resultado.Excepcion = ex
        Catch ex As Exception
            Log.WriteError("Error accessing the URL: " & Log.SafeException(ex))
            Resultado.Excepcion = ex
        Finally
            If hasAbortReg Then
                Try
                    abortReg.Dispose()
                Catch
                End Try
            End If
            If webRS IsNot Nothing Then webRS.Close()
            If inStream IsNot Nothing Then inStream.Close()
        End Try

        Return Resultado
    End Function


    Friend Shared Function SendPOST(ByVal URL As String, ByVal PostParameters As Specialized.NameValueCollection, _
                                            Optional ByVal ContentType As String = "application/x-www-form-urlencoded", _
                                            Optional ByVal SendAppId As Boolean = True, _
                                            Optional ByVal ct As System.Threading.CancellationToken = Nothing) As Respuesta
        Dim str As New System.Text.StringBuilder
        For Each param As String In PostParameters.Keys
            Dim value As String = PostParameters.Item(param)
            If str.Length > 0 Then str.Append("&")
            str.Append(Web.HttpUtility.UrlEncode(param))
            str.Append("=")
            str.Append(Web.HttpUtility.UrlEncode(value))
        Next
        If str.Length = 0 Then
            Throw New ArgumentException("No POST parameters found")
        End If
        Return SendJSON(URL, str.ToString, ContentType, SendAppId, ct)
    End Function

    Friend Shared Function ObtenerUrlDesdeAcortador(ByVal URL As String) As String
        Dim webReq As HttpWebRequest = Nothing
        Dim webResp As HttpWebResponse = Nothing

        Try
            webReq = CreateHttpWebRequest(URL)
            webResp = CType(webReq.GetResponse, HttpWebResponse)

            Return webResp.ResponseUri.ToString
        Catch ex As Exception
            Return String.Empty
        Finally
            If webResp IsNot Nothing Then webResp.Close()
        End Try
    End Function


    Friend Shared Function LeerURL(ByVal URL As String, _
                                   Optional encoding As System.Text.Encoding = Nothing, _
                                   Optional userAgent As String = Nothing, _
                                   Optional referer As String = Nothing, _
                                   Optional Headers As Specialized.NameValueCollection = Nothing) As Respuesta
        Dim webReq As HttpWebRequest = Nothing
        Dim webResp As HttpWebResponse = Nothing
        Dim inStream As StreamReader = Nothing

        Dim Res As New Respuesta
        Res.Status = HttpStatusCode.Unused
        Res.Excepcion = Nothing
        Res.Mensaje = ""


        Try
            webReq = CreateHttpWebRequest(URL)

            If Headers IsNot Nothing Then
                For Each header In Headers.AllKeys
                    webReq.Headers.Add(header, Headers(header))
                Next

            End If


            If Not String.IsNullOrEmpty(referer) Then
                webReq.Referer = referer
            End If
            If Not String.IsNullOrEmpty(userAgent) Then
                webReq.UserAgent = userAgent
            End If
            webResp = CType(webReq.GetResponse, HttpWebResponse)

            Dim encode As System.Text.Encoding = encoding
            If encode Is Nothing Then encode = System.Text.Encoding.GetEncoding("utf-8")

            inStream = New StreamReader(webResp.GetResponseStream(), encode)
            Res.Mensaje = inStream.ReadToEnd()
            Res.Status = webResp.StatusCode
        Catch ex As WebException
            Dim errorResponse As HttpWebResponse = TryCast(ex.Response, HttpWebResponse)
            If errorResponse IsNot Nothing Then
                Try
                    Res.Status = errorResponse.StatusCode
                    Using Stream = errorResponse.GetResponseStream()
                        Dim encode As System.Text.Encoding = encoding
                        If encode Is Nothing Then encode = System.Text.Encoding.GetEncoding("utf-8")
                        Using reader = New StreamReader(Stream, encode)
                            Res.Mensaje = reader.ReadToEnd()
                        End Using
                    End Using
                Catch exc As Exception
                    Log.WriteDebug("LeerURL: could not read the HTTP error response: " & Log.SafeException(exc))
                Finally
                    Try
                        errorResponse.Close()
                    Catch
                    End Try
                End Try
            End If
            Log.WriteError("Error accessing the URL: " & Log.SafeException(ex) & " - Message received: " & Log.Redact(Res.Mensaje))
            Res.Excepcion = ex
        Catch ex As Exception
            Log.WriteError("Error accessing the URL: " & Log.SafeException(ex))
            Res.Excepcion = ex
        Finally
            If webResp IsNot Nothing Then webResp.Close()
            If inStream IsNot Nothing Then inStream.Close()
        End Try
        Return Res
    End Function



    Private Const keyUrl As String = "81379874BC2815E6825E98F986F98410EFC68D6DABC6EF8B54968C75387551F2"

    Public Shared Function GetUpdateCheckURL() As String
        ' Update check has been redirected to the GitHub repository.
        ' The version metadata XML file is hosted in docs/version.xml and points to the latest release.
        Const RepoRawUrl As String = "https://raw.githubusercontent.com/a1175815821/MegaDownloader-Revival/main/docs/version.xml"
        Return RepoRawUrl
    End Function


    Friend Const patternGetFileName As String = "MEGA.*?""n""\s*:\s*""(?<FileName>.*?)"""

    ''' <summary>
    ''' 从解密后的节点 attribute(形如 MEGA{"n":"文件名",...})中提取文件名。
    ''' 旧正则遇到文件名含转义引号(\" )会提前截断,\uXXXX 也原样透出;
    ''' 这里先走 JSON 解析(Newtonsoft 已引用),失败再回退历史正则,行为只增不减。
    ''' 空/解析不出返回 Nothing,由调用方按原逻辑跳过或报错。
    ''' </summary>
    Friend Shared Function ExtractNameFromFileInfo(ByVal fileInfoDec As String) As String
        If String.IsNullOrEmpty(fileInfoDec) Then Return Nothing
        Try
            Dim jsonStart As Integer = fileInfoDec.IndexOf("{"c)
            If jsonStart >= 0 Then
                Dim obj As Newtonsoft.Json.Linq.JObject = Newtonsoft.Json.Linq.JObject.Parse(fileInfoDec.Substring(jsonStart))
                Dim n As Newtonsoft.Json.Linq.JToken = obj("n")
                If n IsNot Nothing Then
                    Dim name As String = CStr(n)
                    If Not String.IsNullOrEmpty(name) Then Return name
                End If
            End If
        Catch
            ' 解析失败走下面的正则回退
        End Try
        Try
            Dim ex As New System.Text.RegularExpressions.Regex(patternGetFileName)
            If ex.IsMatch(fileInfoDec) Then Return ex.Match(fileInfoDec).Groups("FileName").Value
        Catch
        End Try
        Return Nothing
    End Function

    ''' <summary>v2.5 beta: 仅识别 API 配额语义(-17 / EOVERQUOTA),不做 "509" 文本匹配。</summary>
    Friend Shared Function IsQuotaErrorText(s As String) As Boolean
        If String.IsNullOrEmpty(s) Then Return False
        Dim t As String = s.Trim()
        If t = "-17" OrElse t = "[-17]" Then Return True
        Return t.IndexOf("EOVERQUOTA", StringComparison.OrdinalIgnoreCase) >= 0
    End Function


    Public Shared Function ObtenerInformacionFichero(ByVal Config As Configuracion, ByVal FileID As String, ByVal FileKey As String, ByVal ComprobacionAntesDescarga As Boolean, Optional ByVal ct As System.Threading.CancellationToken = Nothing) As InformacionFichero

        Dim Info As New InformacionFichero
        Try
            URLExtractor.CheckFileIDAndFileKey(FileID, FileKey)
        Catch ex As Exception
            Info.Err = TipoError.Otros
            If TypeOf (ex) Is System.ArgumentOutOfRangeException Then
                Info.Errtxt = "Error getting ID and File Key: the provided link seems to be incomplete"
            Else
                Info.Errtxt = "Error getting ID and File Key: " & ex.Message
            End If

            Log.WriteError("Error getting ID and File Key: " & ex.ToString)
            Return Info
        End Try


        Info.FileID = FileID
        Info.FileKey = FileKey

        Dim URL As String = InternalConfiguration.ObtenerValueFromInternalConfig(If(useGlobalCDN, "URL_MEGA_API_DOWN_GET_G", "URL_MEGA_API_DOWN_GET_EU"))
        If Not URL.ToUpper.StartsWith("HTTP") Then URL = Criptografia.AES_DecryptString(URL, keyUrl)


        URL = URL.Replace("%ID%", GetSequenceId())

        Dim useSSL As String = "0"

        Dim json As String
        If FileID.StartsWith("megafolder?") AndAlso FileID.Split("?"c).Length = 3 Then ' Private file from folder: old system (just for compatibility)
            json = String.Format("[{{""a"":""g"",""g"":""1"",""ssl"":{0},""n"":""{1}""}}]", useSSL, JsonEscapeString(FileID.Split("?"c)(2)))
            URL &= "&n=" & Uri.EscapeDataString(FileID.Split("?"c)(1))
        ElseIf FileID.StartsWith("N?") AndAlso FileID.Split("?"c).Length = 2 Then ' Private file from folder: new system
            If Info.FileKey.Contains("=###n=") Then
                URL &= "&n=" & Uri.EscapeDataString(Info.FileKey.Substring(Info.FileKey.IndexOf("=###n=") + 6))
            End If
            json = String.Format("[{{""a"":""g"",""g"":""1"",""ssl"":{0},""n"":""{1}""}}]", useSSL, JsonEscapeString(FileID.Split("?"c)(1)))
        Else
            If Info.FileKey.Contains("=###n=") Then
                URL &= "&n=" & Uri.EscapeDataString(Info.FileKey.Substring(Info.FileKey.IndexOf("=###n=") + 6))
            End If
            json = String.Format("[{{""a"":""g"",""g"":""1"",""ssl"":{0},""p"":""{1}""}}]", useSSL, JsonEscapeString(FileID))
        End If

        Dim data As Byte() = System.Text.Encoding.UTF8.GetBytes(json)

        Dim Resultado As Respuesta = SendJSON(URL, json, ct:=ct)


        If Resultado.Excepcion Is Nothing Then

            Dim FileInfoRS As Generic.Dictionary(Of String, Object)
            Try
                Dim str As String = Resultado.Mensaje
                If str.StartsWith("[") Then
                    str = str.Substring(1)
                End If
                If str.EndsWith("]") Then
                    str = str.Trim("]"c)
                End If

                If IsNumeric(str) Then
                    Throw MEGA_ErrorHandler.GetErrorFromMegaResponse(str, "when retrieving file information")
                End If

                FileInfoRS = CType(Newtonsoft.Json.JsonConvert.DeserializeObject(str, _
                                                                                 GetType(Generic.Dictionary(Of String, Object))),  _
                                                                                 Generic.Dictionary(Of String, Object))

                If FileInfoRS.ContainsKey("e") AndAlso FileInfoRS.Item("e") IsNot Nothing Then
                    Throw MEGA_ErrorHandler.GetErrorFromMegaResponse(FileInfoRS.Item("e").ToString, "when retrieving file information")
                End If

                If Not FileInfoRS.ContainsKey("s") Then Throw New Exception
                If Not FileInfoRS.ContainsKey("at") Then Throw New Exception
                If Not FileInfoRS.ContainsKey("g") Then Throw New Exception
            Catch excFileInfo As Exception
                If IsQuotaErrorText(excFileInfo.Message) OrElse IsQuotaErrorText(Resultado.Mensaje) Then
                    Info.Err = TipoError.QuotaExceeded
                    Info.Errtxt = "MEGA transfer quota exceeded (EOVERQUOTA). Queue will pause and retry automatically."
                    MegaQuotaManager.ReportQuota()
                    Log.WriteWarning("MEGA quota (EOVERQUOTA -17) while retrieving file info for " & FileID)
                    Return Info
                End If
                Info.Err = TipoError.Otros
                If excFileInfo.Message.Contains("when retrieving file information") Then
                    Info.Errtxt = excFileInfo.Message
                Else
                    Info.Errtxt = "Response not expected: " & Resultado.Mensaje
                End If
                Log.WriteError("Error getting the info for file " & FileID & ": Response not expected - Message received: " & Resultado.Mensaje & " - Error: " & excFileInfo.ToString)
                Return Info
            End Try

            Dim FileInfo As String = CStr(FileInfoRS.Item("at"))
            Dim FileSize As String = CStr(FileInfoRS.Item("s"))
            Dim Download As String = CStr(FileInfoRS.Item("g"))

            Dim FileInfoDec As String = ""

            FileInfoDec = PreSharedKeyManager.DecryptFileInfo(FileInfo, Info.FileKey)
            If String.IsNullOrEmpty(FileInfoDec) Then
                For Each PreSharedKey As String In PreSharedKeyManager.GetFileKeyFromPreSharedKeys(Config)
                    FileInfoDec = PreSharedKeyManager.DecryptFileInfo(FileInfo, PreSharedKey)
                    If Not String.IsNullOrEmpty(FileInfoDec) Then
                        Info.FileKey = PreSharedKey
                        Exit For
                    End If
                Next
            End If

            If String.IsNullOrEmpty(FileInfoDec) Then
                Info.Err = TipoError.Otros
                Info.Errtxt = "File could not be decrypted. Check the file Key is present on the URL and it is correct; check that the link doesn't have spaces in the middle (some forums/webpages add spaces in the middle of long words). In case of using a pre-shared key, make sure you have configured it."
                Log.WriteError("Error getting the info for file " & FileID & ": Error decrypting fileinfo - Message received: " & Resultado.Mensaje)
                Return Info
            End If

            Dim nodeName As String = ExtractNameFromFileInfo(FileInfoDec)
            If Not String.IsNullOrEmpty(nodeName) Then
                Info.Nombre = nodeName
                Info.URL = Download
                Info.Tamano = 0
                Long.TryParse(FileSize, Info.Tamano)
            Else
                Info.Err = TipoError.Otros
                Info.Errtxt = "File name could not be retrieved"
                Log.WriteError("Error getting the info for file " & FileID & ": File name could not be retrieved - Message received: " & Resultado.Mensaje & " - Fileinfo: " & FileInfoDec)
            End If



        ElseIf TypeOf (Resultado.Excepcion) Is WebException Then
            Dim wex As WebException = DirectCast(Resultado.Excepcion, WebException)
            If MegaQuotaManager.IsQuotaWebException(wex) Then
                Dim hint As Long? = MegaQuotaManager.TryGetRetryAfterSeconds(wex)
                MegaQuotaManager.ReportQuota(If(hint.HasValue, hint.Value, 0))
                Info.Err = TipoError.QuotaExceeded
                Info.Errtxt = "MEGA transfer quota exceeded (HTTP 509). Queue will pause and retry automatically."
                Log.WriteWarning("MEGA quota (HTTP 509) while retrieving file info for " & FileID)
                Return Info
            End If
            Info.Err = TipoError.ErrorConexion
            Info.Errtxt = "Connection error: " & Resultado.Excepcion.Message & " - Message received: " & Resultado.Mensaje
            Log.WriteError("Error getting the info for file " & FileID & ": " & Resultado.Excepcion.Message & " - Message received: " & Resultado.Mensaje)
        Else
            Info.Err = TipoError.Otros
            Info.Errtxt = "Description: " & Resultado.Excepcion.ToString & " - Message received: " & Resultado.Mensaje
            Log.WriteError("Error getting the info for file " & FileID & ": " & Resultado.Excepcion.Message & " - Message received: " & Resultado.Mensaje)
        End If
        Return Info
    End Function


#Region "Ping"
    ''' <summary>
    ''' Analytics pings (PingMega / PingNewUser / PingNewVersion) have been removed
    ''' because they used the discontinued goo.gl short links. No replacement
    ''' analytics are sent. Methods kept as no-ops for caller compatibility.
    ''' </summary>
    Public Shared Sub PingMega()
        ' No-op: analytics discontinued (goo.gl links dead)
    End Sub

    Public Shared Sub PingNewUser()
        ' No-op: analytics discontinued (goo.gl links dead)
    End Sub

    Public Shared Sub PingNewVersion()
        ' No-op: analytics discontinued (goo.gl links dead)
    End Sub
#End Region



End Class
