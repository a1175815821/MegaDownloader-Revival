Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Text

''' <summary>
''' 登录限速，供内置网页（Web 远控与流媒体库）共用：并发上限 + 按来源 IP 分桶的滑动窗口失败锁定。
''' 每次登录尝试的密码校验都较重（远控走 PBKDF2），无限速的 POST 轰炸会打满线程池；
''' 按 IP 分桶可以避免单一来源把所有人锁死。
''' </summary>
Public NotInheritable Class WebLoginThrottle

    Private Sub New()
    End Sub

    Private Shared ReadOnly _LoginRateLock As New Object
    Private Shared ReadOnly _LoginFailuresByClient As New Dictionary(Of String, List(Of Date))(StringComparer.Ordinal)
    Private Shared _ActiveLogins As Integer = 0
    Private Const MaxConcurrentLogins As Integer = 4
    Private Const MaxLoginFailuresPerWindow As Integer = 10
    Private Const LoginFailureWindowSeconds As Integer = 60
    Private Const MaxTrackedLoginClients As Integer = 256

    Friend Shared Function ClientKey(ByRef request As HttpServer.IHttpRequest) As String
        Try
            If request IsNot Nothing AndAlso request.RemoteEndPoint IsNot Nothing AndAlso request.RemoteEndPoint.Address IsNot Nothing Then
                Return request.RemoteEndPoint.Address.ToString()
            End If
        Catch
        End Try
        Return "unknown"
    End Function

    ''' <summary>失败锁定窗口检查(按来源 IP):窗口内失败次数达到上限则拒绝服务。</summary>
    Friend Shared Function IsLockedOut(ByVal clientKey As String) As Boolean
        SyncLock _LoginRateLock
            Dim cutoff As Date = Now.AddSeconds(-LoginFailureWindowSeconds)
            PruneExpiredClients(cutoff)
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

    Friend Shared Sub RecordFailure(ByVal clientKey As String)
        SyncLock _LoginRateLock
            Dim list As List(Of Date) = Nothing
            If Not _LoginFailuresByClient.TryGetValue(clientKey, list) Then
                list = New List(Of Date)
                _LoginFailuresByClient(clientKey) = list
            End If
            list.Add(Now)
        End SyncLock
    End Sub

    ''' <summary>占用一个并发登录名额；无论成功、失败都必须在 Finally 中调用 <see cref="Leave"/> 释放。</summary>
    Friend Shared Function TryEnter() As Boolean
        If System.Threading.Interlocked.Increment(_ActiveLogins) > MaxConcurrentLogins Then
            System.Threading.Interlocked.Decrement(_ActiveLogins)
            Return False
        End If
        Return True
    End Function

    Friend Shared Sub Leave()
        System.Threading.Interlocked.Decrement(_ActiveLogins)
    End Sub

    Private Shared Sub PruneExpiredClients(ByVal cutoff As Date)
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

End Class

''' <summary>内置网页的响应写出工具，Web 远控与流媒体库共用。</summary>
Friend Module WebHttpResponse

    ''' <summary>写出文本响应；客户端声明支持 gzip 时压缩输出。</summary>
    Public Sub WriteText(ByRef request As HttpServer.IHttpRequest, ByRef response As HttpServer.IHttpResponse, ByVal ResponseBody As String)

        Dim acceptEncoding As String = request.Headers("Accept-Encoding")

        If Not String.IsNullOrEmpty(acceptEncoding) AndAlso acceptEncoding.ToLower.Contains("gzip") Then
            response.AddHeader("Content-Encoding", "gzip")

            Dim bytes As Byte() = UTF8Encoding.UTF8.GetBytes(ResponseBody)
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
            Using writer As New StreamWriter(response.Body, New UTF8Encoding(False), 1024, leaveOpen:=True)
                writer.Write(ResponseBody)
                writer.Flush()
            End Using
        End If
    End Sub

End Module
