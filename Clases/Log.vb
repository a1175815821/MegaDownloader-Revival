Imports System.IO

Public Class Log

    Public Enum LevelLogType
        Minimal = 0 ' Only errors
        Normal = 1  ' Errors + warnings
        Info = 2    ' Errors + warnings + info
        Debug = 3   ' Errors + warnings + info + debug
    End Enum

    Private Shared _syncObject As Object = New Object
    Private Shared _LogLevel As LevelLogType = LevelLogType.Normal
    Private Shared _Buffer As System.Text.StringBuilder = Nothing
    Private Shared _LastWrite As Date = DateTime.UtcNow

    ' Web 远控 2.0: 最近日志环形缓冲(进程内,供只读接口 /ajax_log 排障用)。
    ' 只保存已经过 Redact 的文本;输出前再把用户目录替换成 %USERPROFILE%。
    Private Shared ReadOnly _Recent As New Generic.Queue(Of RecentLogEntry)
    Private Shared ReadOnly _RecentLock As New Object
    Private Const MaxRecentEntries As Integer = 200

    Public NotInheritable Class RecentLogEntry
        Public ReadOnly Property Hora As String
        Public ReadOnly Property Nivel As String
        Public ReadOnly Property Texto As String

        Public Sub New(ByVal hora As String, ByVal nivel As String, ByVal texto As String)
            Me.Hora = hora
            Me.Nivel = nivel
            Me.Texto = texto
        End Sub
    End Class

    Private Shared Function LevelName(ByVal level As LevelLogType) As String
        Select Case level
            Case LevelLogType.Minimal : Return "error"
            Case LevelLogType.Normal : Return "warn"
            Case LevelLogType.Info : Return "info"
            Case Else : Return "debug"
        End Select
    End Function

    ''' <summary>返回最近的日志条目(按时间正序)。文本已脱敏,不包含分享链接密钥/口令。</summary>
    Public Shared Function GetRecentEntries(Optional ByVal maxCount As Integer = 100) As Generic.List(Of RecentLogEntry)
        Dim result As New Generic.List(Of RecentLogEntry)
        SyncLock _RecentLock
            Dim arr As RecentLogEntry() = _Recent.ToArray()
            Dim start As Integer = Math.Max(0, arr.Length - Math.Max(1, maxCount))
            For i As Integer = start To arr.Length - 1
                result.Add(New RecentLogEntry(arr(i).Hora, arr(i).Nivel, SanitizeForDisplay(arr(i).Texto)))
            Next
        End SyncLock
        Return result
    End Function

    Private Shared Function SanitizeForDisplay(ByVal text As String) As String
        If String.IsNullOrEmpty(text) Then Return text
        Try
            Dim profile As String = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            If Not String.IsNullOrEmpty(profile) Then
                text = System.Text.RegularExpressions.Regex.Replace(text, System.Text.RegularExpressions.Regex.Escape(profile), "%USERPROFILE%", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            End If
        Catch
        End Try
        Return text
    End Function
    ' Log retention: files older than this many days are purged. Purge runs once
    ' per process session to avoid scanning the log folder on every flush.
    Private Const RetentionDays As Integer = 30
    Private Shared _purgePerformed As Boolean = False


    Public Shared WriteOnly Property SetLogLevel() As LevelLogType
        Set(value As LevelLogType)
            _LogLevel = value
        End Set
    End Property

    Public Shared Sub WriteError(Text As String)
        WriteLog(Redact(Text), LevelLogType.Minimal)
    End Sub

    ''' <summary>
    ''' Exception text without full URI / MEGA link material.
    ''' </summary>
    Public Shared Function SafeException(ByVal ex As Exception) As String
        If ex Is Nothing Then Return String.Empty
        Return Redact(ex.GetType().Name & ": " & ex.Message)
    End Function

    Public Shared Function Redact(ByVal text As String) As String
        If String.IsNullOrEmpty(text) Then Return text
        Dim t As String = text
        Try
            t = System.Text.RegularExpressions.Regex.Replace(t, "(?i)https?://[^\s""']+", "[url]")
            t = System.Text.RegularExpressions.Regex.Replace(t, "(?i)mega://[^\s""']+", "[mega-link]")
            ' 无协议 mega.nz/mega.co.nz 链接（URLExtractor 显式支持）同样携带 #文件密钥。
            t = System.Text.RegularExpressions.Regex.Replace(t, "(?i)(?<![A-Za-z0-9.\-])(?:www\.)?mega\.(?:co\.)?nz/[^\s""']+", "[mega-link]")
            t = System.Text.RegularExpressions.Regex.Replace(t, "(?i)(filekey|key|sid|password|token)\s*[=:]\s*[^\s,;]+", "$1=[redacted]")
        Catch
        End Try
        Return t
    End Function

    ' P1-4: level filtering moved ahead of Redact. The three regex passes are the
    ' expensive part of a dropped log line, and debug/info lines are dropped at the
    ' default Normal level.
    Public Shared ReadOnly Property IsDebugEnabled As Boolean
        Get
            Return _LogLevel >= LevelLogType.Debug
        End Get
    End Property

    Public Shared Sub WriteWarning(Text As String)
        If _LogLevel < LevelLogType.Normal Then Exit Sub
        WriteLog(Redact(Text), LevelLogType.Normal)
    End Sub

    Public Shared Sub WriteInfo(Text As String)
        If _LogLevel < LevelLogType.Info Then Exit Sub
        WriteLog(Redact(Text), LevelLogType.Info)
    End Sub

    Public Shared Sub WriteDebug(Text As String)
        If _LogLevel < LevelLogType.Debug Then Exit Sub
        WriteLog(Redact(Text), LevelLogType.Debug)
    End Sub


    Public Shared Sub WriteLog(Text As String, Level As LevelLogType)
        If _LogLevel < Level Then Exit Sub

        SyncLock (_syncObject)

            If _Buffer Is Nothing Then
                _Buffer = New System.Text.StringBuilder
            End If

            _Buffer.Append(DateTime.UtcNow.ToString("s"))
            _Buffer.Append(":")
            _Buffer.Append(DateTime.UtcNow.ToString("fff"))
            _Buffer.Append("Z [ID#")
            _Buffer.Append(System.Threading.Thread.CurrentThread.ManagedThreadId)
            _Buffer.Append("] >>> ")
            _Buffer.AppendLine(Text)

            Try
                SyncLock _RecentLock
                    _Recent.Enqueue(New RecentLogEntry(DateTime.Now.ToString("HH:mm:ss"), LevelName(Level), Redact(Text)))
                    While _Recent.Count > MaxRecentEntries
                        _Recent.Dequeue()
                    End While
                End SyncLock
            Catch
            End Try

        End SyncLock

        Flush(False)
    End Sub

    Public Shared Sub Flush(forceFlush As Boolean)
        Dim DoFlush As Boolean = False

        SyncLock (_syncObject)
            DoFlush = (_LastWrite.AddSeconds(10) < DateTime.UtcNow)

            If (DoFlush Or forceFlush) And _Buffer IsNot Nothing AndAlso _Buffer.Length > 0 Then
                Dim PathLog As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MegaDownloader/Log")

                ' N-P2-3: never let logging throw. A log file held open by another
                ' process (notepad) or a full disk used to make WriteError itself throw
                ' from inside background catch blocks, masking the original error and
                ' (on raw worker threads) killing the process. Best effort: on failure
                ' drop this batch and retry on the next write.
                Try
                    If Not System.IO.Directory.Exists(PathLog) Then
                        System.IO.Directory.CreateDirectory(PathLog)
                    End If
                    Using t As New StreamWriter(PathLog & "\Log_" & DateTime.UtcNow.ToString("yyyyMMdd") & ".txt", True)
                        t.Write(_Buffer.ToString)
                    End Using
                    _Buffer = Nothing
                    _LastWrite = DateTime.UtcNow

                    ' Purge old log files once per process session.
                    If Not _purgePerformed Then
                        _purgePerformed = True
                        PurgeOldLogs(PathLog, RetentionDays)
                    End If
                Catch ex As Exception
                    ' Nowhere to report this — swallow and DROP this batch (re-appending
                    ' it on the next write would grow the buffer without bound while the
                    ' log directory stays broken; a lost log batch is the lesser evil).
                    ' _LastWrite is refreshed so the next attempt happens after the
                    ' regular interval instead of hammering a failing disk.
                    _Buffer = Nothing
                    _LastWrite = DateTime.UtcNow
                End Try
            End If
        End SyncLock
    End Sub

    ''' <summary>
    ''' Deletes log files older than the retention period. Best-effort: any error
    ''' is swallowed so logging never fails because of cleanup issues.
    ''' </summary>
    Private Shared Sub PurgeOldLogs(logDir As String, days As Integer)
        Try
            Dim cutoff As Date = DateTime.UtcNow.AddDays(-days)
            For Each f As String In System.IO.Directory.GetFiles(logDir, "Log_*.txt")
                Try
                    Dim fi As New System.IO.FileInfo(f)
                    If fi.LastWriteTimeUtc < cutoff Then fi.Delete()
                Catch
                End Try
            Next
        Catch
        End Try
    End Sub



End Class