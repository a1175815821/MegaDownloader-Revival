Imports System
Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.Security.Cryptography
Imports HttpServer
Imports HttpServer.Sessions

''' <summary>
''' 自管会话存储。HttpServer 自带的会话 cookie 由 ResponseCookie 输出,只有 Expires/Path,
''' 无法附加 HttpOnly/SameSite。这里改用模块自己下发的会话 cookie(带 HttpOnly + SameSite=Lax,
''' HTTPS 时再加 Secure),会话数据保存在进程内存字典里;会话对象仍实现 IHttpSession,
''' 调用方沿用 session("Logueado") / session("csrf") 等原有读写方式。
''' 模块只要不再触碰框架传入的 session 参数,框架就不会下发自己的 Sd_session cookie。
''' </summary>
Public Class WebAuthSessionStore

    Private NotInheritable Class Entry
        Public Token As String
        Public Bag As ConcurrentDictionary(Of String, Object)
        Public LastSeenUtc As DateTime
    End Class

    Private NotInheritable Class SessionView
        Implements IHttpSession

        Private ReadOnly _entry As Entry

        Public Sub New(ByVal entry As Entry)
            _entry = entry
        End Sub

        Public ReadOnly Property Id As String Implements IHttpSession.Id
            Get
                Return _entry.Token
            End Get
        End Property

        Public Property Item(ByVal key As String) As Object Implements IHttpSession.Item
            Get
                Dim value As Object = Nothing
                If _entry.Bag.TryGetValue(key, value) Then Return value
                Return Nothing
            End Get
            Set(ByVal value As Object)
                If value Is Nothing Then
                    Dim removed As Object = Nothing
                    _entry.Bag.TryRemove(key, removed)
                Else
                    _entry.Bag(key) = value
                End If
            End Set
        End Property

        Public Property Accessed As Date Implements IHttpSession.Accessed
            Get
                Return _entry.LastSeenUtc
            End Get
            Set(ByVal value As Date)
                _entry.LastSeenUtc = value
            End Set
        End Property

        Public ReadOnly Property Count As Integer Implements IHttpSession.Count
            Get
                Return _entry.Bag.Count
            End Get
        End Property

        Public ReadOnly Property Keys As IEnumerable(Of String) Implements IHttpSession.Keys
            Get
                Return _entry.Bag.Keys
            End Get
        End Property

        Public Event BeforeClear As HttpSessionClearedHandler Implements IHttpSession.BeforeClear

        Public Sub Clear() Implements IHttpSession.Clear
            Clear(True)
        End Sub

        Public Sub Clear(ByVal disposeValues As Boolean) Implements IHttpSession.Clear
            _entry.Bag.Clear()
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
        End Sub
    End Class

    Private ReadOnly _cookieName As String
    Private ReadOnly _idleTimeoutSeconds As Integer
    Private ReadOnly _sessions As New ConcurrentDictionary(Of String, Entry)(StringComparer.Ordinal)
    Private _lastPurgeUtc As DateTime = DateTime.UtcNow

    Public Sub New(ByVal cookieName As String, Optional ByVal idleTimeoutSeconds As Integer = 0)
        If String.IsNullOrEmpty(cookieName) Then Throw New ArgumentNullException(NameOf(cookieName))
        _cookieName = cookieName
        _idleTimeoutSeconds = If(idleTimeoutSeconds > 0, idleTimeoutSeconds, 7 * 24 * 3600)
    End Sub

    ''' <summary>按请求 cookie 取回会话;缺失/过期则新建并下发带 HttpOnly/SameSite 的 cookie。</summary>
    Public Function Resolve(ByRef request As IHttpRequest, ByRef response As IHttpResponse) As IHttpSession
        Dim token As String = ReadCookie(request)
        Dim entry As Entry = Nothing
        If Not String.IsNullOrEmpty(token) Then _sessions.TryGetValue(token, entry)
        If entry Is Nothing OrElse IsStale(entry) Then
            If entry IsNot Nothing Then
                Dim removed As Entry = Nothing
                _sessions.TryRemove(entry.Token, removed)
            End If
            entry = New Entry With {
                .Token = NewToken(),
                .Bag = New ConcurrentDictionary(Of String, Object)(StringComparer.Ordinal),
                .LastSeenUtc = DateTime.UtcNow
            }
            _sessions(entry.Token) = entry
            WriteCookie(request, response, entry.Token, False)
        Else
            entry.LastSeenUtc = DateTime.UtcNow
        End If
        PurgeIfDue()
        Return New SessionView(entry)
    End Function

    ''' <summary>登出:移除服务端会话并让浏览器立刻丢弃 cookie。</summary>
    Public Sub Destroy(ByVal session As IHttpSession, ByRef request As IHttpRequest, ByRef response As IHttpResponse)
        If session IsNot Nothing Then
            Dim token As String = session.Id
            If Not String.IsNullOrEmpty(token) Then
                Dim removed As Entry = Nothing
                _sessions.TryRemove(token, removed)
            End If
            session.Clear()
        End If
        WriteCookie(request, response, "", True)
    End Sub

    Private Function IsStale(ByVal entry As Entry) As Boolean
        Return entry.LastSeenUtc.AddSeconds(_idleTimeoutSeconds) <= DateTime.UtcNow
    End Function

    Private Sub PurgeIfDue()
        Dim nowUtc As DateTime = DateTime.UtcNow
        If nowUtc - _lastPurgeUtc < TimeSpan.FromMinutes(1) Then Return
        _lastPurgeUtc = nowUtc
        Dim cutoff As DateTime = nowUtc.AddSeconds(-_idleTimeoutSeconds)
        For Each pair As KeyValuePair(Of String, Entry) In _sessions
            If pair.Value.LastSeenUtc <= cutoff Then
                Dim removed As Entry = Nothing
                _sessions.TryRemove(pair.Key, removed)
            End If
        Next
    End Sub

    Private Function ReadCookie(ByRef request As IHttpRequest) As String
        Try
            If request Is Nothing OrElse request.Cookies Is Nothing Then Return Nothing
            Dim cookie As RequestCookie = request.Cookies(_cookieName)
            If cookie Is Nothing Then Return Nothing
            Return cookie.Value
        Catch
            Return Nothing
        End Try
    End Function

    Private Sub WriteCookie(ByRef request As IHttpRequest, ByRef response As IHttpResponse, ByVal token As String, ByVal expire As Boolean)
        Dim value As String = _cookieName & "=" & token & "; Path=/; HttpOnly; SameSite=Lax"
        If expire Then
            value &= "; Max-Age=0; Expires=Thu, 01 Jan 1970 00:00:00 GMT"
        End If
        If request IsNot Nothing AndAlso request.Secure Then value &= "; Secure"
        response.AddHeader("Set-Cookie", value)
    End Sub

    Private Shared Function NewToken() As String
        Dim bytes(15) As Byte
        Using rng As New RNGCryptoServiceProvider()
            rng.GetBytes(bytes)
        End Using
        Return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant()
    End Function

End Class
