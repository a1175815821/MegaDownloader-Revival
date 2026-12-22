Imports System.IO
Imports System.Xml

Public Class StreamingLibrary

    Private _LibraryElementList As List(Of LibraryElement)
    Private _NextID As Integer
    Private ReadOnly _sync As New Object
    Private ReadOnly _loadSync As New Object
    Private ReadOnly _saveSync As New Object
    Private ReadOnly _sourcePath As String
    Private _transientBlockedSource As String
    ''' <summary>加载时文件被瞬时占用(杀软/备份/同步盘)而不是真的损坏。磁盘上的库可能
    ''' 完好,此时内存里却是空库 —— 任何写盘都会用"空库+新增一条"覆盖掉用户的整库,
    ''' 原件还会被 File.Replace 挤进 .bak,下次保存连 .bak 一起毁掉。
    ''' 置位后 SaveXML 一律拒写,保住磁盘文件(与本轮 Configuracion/Paquete 的 P0-3 同策略)。</summary>
    Private _LoadTransientError As Boolean
    ''' <summary>磁盘上的库文件存在但主备都无法解析(真损坏,区别于全新安装和杀软占用)。
    ''' 此时内存为空库且写盘被拒,避免用"空库+新增一条"覆盖损坏原件;修复或删除文件后
    ''' 重启即可恢复。</summary>
    Private _LoadCorruptError As Boolean
    Private _SavePending As Boolean
    Private _revision As Long
    ' 非瞬时失败(权限/磁盘满/路径错误)连续失败时停掉每秒重试:SavePending 仍为
    ' True(改动未落盘),但恢复计时器不再反复尝试,状态栏也降级为已停提示。
    ' 出现新修改时清零计数并解除 suspended,下一次修改会立刻尝试保存。
    Private _SaveFailureStreak As Integer
    Private _SaveSuspended As Boolean


    Public Sub New()
        Me.New(Nothing)
    End Sub

    Friend Sub New(ByVal sourcePath As String)
        _sourcePath = If(sourcePath Is Nothing, Nothing, Path.GetFullPath(sourcePath))
        Init()
    End Sub

    Public Sub Init()
        SyncLock _sync
            _LibraryElementList = New List(Of LibraryElement)
            _NextID = 1
            _revision = 0
            System.Threading.Volatile.Write(_SavePending, False)
            System.Threading.Volatile.Write(_SaveFailureStreak, 0)
            System.Threading.Volatile.Write(_SaveSuspended, False)
        End SyncLock
    End Sub

    Public Function Elements() As List(Of LibraryElement)
        SyncLock _sync
            Return New List(Of LibraryElement)(_LibraryElementList)
        End SyncLock
    End Function

    ' Elements() deliberately hands back a copy, so mutating through it is a silent no-op
    ' that SaveXML would then persist as "nothing changed". Callers must use these instead.
    Public Sub AddElement(ByVal element As LibraryElement)
        SyncLock _sync
            _LibraryElementList.Add(element)
            MarkChanged()
        End SyncLock
    End Sub

    Public Sub AddNewElement(ByVal element As LibraryElement)
        SyncLock _sync
            element.ID = _NextID.ToString()
            _NextID += 1
            _LibraryElementList.Add(element)
            MarkChanged()
        End SyncLock
    End Sub

    Public Function RemoveElement(ByVal element As LibraryElement) As Boolean
        SyncLock _sync
            If Not _LibraryElementList.Remove(element) Then Return False
            MarkChanged()
            Return True
        End SyncLock
    End Function

    Friend Sub MarkChanged()
        SyncLock _sync
            _revision += 1
            System.Threading.Volatile.Write(_SavePending, True)
            ' 新改动给保存一次新机会:清掉连续失败计数与 suspended,
            ' 否则用户刚做的编辑永远不会被尝试落盘。
            System.Threading.Volatile.Write(_SaveFailureStreak, 0)
            System.Threading.Volatile.Write(_SaveSuspended, False)
        End SyncLock
    End Sub

    Public Sub LoadXML()
        SyncLock _loadSync
            Dim filePath As String = If(_sourcePath, ObtenerRutaFicheroConfiguracion())
            Dim document As XmlDocument = Nothing
            Dim recovered As Boolean = False
            Dim transientFailure As Boolean = False
            SyncLock Mutex.GuardarConfig
                If Not AtomicFile.TryLoadXmlWithRecoveryInfo(filePath, document, recovered, transientFailure, _transientBlockedSource, AtomicFile.StartupAttempts, AtomicFile.StartupRetryDelayMs) Then
                    ' 既不是瞬时占用、磁盘上又存在主或备文件,说明内容真的损坏;全新安装两者皆缺失才是正常空库。
                    Dim corruptFailure As Boolean = Not transientFailure AndAlso (File.Exists(filePath) OrElse File.Exists(filePath & ".bak"))
                    SyncLock _sync
                        System.Threading.Volatile.Write(_LoadTransientError, transientFailure OrElse corruptFailure)
                        System.Threading.Volatile.Write(_LoadCorruptError, corruptFailure)
                    End SyncLock
                    If transientFailure Then
                        Log.WriteError("Streaming library is locked; writes are suspended: " & filePath)
                    ElseIf corruptFailure Then
                        Log.WriteError("Streaming library could not be read as a valid library (primary and backup failed); writes are suspended: " & filePath)
                    End If
                    Return
                End If
            End SyncLock
            If recovered Then
                Log.WriteWarning("Streaming library restored from backup.")
            End If
            Dim nextID As Integer
            Dim elements As List(Of LibraryElement) = ParseLibrary(document, nextID)
            SyncLock _sync
                _LibraryElementList = elements
                _NextID = nextID
                _revision += 1
                System.Threading.Volatile.Write(_SavePending, False)
                System.Threading.Volatile.Write(_SaveFailureStreak, 0)
                System.Threading.Volatile.Write(_SaveSuspended, False)
                System.Threading.Volatile.Write(_LoadTransientError, False)
                System.Threading.Volatile.Write(_LoadCorruptError, False)
            End SyncLock
        End SyncLock
    End Sub

    Private Shared Function ParseLibrary(document As XmlDocument, ByRef nextID As Integer) As List(Of LibraryElement)
        Dim elements As New List(Of LibraryElement)
        nextID = 1
        Dim idAttribute As XmlNode = document.DocumentElement.SelectSingleNode("Elements/@nextID")
        If idAttribute IsNot Nothing AndAlso IsNumeric(idAttribute.Value) Then nextID = CInt(idAttribute.Value)
        For Each node As XmlNode In document.DocumentElement.SelectNodes("Elements/Element")
            Dim element As New LibraryElement
            element.LoadXML(node, False)
            elements.Add(element)
        Next
        Return elements
    End Function

    ''' <summary>B2: 主窗体恢复计时器用来判断媒体库是否仍处于加载降级状态。</summary>
    Public ReadOnly Property LoadTransientError As Boolean
        Get
            Return System.Threading.Volatile.Read(_LoadTransientError)
        End Get
    End Property

    Public ReadOnly Property LoadCorruptError As Boolean
        Get
            Return System.Threading.Volatile.Read(_LoadCorruptError)
        End Get
    End Property

    Public ReadOnly Property SavePending As Boolean
        Get
            Return System.Threading.Volatile.Read(_SavePending)
        End Get
    End Property

    ''' <summary>连续保存失败已达上限、自动重试已停(改动仍在内存,未落盘)。
    ''' 状态栏据此区分"重试中"与"已停";出现新修改会解除。</summary>
    Public ReadOnly Property SaveSuspended As Boolean
        Get
            Return System.Threading.Volatile.Read(_SaveSuspended)
        End Get
    End Property

    Friend ReadOnly Property SaveFailureStreak As Integer
        Get
            Return System.Threading.Volatile.Read(_SaveFailureStreak)
        End Get
    End Property

    Public Function TryRecoverFromTransientLock() As Boolean
        Return RecoverUsing(Function()
                                Dim document As XmlDocument = Nothing
                                Dim filePath As String = If(_sourcePath, ObtenerRutaFicheroConfiguracion())
                                AtomicFile.TryReloadAfterTransientFailure(filePath, _transientBlockedSource, document)
                                Return document
                            End Function)
    End Function

    Friend Function RecoverUsing(loadDocument As Func(Of XmlDocument)) As Boolean
        SyncLock _loadSync
            If Not LoadTransientError Then Return False
            Try
                Dim document As XmlDocument = loadDocument()
                If document Is Nothing Then Return False
                Dim nextID As Integer
                Dim elements As List(Of LibraryElement) = ParseLibrary(document, nextID)
                ' Merge the current live list at commit time. HTTP requests can add
                ' entries while the persisted document is being read and parsed.
                SyncLock _sync
                    For Each element As LibraryElement In _LibraryElementList
                        element.ID = nextID.ToString()
                        nextID += 1
                        elements.Add(element)
                    Next
                    _LibraryElementList = elements
                    _NextID = nextID
                    MarkChanged()
                    _transientBlockedSource = Nothing
                    System.Threading.Volatile.Write(_LoadTransientError, False)
                    System.Threading.Volatile.Write(_LoadCorruptError, False)
                End SyncLock
            Catch ex As Exception
                Log.WriteError("Streaming library recovery failed: " & Log.SafeException(ex))
                Return False
            End Try
            ' Recovery path respects the suspension gate: after a non-transient
            ' failure streak the 1s heartbeat must not keep hammering the disk.
            ' A new edit clears the gate via MarkChanged.
            If Not SaveXML(True) Then Return False
            Log.WriteInfo("Streaming library recovered after the on-disk file was unlocked.")
            Return True
        End SyncLock
    End Function

    ''' <summary>连续失败几次后停掉自动重试(约 5 秒量级)。真正的瞬时占用(杀软扫描)
    ''' 通常几秒内解除;权限/磁盘/路径类错误不会因重试变好,继续每秒重试只会刷日志
    ''' 并让状态栏一直降级。新修改到来时 MarkChanged 会清零计数并解除 suspended。</summary>
    Friend Const MaxSaveFailureStreak As Integer = 5

    ''' <summary>
    ''' SaveXML 的可选停重试闸:恢复计时器传 True(respectSuspended),普通保存路径
    ''' 不传(默认 False)行为不变——用户刚做的编辑永远会尝试一次。streak 语义由
    ''' 单测以真实锁文件驱动 TryRecoverPending 覆盖(连续失败后 suspended)。
    ''' </summary>
    Public Function SaveXML() As Boolean
        Return SaveXML(False)
    End Function

    Public Function SaveXML(respectSuspended As Boolean) As Boolean
        ' Serialize writers before taking a snapshot. A save prepared during
        ' recovery must never overwrite the merged collection with an older view.
        SyncLock _saveSync
            If respectSuspended AndAlso System.Threading.Volatile.Read(_SaveSuspended) Then Return False
            System.Threading.Volatile.Write(_SavePending, True)
            Dim document As New XmlDocument
            Dim root As XmlNode = document.AppendChild(document.CreateElement("XML"))
            Dim elementList As XmlNode = root.AppendChild(document.CreateElement("Elements"))
            Dim revision As Long
            SyncLock _sync
                If _LoadTransientError Then
                    If _LoadCorruptError Then
                        Log.WriteWarning("Skipping streaming library save: the on-disk library is corrupt; the original file is preserved.")
                    Else
                        Log.WriteWarning("Skipping streaming library save: the persisted library is still locked.")
                    End If
                    Return False
                End If
                elementList.Attributes.Append(document.CreateAttribute("nextID")).Value = _NextID.ToString()
                For Each element As LibraryElement In _LibraryElementList
                    element.SaveXML(elementList, False)
                Next
                revision = _revision
            End SyncLock
            SyncLock Mutex.GuardarConfig
                Try
                    AtomicFile.SaveXml(document, If(_sourcePath, ObtenerRutaFicheroConfiguracion()))
                    SyncLock _sync
                        System.Threading.Volatile.Write(_SavePending, revision <> _revision)
                        System.Threading.Volatile.Write(_SaveFailureStreak, 0)
                        System.Threading.Volatile.Write(_SaveSuspended, False)
                    End SyncLock
                    Return True
                Catch ex As Exception
                    Log.WriteError("Error saving streaming library: " & Log.SafeException(ex))
                    SyncLock _sync
                        Dim streak As Integer = System.Threading.Volatile.Read(_SaveFailureStreak) + 1
                        System.Threading.Volatile.Write(_SaveFailureStreak, streak)
                        If streak >= MaxSaveFailureStreak Then
                            System.Threading.Volatile.Write(_SaveSuspended, True)
                            Log.WriteWarning("Streaming library save keeps failing (" & streak &
                                " times); automatic retry suspended. Changes stay in memory " &
                                "and a new change will retry saving.")
                        End If
                    End SyncLock
                    Return False
                End Try
            End SyncLock
        End SyncLock
    End Function

    Private Shared Function ObtenerRutaFicheroConfiguracion() As String

        Dim PathLog As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MegaDownloader/Library")

        If Not System.IO.Directory.Exists(PathLog) Then
            System.IO.Directory.CreateDirectory(PathLog)
        End If
        PathLog = Path.Combine(PathLog, "StreamingLibrary.xml")
        Return PathLog
    End Function


End Class

Public Class StreamingLibrarySaveException
    Inherits IOException

    Public Sub New()
        MyBase.New(Language.GetText("StreamingLibrary_SavePending"))
    End Sub
End Class
