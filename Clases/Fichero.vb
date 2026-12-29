Imports System.Collections.Specialized
Imports System.Text.RegularExpressions
Imports System.ComponentModel
Imports System.Runtime.InteropServices
Imports Microsoft.Win32.SafeHandles
Imports System.Xml
Imports System.Security
Imports System.Threading

Public Class Fichero
	Implements IDescarga, IDisposable
	
	
	Public Const HIDDEN_LINK As String = "{HIDDEN}"
	Public Const HIDDEN_LINK_DESC As String = "** LINK NOT VISIBLE **"
	
	Public _FileID As SecureString ' Codificado!!
	
	Public _FileKey As SecureString ' Codificado!!
	
	Public _URL As SecureString ' Codificado!!
	
	Public _URLFichero As SecureString ' Codificado!!

    Public NombreFichero As String ' Solo el nombre del fichero, sin ruta

    Public MegaAccountEmail As String = String.Empty
    Friend MegaAccountTransferEmail As String = String.Empty
    Friend MegaDriveNodeHandle As ULong?
    Friend MegaDriveNodeModified As Long?
    Friend MegaDriveWaitingForQuota As Boolean
    Friend MegaAccountErrorCode As Integer?
    Friend PublicFolderAccountLink As String
    Friend FixedDownloadIdentity As Boolean

    Friend ReadOnly Property AccountIsBound As Boolean
        Get
            Return MegaDriveNodeHandle.HasValue OrElse FixedDownloadIdentity
        End Get
    End Property

    Friend ReadOnly Property MegaAccountDownloadLink As String
        Get
            Return If(PublicFolderListing.IsFileLink(PublicFolderAccountLink), PublicFolderAccountLink, GetMegaAccountLink(Me.URL))
        End Get
    End Property

    Friend ReadOnly Property IsWaitingForFixedAccount As Boolean
        Get
            Return FixedDownloadIdentity AndAlso UsesMegaAccount AndAlso Not MegaAccountService.Current.GetStatus(MegaAccountEmail).SignedIn
        End Get
    End Property

    Friend ReadOnly Property EffectiveMegaAccountEmail As String
        Get
            Return If(AccountIsBound OrElse String.IsNullOrEmpty(MegaAccountTransferEmail), MegaAccountEmail, MegaAccountTransferEmail)
        End Get
    End Property

    Friend ReadOnly Property IsMegaAccountConnecting As Boolean
        Get
            Return UsesMegaAccount AndAlso MegaAccountService.Current.GetStatus(EffectiveMegaAccountEmail).Connecting
        End Get
    End Property

    Friend ReadOnly Property HasRecordedMegaAccountOutput As Boolean
        Get
            Return UsesMegaAccount AndAlso Porcentaje = 100D AndAlso Not String.IsNullOrEmpty(completedFileName)
        End Get
    End Property

    ''' <summary>True when this task already delivered a file. A retry must then keep the completed
    ''' progress so the downloader reuses that file and only the failed post-download step (automatic
    ''' extraction) runs again, instead of downloading the whole file a second time and leaving a
    ''' "name (2)" duplicate behind.</summary>
    Friend ReadOnly Property HasDeliveredOutput As Boolean
        Get
            Return Not String.IsNullOrEmpty(completedFileName)
        End Get
    End Property

    Friend ReadOnly Property UsesMegaAccount As Boolean
        Get
            Return MegaDriveNodeHandle.HasValue OrElse Not String.IsNullOrEmpty(MegaAccountEmail)
        End Get
    End Property

    ' Accept only direct public files; never turn a folder child or encoded link into one.
    Private Shared ReadOnly accountFilePattern As New Regex(
        "\A(?:(?:https?://)?(?:www\.)?mega\.(?:co\.)?nz/(?:file/(?<id>[A-Za-z0-9_-]{8})#|#!(?<id>[A-Za-z0-9_-]{8})!)|mega:(?:/{2,3})?#?!(?<id>[A-Za-z0-9_-]{8})!)(?<key>[A-Za-z0-9_-]{43})=?\z",
        RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)

    Friend Shared Function GetMegaAccountLink(link As String) As String
        Dim match As Match = accountFilePattern.Match(If(link, ""))
        If Not match.Success Then Return Nothing
        Return "https://mega.nz/file/" & match.Groups("id").Value & "#" & match.Groups("key").Value
    End Function

    Friend Shared Function IsPermanentMegaAccountError(code As Integer) As Boolean
        Return code = -9 OrElse code = -11 OrElse code = -14 OrElse code = -16
    End Function

    ' SDK internal/network, rate/connection limits, incomplete and temporary failures.
    Private Shared ReadOnly transientMegaAccountErrors As Integer() = {-1, -3, -4, -6, -13, -18, -19}

    Friend Shared Function IsTransientMegaAccountError(code As Integer) As Boolean
        Return Array.IndexOf(transientMegaAccountErrors, code) >= 0
    End Function

    Public PartialFileName As String = FileDownloader.CreatePartialFileName()

    ' Empty means no delivered output; Nothing identifies an older queue entry.
    Private completedFileName As String = ""

    ' Compare the name actually delivered after a collision, without probing or
    ' opening an output on the UI thread.
    Friend ReadOnly Property InventoryName As String
        Get
            Dim delivered = completedFileName
            Return If(String.IsNullOrEmpty(delivered), NombreFichero, delivered)
        End Get
    End Property

    Private _verifiedOutputPath As String
    Private _verifiedOutputIdentity As String
    Private _outputConfirmationIdentity As String
    Friend OutputPreservedPath As String
    ''' <summary>只删除未完成的 .part/私有检查点,保留已交付的成品文件
    ''' ("移除全部失败项→只删 .part"用; 成品留给后续重试或用户自行处理)。</summary>
    Friend MarcadoParaBorrarSoloParcial As Boolean

    ''' <summary>B4: 16 字节(4 词)公链 key 没有内嵌 MetaMAC。预热时标记出来,
    ''' 由界面一次性请求用户显式确认,而不是静默把成品留在磁盘上。</summary>
    Public OutputNeedsConfirmation As Boolean = False
    Public OutputConfirmationPath As String = Nothing
    Public ConfirmUnverifiedOutputDeletion As Boolean = False

    ''' <summary>B7: CancellationComplete 的一次性门闩,以及 Main.DisposeFichero 的幂等标记。</summary>
    Private _cancellationNotified As Integer = 0
    Public DisposalHandled As Integer = 0
	
    Public RutaLocal As String

    Public RutaRelativa As String
	
	Public TamanoBytes As Long
	
	Public NumeroConexionesAbiertas As Integer
	
	Public NumeroChunksAsignados As Integer
	
	Public MD5 As String
	
	Public LinkVisible As Boolean
	
	Public DescripcionError As String

	''' <summary>v2.5 beta: 永久失败(链接失效/key错/无权限/被封),自愈跳过,需手动处理。</summary>
	Public EsErrorPermanente As Boolean = False

	''' <summary>v2.5 RC: 配额失败,配额期内自愈跳过,到期由配额恢复统一唤醒。RC起持久化,重启后立即重试仍可捞回。</summary>
	Public FailedByQuota As Boolean = False

	Public FechaUltimoError As Date?
	
	Public Porcentaje As Decimal
	
	Public DescargaComenzada As Boolean ' Variable auxiliar que indica si la descarga ya ha comenzado (y no se puede cambiar su configuración de ruta y demás)
	
	Public DescargaProcesada As Boolean ' Indica si la descarga ya ha sido procesada (se ha verificado la URL del fichero, su tamaño, etc)
	
    Public ExtraccionFicheroAutomatica As Boolean

    Public ExtraccionFicheroPassword As String
	
	Public Prioridad As Integer
	
	Public VelocidadKBs As Decimal
	
	Public BytesDescargados As Long
	
	Public EstadoDescarga As Estado
	
	Public MarcadoParaBorrarFicheroLocal As Boolean

	''' <summary>删盘时顺带清理空目录用的包上下文(Eliminar 在 Stop 前写入,
	''' DisposeFichero 在异步删盘后消费一次即清)。平时始终为 Nothing。</summary>
	Public LimpiezaPaquete As Paquete = Nothing
	
	Private WithEvents Downloader As FileDownloader
	
	Public Event CancellationComplete As EventHandler
	
	Public TiempoEstimadoDescarga As String
	
	Public PausaIndividual As Boolean
	
	Public DescargaIndividual As Boolean
	
	Public DatosPartes As FileDownloader.DataPart
	
	Private NumErroresChunk As Integer
	Private FechaUltimoErrorChunk As Date?
	
	Public LimiteVelocidad As Integer
	
    Private UltimoErrorChunk As Exception

    Private Version As Integer

    Private Const NUM_MAX_ERRORES_CHUNK As Integer = 30
    ' 必须显著大于分块退避上限(约 16.5 秒),否则真正持续失败的重试会被误判为"已恢复",
    ' 保护永不触发。取 120 秒:持续失败约 8 分钟内累计到上限,几小时里的零星抖动不累积。
    Private Const CHUNK_ERROR_COOLDOWN_SECONDS As Integer = 120
    ' 分块失败回调可能来自线程池(退避后新建的 worker 无 UI 同步上下文),
    ' 冷却判定与计数递增必须成对原子,否则并发回调会互相覆盖。
    Private ReadOnly _errorChunkLock As New Object()
    Private ReadOnly _extractionCode As String = Guid.NewGuid().ToString("N")
	
	Public Sub New()
		Me.New("")
	End Sub
	
    Public Sub New(ByVal Url As String)
        Me.Version = 2
        Me.LinkVisible = True
        Me.URL = Url
        Me.URLFichero = ""
        Me.FileID = ""
        Me.FileKey = ""
        Me.NombreFichero = ""
        Me.RutaLocal = ""
        Me.RutaRelativa = ""
        Me.TamanoBytes = 0
        Me.MD5 = ""
        Me.Porcentaje = 0
        Me.DescargaComenzada = False
        Me.DescargaProcesada = False
        Me.ExtraccionFicheroAutomatica = False
        Me.ExtraccionFicheroPassword = Nothing
        Me.Prioridad = 0
        Me.VelocidadKBs = 0
        Me.EstadoDescarga = Estado.EnCola
        Me.MarcadoParaBorrarFicheroLocal = False
        Me.TamanoBytes = 0
        Me.BytesDescargados = 0
        Me.NumErroresChunk = 0
        Me.PausaIndividual = False
        Me.DescargaIndividual = False

    End Sub
	
	
    Private Const keyUrl As String = "xmpcphVkCTJ2unykcwRMBecz3jEnTX93Nv5KZGrtYK6LE3WE"
	Public Property URL As String
		Get
			Dim str As String = Criptografia.ToInsecureString(Me._URL)
            If String.IsNullOrEmpty(str) Or Me.Version > 1 Then
                Return str
            Else
                Return Criptografia.AES_DecryptString(str, keyUrl)
            End If
        End Get
        Set(value As String)
            If Me.Version > 1 Then
                Me._URL = Criptografia.ToSecureString(value)
            Else
                Me._URL = Criptografia.ToSecureString(Criptografia.AES_EncryptString(value, keyUrl))
            End If
            CacheSecureData = Nothing
        End Set
	End Property
	
	Public Property URLFichero As String
		Get
			Dim str As String = Criptografia.ToInsecureString(Me._URLFichero)
            If String.IsNullOrEmpty(str) Or Me.Version > 1 Then
                Return str
            Else
                Return Criptografia.AES_DecryptString(str, keyUrl)
            End If
		End Get
        Set(value As String)
            If Me.Version > 1 Then
                Me._URLFichero = Criptografia.ToSecureString(value)
            Else
                Me._URLFichero = Criptografia.ToSecureString(Criptografia.AES_EncryptString(value, keyUrl))
            End If
            CacheSecureData = Nothing
        End Set
    End Property


	Public Property FileID As String
		Get
			Dim str As String = Criptografia.ToInsecureString(Me._FileID)
            If String.IsNullOrEmpty(str) Or Me.Version > 1 Then
                Return str
            Else
                Return Criptografia.AES_DecryptString(str, keyUrl)
            End If
		End Get
        Set(value As String)
            If Me.Version > 1 Then
                Me._FileID = Criptografia.ToSecureString(value)
            Else
                Me._FileID = Criptografia.ToSecureString(Criptografia.AES_EncryptString(value, keyUrl))
            End If
            CacheSecureData = Nothing
        End Set
	End Property
	
	
	Public Property FileKey As String
		Get
			Dim str As String = Criptografia.ToInsecureString(Me._FileKey)
            If String.IsNullOrEmpty(str) Or Me.Version > 1 Then
                Return str
            Else
                Return Criptografia.AES_DecryptString(str, keyUrl)
            End If
		End Get
        Set(value As String)
            If Me.Version > 1 Then
                Me._FileKey = Criptografia.ToSecureString(value)
            Else
                Me._FileKey = Criptografia.ToSecureString(Criptografia.AES_EncryptString(value, keyUrl))
            End If
            CacheSecureData = Nothing
        End Set
    End Property

    Private Class Cache
        Public FileKey As String
        Public FileID As String
        Public URLFichero As String
        Public URL As String
        Public PublicFolderAccountLink As String
        Public PublicFolderAccountLinkSource As String
        Public FileIDSource As SecureString
        Public FileKeySource As SecureString
        Public URLSource As SecureString
        Public URLFicheroSource As SecureString
        Public LinkVisible As Boolean

        Public Function Matches(file As Fichero) As Boolean
            Return Object.ReferenceEquals(FileIDSource, file._FileID) AndAlso
                   Object.ReferenceEquals(FileKeySource, file._FileKey) AndAlso
                   Object.ReferenceEquals(URLSource, file._URL) AndAlso
                   Object.ReferenceEquals(URLFicheroSource, file._URLFichero) AndAlso
                   LinkVisible = file.LinkVisible AndAlso PublicFolderAccountLinkSource = file.PublicFolderAccountLink
        End Function
    End Class
    Private CacheSecureData As Cache = Nothing

    Private Sub CaptureCacheSources(cache As Cache)
        cache.FileIDSource = _FileID
        cache.FileKeySource = _FileKey
        cache.URLSource = _URL
        cache.URLFicheroSource = _URLFichero
        cache.LinkVisible = LinkVisible
    End Sub
    Private Sub RegenerateCacheSecureData()
        Dim c As New Cache
        c.FileID = Criptografia.EncryptString_DPAPI(_FileID)
        c.FileKey = Criptografia.EncryptString_DPAPI(_FileKey)
        Using secureUrl As SecureString = Criptografia.ToSecureString(If(LinkVisible, "", HIDDEN_LINK) & Criptografia.ToInsecureString(Me._URL))
            c.URL = Criptografia.EncryptString_DPAPI(secureUrl)
        End Using
        c.URLFichero = Criptografia.EncryptString_DPAPI(_URLFichero)
        If Not String.IsNullOrEmpty(PublicFolderAccountLink) Then
            Using secureShare = Criptografia.ToSecureString(PublicFolderAccountLink)
                c.PublicFolderAccountLink = Criptografia.EncryptString_DPAPI(secureShare)
            End Using
        End If
        c.PublicFolderAccountLinkSource = PublicFolderAccountLink
        CaptureCacheSources(c)
        CacheSecureData = c
    End Sub

	Public Function DescargaNombre() As String Implements IDescarga.DescargaNombre
		If String.IsNullOrEmpty(NombreFichero) Then
			Return FileID
        Else
            Return NombreFichero
        End If
    End Function
	
	Public Function DescargaPorcentaje() As Decimal Implements IDescarga.DescargaPorcentaje
		Return Porcentaje
	End Function
	
	Public Function DescargaTamanoBytes() As Long Implements IDescarga.DescargaTamanoBytes
		Return TamanoBytes
	End Function
	
	Public Function DescargaVelocidadKBs() As Decimal Implements IDescarga.DescargaVelocidadKBs
		Return VelocidadKBs
	End Function
	
	Public Function DescargaEstado() As Estado Implements IDescarga.DescargaEstado
		Return Me.EstadoDescarga
	End Function
	
	Public WriteOnly Property SetDescargaEstado As Estado
		Set(value As Estado)
			Me.EstadoDescarga = value
		End Set
	End Property
	
	
	Public Function DescargaPrioridad() As Integer Implements IDescarga.DescargaPrioridad
		Return Me.Prioridad
	End Function
	
	Public WriteOnly Property SetDescargaPrioridad As Integer
		Set(value As Integer)
			Me.Prioridad = value
		End Set
	End Property
	
	Public Function DescargaExtraccionAutomatica() As Boolean Implements IDescarga.DescargaExtraccionAutomatica
		Return Me.ExtraccionFicheroAutomatica
    End Function

    Public Function DescargaExtraccionPassword() As String Implements IDescarga.DescargaExtraccionPassword
        Return Me.ExtraccionFicheroPassword
    End Function
	
    Public WriteOnly Property SetDescargaExtraccionAutomatica(Password As String) As Boolean
        Set(value As Boolean)
            Me.ExtraccionFicheroAutomatica = value
            Me.ExtraccionFicheroPassword = Password
        End Set
    End Property
	
	Public Function DescargaTiempoEstimadoDescarga() As String Implements IDescarga.DescargaTiempoEstimadoDescarga
		Return TiempoEstimadoDescarga
	End Function
	
	Private _Actualizando As Boolean = False
	Public Sub ActualizarInformacionFichero(ByVal Config As Configuracion, ByRef ErrorObtenido As Conexion.TipoError, ByVal ComprobacionAntesDescarga As boolean, Optional ByVal ct As System.Threading.CancellationToken = Nothing)
        Dim previous As Estado
        Dim usesAccount As Boolean
        SyncLock Mutex.FicheroDownloader
            If _Actualizando OrElse disposedValue OrElse accountDownload IsNot Nothing Then Return
            usesAccount = UsesMegaAccount
            _Actualizando = True
            previous = EstadoDescarga
            EstadoDescarga = Estado.Verificando
        End SyncLock
        Try
            If usesAccount Then
                VerifyMegaAccountFile(ErrorObtenido, ct)
                Return
            End If
				
				Dim Info As Conexion.InformacionFichero = Conexion.ObtenerInformacionFichero(Config, Me.FileID, Me.FileKey, ComprobacionAntesDescarga, ct)
				' B2-⑩:字段批量回写必须持 FicheroDownloader 锁,与 GuardarXML/ActualizarDatosDescarga
				' 同锁互斥,否则关机存盘会读到半新半旧的撕裂对象(新 Key+旧 Size+旧分片表)。
				' 网络 IO 已在锁外完成,此处仅内存赋值,持锁极短无性能影响。
				SyncLock Mutex.FicheroDownloader
				If Info IsNot Nothing AndAlso Info.Err = Conexion.TipoError.SinErrores Then
					If Not String.IsNullOrEmpty(Info.URL) then Me.URLFichero = Info.URL
					' F5: a verified 0-byte file must store 0, not keep a stale size.
					Me.TamanoBytes = Math.Max(0, Info.Tamano)
					If Not String.IsNullOrEmpty(Info.Nombre) AndAlso
					   (Me.DatosPartes Is Nothing OrElse Not Me.DatosPartes.AllFinished OrElse String.IsNullOrEmpty(Me.NombreFichero)) Then
						' A completed task may already use a collision suffix on disk.
						' Keep that name while recovering extraction/verification.
						Me.NombreFichero = PathGuard.SanitizeFileName(Info.Nombre, "file")
					End If
					Me.MD5 = Info.MD5
					Me.DescargaProcesada = True
					Me.SetDescargaEstado = previous
					Me.FileKey = Info.FileKey
					Me.FileID = Info.FileID
				ElseIf Info IsNot Nothing AndAlso Info.Err <> Conexion.TipoError.SinErrores Then
					ErrorObtenido = Info.Err
					If Info.Err = Conexion.TipoError.QuotaExceeded Then
						Me.EstablecerError("MEGA transfer quota exceeded (EOVERQUOTA / HTTP 509)." & vbNewLine & _
							" * File code: " & Me.FileID & vbNewLine & _
							" * Internal info: " & Info.Errtxt, False, True)
					Else
						Me.EstablecerError("The file could not be verified." & vbNewLine & _
							" * File code: " & Me.FileID & vbNewLine & _
							" * Error type: " & Info.Err.ToString & vbNewLine & _
							" * Internal info: " & Info.Errtxt)
					End If
				End If
				End SyncLock
        Finally
            SyncLock Mutex.FicheroDownloader
                If EstadoDescarga = Estado.Verificando Then EstadoDescarga = previous
                _Actualizando = False
            End SyncLock
        End Try
    End Sub
	
	
	
	Public Shared Function ExtraerFileKey(ByVal URL As String) As String
		Return URLExtractor.ExtraerFileKey(URL)
	End Function
	
	Public Shared Function ExtraerFileID(ByVal URL As String) As String
		Return URLExtractor.ExtraerFileID(URL)
	End Function
	
	Public Sub BorrarFicheroLocal()
		If Not Me.MarcadoParaBorrarFicheroLocal Then Return
		Dim Ruta As String = String.Empty
		Dim errorException As Exception = Nothing
		Try
			If String.IsNullOrWhiteSpace(Me.RutaLocal) OrElse String.IsNullOrWhiteSpace(Me.NombreFichero) Then
				Throw New InvalidOperationException("Local path or file name is missing.")
			End If
			' B3: 归属判定可能要读整个文件算 MetaMAC(GB 级可达数十秒),必须放在
			' Mutex.DeletingFiles 之外,否则一次删除会阻塞所有其它删除。
			' 界面入口会先在后台线程 PrepareOutputOwnership() 预热,这里通常命中缓存。
			Dim completado As String = Nothing
			If MarcadoParaBorrarSoloParcial Then
				' 只清 .part/检查点:不要把已下载完成的成品一起删掉。
				OutputPreservedPath = Nothing
				OutputNeedsConfirmation = False
				OutputConfirmationPath = Nothing
			Else
				completado = GetCompletedFileForDeletion()
			End If
			Ruta = If(completado, String.Empty)
			Dim parcial As String = If(UsesMegaAccount AndAlso String.IsNullOrEmpty(Me.PartialFileName), Nothing,
			                           FileDownloader.GetPartialFilePath(Me.RutaLocal, Me.NombreFichero, Me.PartialFileName))
			SyncLock Mutex.DeletingFiles
				Try
					If Not String.IsNullOrEmpty(completado) Then
                        ' Delete the same file handle whose identity was checked.
                        Const FileDispositionInfo As Integer = 4
                        Using handle = OpenCompletedOutput(completado, forDeletion:=True)
                            Dim identity = ReadCompletedOutputIdentity(handle)
                            If identity IsNot Nothing AndAlso identity = _verifiedOutputIdentity Then
                                Dim deleteFile As Byte = 1
                                If Not SetFileInformationByHandle(handle, FileDispositionInfo, deleteFile, 1UI) Then Throw New Win32Exception()
                                completedFileName = ""
                            ElseIf System.IO.File.Exists(completado) Then
                                OutputPreservedPath = completado
                            End If
                        End Using
					End If
					If System.IO.File.Exists(parcial) Then
						Ruta = parcial
						System.IO.File.Delete(parcial)
					End If
				Catch e As Exception
					errorException = e
				End Try
			End SyncLock
			If errorException IsNot Nothing Then
				Log.WriteError("Error deleting local files - Path: " & Ruta & " - Error: " & errorException.ToString)
				WorkspacePrompt.Ask(System.Windows.Forms.Form.ActiveForm, Language.GetText("Error deleting local files - Path: %PATH% - Error: %ERROR%").Replace("%PATH%", Ruta).Replace("%ERROR%", errorException.Message), _
					Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
			End If
		Catch e As Exception
			Log.WriteError("Error deleting local files - Path: " & Ruta & " - Error: " & e.ToString)
		End Try
	End Sub

    Private Function CompletedOutputPath(fileName As String) As String
        If String.IsNullOrEmpty(fileName) OrElse System.IO.Path.GetFileName(fileName) <> fileName OrElse
           fileName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 Then
            Throw New ArgumentException("Invalid completed file name.")
        End If
        ' Do not sanitize an actual collision-suffixed name into a different path.
        Dim result As String = System.IO.Path.GetFullPath(System.IO.Path.Combine(RutaLocal, fileName))
        PathGuard.EnsurePathUnderRoot(RutaLocal, result, allowRoot:=False)
        Return result
    End Function

    Friend Function FindRecordedPublicOutput() As String
        Dim name = completedFileName
        If String.IsNullOrEmpty(name) Then Return Nothing
        Try
            Dim path = CompletedOutputPath(name)
            Dim expected = _verifiedOutputIdentity
            If Not String.IsNullOrEmpty(expected) AndAlso String.Equals(path, _verifiedOutputPath, StringComparison.OrdinalIgnoreCase) Then
                Using handle = OpenCompletedOutput(path)
                    If ReadCompletedOutputIdentity(handle) = expected Then Return path
                End Using
            End If
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is System.IO.IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return Nothing
        End Try
        Return Nothing
    End Function

    ''' <summary>True when the candidate path still holds the file whose identity was verified at
    ''' delivery. Older queue entries stored no identity; they keep the previous name+length check.</summary>
    Private Function RecordedOutputIsVerified(path As String) As Boolean
        If _verifiedOutputPath Is Nothing Then Return True
        If _verifiedOutputIdentity Is Nothing Then Return False
        If Not String.Equals(path, _verifiedOutputPath, StringComparison.OrdinalIgnoreCase) Then Return False
        Try
            Using handle = OpenCompletedOutput(path)
                Return ReadCompletedOutputIdentity(handle) = _verifiedOutputIdentity
            End Using
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is System.IO.IOException OrElse
                                   TypeOf ex Is UnauthorizedAccessException
            Return False
        End Try
    End Function

    Private Function GetCompletedFileForDeletion() As String
        OutputPreservedPath = Nothing
        OutputNeedsConfirmation = False
        OutputConfirmationPath = Nothing
        Dim recordedName = completedFileName
        Dim hasRecordedName = Not String.IsNullOrEmpty(recordedName)
        If Not hasRecordedName AndAlso _verifiedOutputPath Is Nothing Then
            If UsesMegaAccount OrElse recordedName IsNot Nothing OrElse Not DescargaComenzada Then Return Nothing
            If EstadoDescarga <> Estado.Completado AndAlso EstadoDescarga <> Estado.Descomprimiendo AndAlso
               EstadoDescarga <> Estado.EsperandoVolumenes AndAlso EstadoDescarga <> Estado.ComprobandoMD5 AndAlso
               (DatosPartes Is Nothing OrElse Not DatosPartes.AllFinished) Then Return Nothing
        End If

        Try
            Dim candidate = CompletedOutputPath(If(hasRecordedName, recordedName,
                If(System.IO.Path.GetFileName(_verifiedOutputPath), NombreFichero)))
            If Not System.IO.File.Exists(candidate) Then Return Nothing
            OutputPreservedPath = candidate
            Using handle = OpenCompletedOutput(candidate)
                Dim identity = ReadCompletedOutputIdentity(handle)
                If identity Is Nothing Then Return Nothing
                If _verifiedOutputPath IsNot Nothing Then
                    If Not String.Equals(candidate, _verifiedOutputPath, StringComparison.OrdinalIgnoreCase) OrElse
                       identity <> _verifiedOutputIdentity Then Return Nothing
                Else
                    ' Older queues stored only a name. Recover ownership with the public link's MetaMAC.
                    If MegaDriveNodeHandle.HasValue OrElse New System.IO.FileInfo(candidate).Length <> TamanoBytes Then Return Nothing
                    Dim key As String = Me.FileKey
                    If key.Contains("=###n=") Then key = key.Substring(0, key.IndexOf("=###n="))
                    If Criptografia.base64urldecodeBytes(key).Length = 32 Then
                        If Not Criptografia.VerifyMegaMetaMac(candidate, key) Then Return Nothing
                    Else
                        If hasRecordedName Then Return Nothing
                        If Not ConfirmUnverifiedOutputDeletion Then
                            _outputConfirmationIdentity = identity
                            OutputNeedsConfirmation = True
                            OutputConfirmationPath = candidate
                            Return Nothing
                        End If
                        If _outputConfirmationIdentity IsNot Nothing AndAlso _outputConfirmationIdentity <> identity Then Return Nothing
                    End If
                    _verifiedOutputIdentity = identity
                    _verifiedOutputPath = candidate
                End If
            End Using
            completedFileName = System.IO.Path.GetFileName(candidate)
            OutputPreservedPath = Nothing
            Return candidate
        Catch ex As Exception
            Log.WriteWarning("Keeping unverified output for " & Me.FileID & ": " & Log.SafeException(ex))
            Return Nothing
        End Try
    End Function

    ''' <summary>B3: 界面在执行删除前,先在后台线程预热归属判定(可能整文件读),
    ''' 校验结果写入 completedFileName 缓存,随后 UI 线程的删除就是 O(1)。</summary>
    Public Sub PrepareOutputOwnership()
        Try
            GetCompletedFileForDeletion()
        Catch ex As Exception
            Log.WriteWarning("Output ownership precheck failed for " & Me.FileID & ": " & Log.SafeException(ex))
        End Try
    End Sub

    Public Sub RecordVerifiedOutput(ByVal path As String)
        If String.IsNullOrEmpty(path) Then Return
        Try
            Dim full = System.IO.Path.GetFullPath(path)
            Using handle = OpenCompletedOutput(full)
                _verifiedOutputIdentity = ReadCompletedOutputIdentity(handle)
                _verifiedOutputPath = If(_verifiedOutputIdentity Is Nothing, Nothing, full)
            End Using
        Catch ex As Exception
            _verifiedOutputPath = Nothing
            _verifiedOutputIdentity = Nothing
            Log.WriteWarning("Could not record verified output: " & Log.SafeException(ex))
        End Try
    End Sub

    <StructLayout(LayoutKind.Sequential)>
    Private Structure CompletedOutputInfo
        Public Attributes As IO.FileAttributes
        Public CreationTime As ComTypes.FILETIME
        Public LastAccessTime As ComTypes.FILETIME
        Public LastWriteTime As ComTypes.FILETIME
        Public VolumeSerial As UInteger
        Public SizeHigh As UInteger
        Public SizeLow As UInteger
        Public LinkCount As UInteger
        Public IndexHigh As UInteger
        Public IndexLow As UInteger
    End Structure

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Shared Function CreateFile(path As String, access As UInteger, share As IO.FileShare, security As IntPtr,
                                       mode As IO.FileMode, flags As UInteger, template As IntPtr) As SafeFileHandle
    End Function

    <DllImport("kernel32.dll")>
    Private Shared Function GetFileInformationByHandle(handle As SafeFileHandle, ByRef info As CompletedOutputInfo) As Boolean
    End Function

    <DllImport("kernel32.dll", SetLastError:=True)>
    Private Shared Function SetFileInformationByHandle(handle As SafeFileHandle, infoClass As Integer, ByRef deleteFile As Byte, size As UInteger) As Boolean
    End Function

    Private Shared Function OpenCompletedOutput(path As String, Optional forDeletion As Boolean = False) As SafeFileHandle
        Const ReadAttributes As UInteger = &H80UI
        Const DeleteAccess As UInteger = &H10000UI
        Const OpenReparsePoint As UInteger = &H200000UI
        Dim access = ReadAttributes Or If(forDeletion, DeleteAccess, 0UI)
        Return CreateFile(PathGuard.ArchiveIoPath(path), access, IO.FileShare.ReadWrite, IntPtr.Zero,
                          IO.FileMode.Open, OpenReparsePoint, IntPtr.Zero)
    End Function

    Private Shared Function ReadCompletedOutputIdentity(handle As SafeFileHandle) As String
        Dim info As CompletedOutputInfo
        If handle.IsInvalid OrElse Not GetFileInformationByHandle(handle, info) OrElse
           (info.Attributes And (IO.FileAttributes.Directory Or IO.FileAttributes.ReparsePoint)) <> 0 OrElse
           (info.IndexHigh = 0 AndAlso info.IndexLow = 0) Then Return Nothing
        Return $"{info.VolumeSerial:X8}:{info.IndexHigh:X8}{info.IndexLow:X8}:{info.CreationTime.dwHighDateTime:X8}{info.CreationTime.dwLowDateTime:X8}:{info.LastWriteTime.dwHighDateTime:X8}{info.LastWriteTime.dwLowDateTime:X8}:{info.SizeHigh:X8}{info.SizeLow:X8}"
    End Function
	
	Public Function ObtenerNombreSinExtension As String
		
		If Not String.IsNullOrEmpty(Me.NombreFichero) AndAlso Me.NombreFichero.Contains(".") Then
			Dim str As String = Me.NombreFichero.Substring(0, Me.NombreFichero.LastIndexOf("."))
			If str.LastIndexOf(".part") >= 0 AndAlso IsNumeric(str.Substring(str.LastIndexOf(".part") + 5)) Then
				' Ficheros .part01.rar, .part02.rar, etc
				str = str.Substring(0, str.LastIndexOf(".part"))
			End If
			Return str
		Else 
			Return Me.NombreFichero
		End If

	End Function
	
#Region "Downloader"

    Private accountDownload As CancellationTokenSource
    Private accountCancelTarget As Estado?
    Private discardPrivateCheckpointOnStop As Boolean

    Friend Function CanChangeDownloadIdentity() As Boolean
        Return Not disposedValue AndAlso Not _Actualizando AndAlso accountDownload Is Nothing AndAlso bgArranque Is Nothing AndAlso
            (Downloader Is Nothing OrElse Downloader.CanStart) AndAlso
            (EstadoDescarga = Estado.EnCola OrElse EstadoDescarga = Estado.Pausado OrElse EstadoDescarga = Estado.Erroneo) AndAlso
            String.IsNullOrEmpty(completedFileName)
    End Function

    ' The caller holds the downloader lock across the selected tasks.
    Friend Sub ChangeDownloadIdentity(email As String)
        If String.Equals(MegaAccountEmail, email, StringComparison.OrdinalIgnoreCase) AndAlso MegaAccountTransferEmail = "" Then Return
        ResetearDescarga(preserveProgress:=True)
        Dim changeBackend As Boolean = UsesMegaAccount <> (email <> "")
        MegaAccountEmail = email
        MegaAccountTransferEmail = ""
        If changeBackend Then
            DescargaProcesada = False
            If UsesMegaAccount Then
                ' ResetearDescarga already captured the anonymous checkpoint.
                DetachDownloader()
                NumeroConexionesAbiertas = 0
                ResetMegaAccountProgress()
            Else
                ThrottledStreamController.GetController.SetMaxSpeed(FileID, CLng(LimiteVelocidad) * 1024L)
            End If
        End If
        If EstadoDescarga = Estado.Erroneo OrElse (changeBackend AndAlso EstadoDescarga = Estado.Pausado) Then EstadoDescarga = Estado.EnCola
    End Sub

    Private Function ReadMegaAccountInfo(email As String, ByRef name As String, ByRef size As Long) As Integer
        Dim link As String = If(MegaDriveNodeHandle.HasValue, Nothing, MegaAccountDownloadLink)
        If link Is Nothing AndAlso Not MegaDriveNodeHandle.HasValue Then Return -2
        Dim code As Integer = MegaAccountService.Current.Inspect(email, link, name, size, MegaDriveNodeHandle)
        Return If(code = 0 AndAlso (String.IsNullOrEmpty(name) OrElse size < 0), -2, code)
    End Function

    Friend Sub RecordMegaAccountTransfer(email As String)
        MegaAccountTransferEmail = If(String.Equals(email, MegaAccountEmail, StringComparison.OrdinalIgnoreCase), "", email)
    End Sub

    Friend Function HasAvailableMegaAccountForRetry(allowUnknownDelay As Boolean) As Boolean
        Dim service = MegaAccountService.Current
        Dim email = EffectiveMegaAccountEmail
        Dim status = service.GetStatus(email)
        If status.SignedIn AndAlso Not status.Connecting AndAlso Not status.QuotaReached Then Return True
        If AccountIsBound OrElse String.IsNullOrEmpty(MegaAccountTransferEmail) Then Return False

        Dim nextEmail = service.NextTransferAccount(email, New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {email}, allowUnknownDelay)
        If nextEmail = "" Then Return False
        RecordMegaAccountTransfer(nextEmail)
        Return True
    End Function

    Private Sub ApplyMegaAccountInfo(name As String, size As Long)
        If String.IsNullOrEmpty(completedFileName) Then NombreFichero = PathGuard.SanitizeFileName(name, "file")
        TamanoBytes = size
        DescargaProcesada = True
    End Sub

    Private Sub VerifyMegaAccountFile(ByRef errorResult As Conexion.TipoError, ct As CancellationToken)
        Try
            ct.ThrowIfCancellationRequested()
            Dim name As String = Nothing
            Dim size As Long
            Dim email As String = EffectiveMegaAccountEmail
            Dim tried As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim code As Integer
            Do
                ct.ThrowIfCancellationRequested()
                tried.Add(email)
                code = ReadMegaAccountInfo(email, name, size)
                If code <> MegaAccountService.OverQuota OrElse AccountIsBound Then Exit Do
                Dim nextEmail = MegaAccountService.Current.NextTransferAccount(email, tried)
                If nextEmail = "" Then Exit Do
                email = nextEmail
            Loop
            ct.ThrowIfCancellationRequested()
            SyncLock Mutex.FicheroDownloader
                If disposedValue Then Return
                If Not MegaDriveNodeHandle.HasValue Then RecordMegaAccountTransfer(email)
                If code = 0 Then
                    ApplyMegaAccountInfo(name, size)
                Else
                    errorResult = Conexion.TipoError.Otros
                    SetMegaAccountError(code)
                End If
            End SyncLock
        Catch ex As Exception When Not TypeOf ex Is OperationCanceledException
            Log.WriteWarning("MEGA account metadata failed: " & Log.SafeException(ex))
            SyncLock Mutex.FicheroDownloader
                If disposedValue Then Return
                errorResult = Conexion.TipoError.Otros
                SetMegaAccountLocalError()
            End SyncLock
        End Try
    End Sub

    Private Sub StartMegaAccountDownload()
        If Not HasRecordedMegaAccountOutput AndAlso (IsMegaAccountConnecting OrElse IsWaitingForFixedAccount) Then Return
        SyncLock Mutex.FicheroDownloader
            If disposedValue OrElse _Actualizando OrElse accountDownload IsNot Nothing OrElse
               (EstadoDescarga <> Estado.EnCola AndAlso EstadoDescarga <> Estado.Pausado) Then Return
            Dim source As New CancellationTokenSource()
            accountDownload = source
            accountCancelTarget = Nothing
            Interlocked.Exchange(_cancellationNotified, 0)
            EstadoDescarga = Estado.CreandoLocal
            DescargaComenzada = True
            If Not MegaDriveNodeHandle.HasValue AndAlso Not HasRecordedMegaAccountOutput Then ResetMegaAccountProgress()
            MegaDriveWaitingForQuota = False
            FailedByQuota = False
            NumeroConexionesAbiertas = 1
            System.Threading.Tasks.Task.Run(Sub() RunMegaAccountDownload(source))
        End SyncLock
    End Sub

    Private Sub RunMegaAccountDownload(source As CancellationTokenSource)
        Dim token As CancellationToken = source.Token
        Dim staging As String = Nothing
        Dim output As String = Nothing
        Dim cloudName As String = Nothing
        Dim code As Integer = 0
        Dim localFailure As Boolean = False
        Dim privateNode As Boolean = MegaDriveNodeHandle.HasValue
        Try
            token.ThrowIfCancellationRequested()
            SyncLock Mutex.FicheroDownloader
                If accountCancelTarget.HasValue Then Return
                If HasRecordedMegaAccountOutput Then
                    Dim candidate As New System.IO.FileInfo(CompletedOutputPath(completedFileName))
                    If candidate.Exists AndAlso candidate.Length = TamanoBytes AndAlso RecordedOutputIsVerified(candidate.FullName) Then
                        output = candidate.FullName
                        NombreFichero = completedFileName
                        BytesDescargados = TamanoBytes
                        Porcentaje = 100D
                    Else
                        completedFileName = ""
                    End If
                End If
            End SyncLock
            If output Is Nothing Then
                If privateNode Then
                    code = DownloadPrivateMegaFile(token, staging, cloudName)
                Else
                    code = DownloadPublicMegaAccountFile(token, staging)
                End If
                If code <> 0 Then Return
                token.ThrowIfCancellationRequested()
                If New System.IO.FileInfo(staging).Length <> TamanoBytes Then Throw New System.IO.IOException("Unexpected MEGA SDK output size.")
                ' A folder link resolves a node handle, which can refer to a newer version by transfer time.
                If Not String.IsNullOrEmpty(PublicFolderAccountLink) AndAlso Not Criptografia.VerifyMegaMetaMac(staging, FileKey) Then
                    code = -14
                    Return
                End If
                token.ThrowIfCancellationRequested()
                SyncLock Mutex.FicheroDownloader
                    If accountCancelTarget.HasValue Then Return
                    output = DeliverMegaAccountFile(staging)
                    completedFileName = System.IO.Path.GetFileName(output)
                    NombreFichero = completedFileName
                    RecordVerifiedOutput(output)
                    BytesDescargados = TamanoBytes
                    Porcentaje = 100D
                End SyncLock
                If privateNode Then MegaAccountService.Current.RecordDriveDelivery(MegaAccountEmail, MegaDriveNodeHandle.Value, cloudName, output, MegaDriveNodeModified)
            End If
            downloader_Completed(Nothing, EventArgs.Empty)
        Catch ex As OperationCanceledException
            code = -13
        Catch ex As Exception
            localFailure = True
            Log.WriteWarning("MEGA account download failed: " & Log.SafeException(ex))
        Finally
            If staging IsNot Nothing Then
                Try
                    If Not privateNode Then
                        System.IO.File.Delete(staging)
                    ElseIf output IsNot Nothing Then
                        DeletePrivateMegaCheckpoint(staging)
                    End If
                Catch ex As Exception
                    Log.WriteWarning("MEGA account staging cleanup failed: " & Log.SafeException(ex))
                End Try
            End If
            Dim notify As Boolean
            SyncLock Mutex.FicheroDownloader
                NumeroConexionesAbiertas = 0
                VelocidadKBs = 0D
                If privateNode Then TiempoEstimadoDescarga = ""
                notify = accountCancelTarget.GetValueOrDefault(Estado.Pausado) = Estado.EnCola
                If output Is Nothing Then
                    If Not privateNode OrElse discardPrivateCheckpointOnStop Then ResetMegaAccountProgress()
                    If accountCancelTarget.HasValue Then
                        EstadoDescarga = accountCancelTarget.Value
                    ElseIf localFailure Then
                        SetMegaAccountLocalError()
                    ElseIf AccountIsBound AndAlso code = MegaAccountService.OverQuota AndAlso
                        MegaAccountService.Current.GetStatus(MegaAccountEmail).QuotaReached Then
                        MegaDriveWaitingForQuota = True
                        FailedByQuota = True
                        EstadoDescarga = Estado.EnCola
                    Else
                        SetMegaAccountError(code)
                    End If
                End If
                If discardPrivateCheckpointOnStop Then
                    TryDeletePrivateMegaCheckpoint()
                    discardPrivateCheckpointOnStop = False
                End If
                accountDownload = Nothing
                accountCancelTarget = Nothing
            End SyncLock
            source.Dispose()
            If notify Then NotifyCancellationComplete()
        End Try
    End Sub

    Private Function DownloadPublicMegaAccountFile(token As CancellationToken, ByRef staging As String) As Integer
        Dim link As String = MegaAccountDownloadLink
        If link Is Nothing Then Return -2
        Dim service = MegaAccountService.Current
        Dim email As String = EffectiveMegaAccountEmail
        Dim tried As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        System.IO.Directory.CreateDirectory(RutaLocal)
        Do
            token.ThrowIfCancellationRequested()
            tried.Add(email)
            SyncLock Mutex.FicheroDownloader
                RecordMegaAccountTransfer(email)
                ResetMegaAccountProgress()
            End SyncLock
            Dim code As Integer = 0
            If Not DescargaProcesada Then
                Dim name As String = Nothing
                Dim size As Long
                code = ReadMegaAccountInfo(email, name, size)
                If code = 0 Then
                    SyncLock Mutex.FicheroDownloader
                        ApplyMegaAccountInfo(name, size)
                    End SyncLock
                End If
            End If
            If code = 0 Then
                staging = PathGuard.GetSafePathUnderRoot(RutaLocal, ".mega-sdk-" & Guid.NewGuid().ToString("N") & ".tmp", allowRoot:=False)
                token.ThrowIfCancellationRequested()
                EstadoDescarga = Estado.Descargando
                code = service.Download(email, link, staging, AddressOf UpdateMegaAccountProgress, token)
            End If
            If code <> MegaAccountService.OverQuota OrElse AccountIsBound Then Return code
            token.ThrowIfCancellationRequested()
            Dim nextEmail As String = service.NextTransferAccount(email, tried)
            If nextEmail = "" Then Return code
            If staging IsNot Nothing Then
                System.IO.File.Delete(staging)
                staging = Nothing
            End If
            email = nextEmail
        Loop
    End Function

    Private Function DownloadPrivateMegaFile(token As CancellationToken, ByRef staging As String, ByRef cloudName As String) As Integer
        Dim service = MegaAccountService.Current
        Dim email = EffectiveMegaAccountEmail
        Dim node = MegaDriveNodeHandle.Value
        Dim key As String = Nothing
        Dim size As Long
        Dim code = service.InspectPrivateDownload(email, node, cloudName, size, key)
        If code <> 0 Then Return code
        token.ThrowIfCancellationRequested()
        If String.IsNullOrEmpty(cloudName) OrElse size < 0 Then Return -2
        SyncLock Mutex.FicheroDownloader
            ApplyMegaAccountInfo(cloudName, size)
        End SyncLock

        System.IO.Directory.CreateDirectory(RutaLocal)
        staging = PrivateMegaStagingPath()
        Dim binding = Utils.SecretFingerprint(email.ToUpperInvariant() & vbLf & node.ToString(Globalization.CultureInfo.InvariantCulture) & vbLf &
                                             size.ToString(Globalization.CultureInfo.InvariantCulture) & vbLf & key)
        Using file = OpenPrivateMegaCheckpoint(staging, binding, size)
            Dim offset = file.Position
            UpdateMegaAccountProgress(offset, size, 0)
            token.ThrowIfCancellationRequested()
            EstadoDescarga = Estado.Descargando

            Dim buffer As Byte() = Nothing
            Dim lastFlush = offset
            Dim writeError As Exception = Nothing
            Dim append As MegaAccountNative.StreamData =
                Function(data, count, speed)
                    ' No managed exception can escape through the SDK callback.
                    Try
                        If token.IsCancellationRequested Then Return 0
                        If count <= 0 OrElse count > size - file.Position Then Throw New System.IO.IOException("Unexpected MEGA stream length.")
                        If buffer Is Nothing OrElse buffer.Length < count Then ReDim buffer(count - 1)
                        Runtime.InteropServices.Marshal.Copy(data, buffer, 0, count)
                        file.Write(buffer, 0, count)
                        If file.Position - lastFlush >= 8L * 1024L * 1024L Then
                            file.Flush(flushToDisk:=True)
                            lastFlush = file.Position
                        End If
                        UpdateMegaAccountProgress(file.Position, size, speed)
                        Return 1
                    Catch ex As Exception
                        writeError = ex
                        Return 0
                    End Try
                End Function
            code = service.StreamPrivateDownload(email, node, key, size, offset, append, token)
            file.Flush(flushToDisk:=True)
            SyncLock Mutex.FicheroDownloader
                ' Pause can race the last write callback. Report the flushed length,
                ' even when normal progress callbacks are already suppressed.
                SetMegaAccountProgress(file.Length, size, 0)
            End SyncLock
            If writeError IsNot Nothing Then Throw New System.IO.IOException("Could not write the MEGA checkpoint.", writeError)
            If code <> 0 Then Return code
            token.ThrowIfCancellationRequested()
            If file.Length <> size Then Throw New System.IO.IOException("Incomplete MEGA streaming output.")
        End Using

        ' Streaming decrypts but does not validate the entire file. This includes the
        ' previously saved prefix, even if no new network bytes were needed this time.
        token.ThrowIfCancellationRequested()
        If Not Criptografia.VerifyMegaMetaMac(staging, key) Then
            DeletePrivateMegaCheckpoint(staging)
            SyncLock Mutex.FicheroDownloader
                SetMegaAccountProgress(0, size, 0)
            End SyncLock
            Throw New System.IO.IOException("MEGA private file failed MetaMAC verification.")
        End If
        Return 0
    End Function

    Private Function PrivateMegaStagingPath() As String
        Dim taskFile = FileDownloader.ValidatePartialFileName(PartialFileName)
        Return PathGuard.GetSafePathUnderRoot(RutaLocal, System.IO.Path.GetFileNameWithoutExtension(taskFile) & ".mega.part", allowRoot:=False)
    End Function

    Private Function PrivateMegaOwnerPrefix() As String
        Dim source = Utils.SecretFingerprint(EffectiveMegaAccountEmail.ToUpperInvariant() & vbLf &
                                             MegaDriveNodeHandle.Value.ToString(Globalization.CultureInfo.InvariantCulture))
        Return "MegaDownloader private partial v1 " & PartialFileName & " " & source & " "
    End Function

    Private Shared Function PrivateMegaFileExists(path As String) As Boolean
        Try
            Dim attributes = System.IO.File.GetAttributes(path)
            If (attributes And (System.IO.FileAttributes.Directory Or System.IO.FileAttributes.ReparsePoint)) <> 0 Then
                Throw New System.IO.IOException("Invalid MEGA checkpoint file type.")
            End If
            Return True
        Catch ex As System.IO.FileNotFoundException
            Return False
        Catch ex As System.IO.DirectoryNotFoundException
            Return False
        End Try
    End Function

    Private Function ReadPrivateMegaBinding(staging As String) As String
        Dim marker = staging & ".owner"
        If Not PrivateMegaFileExists(marker) Then Return Nothing
        Dim prefix = PrivateMegaOwnerPrefix()
        Using file = System.IO.File.Open(marker, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read)
            If file.Length <> prefix.Length + 44 Then Return Nothing
            Using reader As New System.IO.StreamReader(file, System.Text.Encoding.ASCII)
                Dim text = reader.ReadToEnd()
                If text.StartsWith(prefix, StringComparison.Ordinal) AndAlso text.Length = prefix.Length + 44 Then Return text.Substring(prefix.Length)
            End Using
        End Using
        Return Nothing
    End Function

    Private Function OpenPrivateMegaCheckpoint(staging As String, binding As String, size As Long) As System.IO.FileStream
        Dim stored = ReadPrivateMegaBinding(staging)
        If stored IsNot Nothing AndAlso Not String.Equals(stored, binding, StringComparison.Ordinal) Then
            DeletePrivateMegaCheckpoint(staging)
            stored = Nothing
        End If
        Dim exists = PrivateMegaFileExists(staging)
        If stored Is Nothing Then
            If exists Then Throw New System.IO.IOException("MEGA checkpoint has no task ownership marker.")
            DeleteIncompletePrivateMegaMarker(staging)
            Dim owner = staging & ".owner"
            Dim temp = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(staging), ".mega-owner-" & Guid.NewGuid().ToString("N") & ".tmp")
            Try
                Using marker = System.IO.File.Open(temp, System.IO.FileMode.CreateNew, System.IO.FileAccess.Write, System.IO.FileShare.None)
                    Dim bytes = System.Text.Encoding.ASCII.GetBytes(PrivateMegaOwnerPrefix() & binding)
                    marker.Write(bytes, 0, bytes.Length)
                    marker.Flush(flushToDisk:=True)
                End Using
                System.IO.File.Move(temp, owner)
            Finally
                If System.IO.File.Exists(temp) Then System.IO.File.Delete(temp)
            End Try
        End If
        Dim file = System.IO.File.Open(staging, If(exists, System.IO.FileMode.Open, System.IO.FileMode.CreateNew),
                                      System.IO.FileAccess.Write, System.IO.FileShare.Read)
        Try
            ' The part is never preallocated. For an incomplete file, start at an AES
            ' block boundary, replaying at most the last 15 bytes on the next range read.
            Dim offset = file.Length
            If offset > size Then offset = 0
            If offset < size Then offset -= offset Mod 16L
            If offset <> file.Length Then file.SetLength(offset)
            file.Position = offset
            Return file
        Catch
            file.Dispose()
            Throw
        End Try
    End Function

    Private Sub RestorePrivateMegaProgress()
        ResetMegaAccountProgress()
        If String.IsNullOrWhiteSpace(RutaLocal) Then Return
        Try
            Dim staging = PrivateMegaStagingPath()
            If ReadPrivateMegaBinding(staging) Is Nothing OrElse Not PrivateMegaFileExists(staging) Then Return
            Dim length = New System.IO.FileInfo(staging).Length
            If length <= TamanoBytes Then UpdateMegaAccountProgress(length, TamanoBytes, 0)
        Catch ex As Exception
            Log.WriteWarning("Could not recover MEGA private checkpoint progress: " & Log.SafeException(ex))
        End Try
    End Sub

    ' Older versions created the owner file before opening the partial. A torn
    ' marker can be reclaimed if the partial was never created and the prefix matches.
    Private Sub DeleteIncompletePrivateMegaMarker(staging As String)
        Dim owner = staging & ".owner"
        If Not PrivateMegaFileExists(owner) Then Return
        Dim prefix = PrivateMegaOwnerPrefix()
        Using file = System.IO.File.Open(owner, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read)
            If file.Length >= prefix.Length + 44 Then Return
            Using reader As New System.IO.StreamReader(file, System.Text.Encoding.ASCII, detectEncodingFromByteOrderMarks:=False)
                Dim text = reader.ReadToEnd()
                If Not prefix.StartsWith(text, StringComparison.Ordinal) AndAlso Not text.StartsWith(prefix, StringComparison.Ordinal) Then Return
            End Using
        End Using
        System.IO.File.Delete(owner)
    End Sub

    Private Sub DeletePrivateMegaCheckpoint(staging As String)
        If ReadPrivateMegaBinding(staging) Is Nothing Then
            If Not PrivateMegaFileExists(staging) Then DeleteIncompletePrivateMegaMarker(staging)
            Return
        End If
        If PrivateMegaFileExists(staging) Then System.IO.File.Delete(staging)
        System.IO.File.Delete(staging & ".owner")
    End Sub

    Private Sub TryDeletePrivateMegaCheckpoint()
        If String.IsNullOrEmpty(PartialFileName) OrElse String.IsNullOrWhiteSpace(RutaLocal) Then Return
        Try
            DeletePrivateMegaCheckpoint(PrivateMegaStagingPath())
        Catch ex As Exception
            Log.WriteWarning("Could not delete MEGA private checkpoint: " & Log.SafeException(ex))
        End Try
    End Sub

    ' Task removal and full reset discard owned staging; ordinary pause/stop/Dispose do not.
    Friend Sub DiscardPrivateMegaCheckpoint()
        If Not MegaDriveNodeHandle.HasValue Then Return
        SyncLock Mutex.FicheroDownloader
            MegaDriveWaitingForQuota = False
            If accountDownload Is Nothing Then
                TryDeletePrivateMegaCheckpoint()
            Else
                discardPrivateCheckpointOnStop = True
                CancelMegaAccountDownload(Estado.EnCola)
            End If
        End SyncLock
    End Sub

    Private Sub UpdateMegaAccountProgress(received As Long, total As Long, speed As Long)
        SyncLock Mutex.FicheroDownloader
            If accountCancelTarget.HasValue Then Return
            SetMegaAccountProgress(received, total, speed)
        End SyncLock
    End Sub

    Private Sub SetMegaAccountProgress(received As Long, total As Long, speed As Long)
        BytesDescargados = Math.Max(0L, Math.Min(received, total))
        Porcentaje = If(total > 0, CDec(BytesDescargados) * 100D / total, 0D)
        VelocidadKBs = CDec(Math.Max(0L, speed)) / 1024D
    End Sub

    Friend Shared Function MegaAccountCollisionLeaf(leaf As String, suffix As Integer) As String
        Dim dot As Integer = leaf.LastIndexOf("."c)
        Dim ext As String = If(dot > 0, leaf.Substring(dot), "")
        Dim stem As String = If(dot > 0, leaf.Substring(0, dot), leaf)
        Dim tail As String = " (" & suffix.ToString(Globalization.CultureInfo.InvariantCulture) & ")" & ext
        Dim keep As Integer = 240 - tail.Length
        Return If(keep < 1, Nothing, stem.Substring(0, Math.Min(stem.Length, keep)) & tail)
    End Function

    Private Function DeliverMegaAccountFile(staging As String) As String
        Dim leaf As String = PathGuard.SanitizeFileName(NombreFichero, "file")
        Dim candidate As String = CompletedOutputPath(leaf)
        Dim suffix As Integer = 1
        Do
            If Not String.Equals(candidate, staging, StringComparison.OrdinalIgnoreCase) AndAlso Not System.IO.Directory.Exists(candidate) Then
                Try
                    ' File.Move never replaces an existing file, including one just delivered by the anonymous engine.
                    System.IO.File.Move(staging, candidate)
                    Return candidate
                Catch ex As System.IO.IOException When System.IO.File.Exists(candidate) OrElse System.IO.Directory.Exists(candidate)
                End Try
            End If
            suffix += 1
            candidate = CompletedOutputPath(If(MegaAccountCollisionLeaf(leaf, suffix), Guid.NewGuid().ToString("N")))
        Loop
    End Function

    Private Sub ResetMegaAccountProgress()
        BytesDescargados = 0
        Porcentaje = 0D
        VelocidadKBs = 0D
        TiempoEstimadoDescarga = ""
    End Sub

    Private Sub SetMegaAccountError(code As Integer)
        Dim message As String = MegaAccountService.ErrorText(code, connecting:=True)
        If MegaDriveNodeHandle.HasValue Then
            If code = -9 OrElse code = -11 OrElse code = -14 OrElse code = -16 Then message = Language.GetText("MegaDrive_FileUnavailable")
            If code = MegaAccountService.BackendMissing Then message = Language.GetText("MegaDrive_BackendMissing")
        End If
        EstablecerError(message, IsPermanentMegaAccountError(code), code = MegaAccountService.OverQuota, code)
    End Sub

    Private Sub SetMegaAccountLocalError()
        EstablecerError(Language.GetText("MegaAccount_LocalFileError"), False, False)
    End Sub

    Private Sub CancelMegaAccountDownload(target As Estado, Optional disposing As Boolean = False)
        Dim notify As Boolean = False
        SyncLock Mutex.FicheroDownloader
            If disposing Then disposedValue = True
            If accountDownload IsNot Nothing Then
                If target = Estado.EnCola OrElse Not accountCancelTarget.HasValue Then accountCancelTarget = target
                ' The SDK polls the token; staging cleanup and cancellation notification happen on its worker.
                accountDownload.Cancel()
            ElseIf Not disposing AndAlso target = Estado.EnCola Then
                EstadoDescarga = Estado.EnCola
                notify = True
            End If
        End SyncLock
        If notify Then NotifyCancellationComplete()
    End Sub
	
	Private Class DownloadWorker
		Inherits BackgroundWorker
		
		
		Public Sub New(ByRef Configuration As Configuracion, NumeroConexionesDisponibles As Integer)
			Me.NumConexionesDisponibles = NumeroConexionesDisponibles
			Me.Config = Configuration
		End Sub
		Public Config As Configuracion
		Public NumConexionesDisponibles As Integer
	End Class
	
	' Usamos un worker para iniciar la descarga en segundo plano, ya que es necesario llamar a ActualizarInformacionFichero pero esta función
	' puede tardar mucho y así no bloqueamos el UI
	Private WithEvents bgArranque As DownloadWorker
	' B1-④:验证阶段取消标志。bgArranque.WorkerSupportsCancellation=False,Stop/Dispose
	' 拦不住 threadpool 上的验证;无此标志时 Stop 后 DoWork 照样 New FileDownloader+Start() 复活。
	' Boolean 读写原子,Stop 还有 5s 轮询,可见性足够,无需加锁。
	Private _StartupCancelled As Boolean = False
	Private Sub bgArranque_DoWork(sender As Object, e As System.ComponentModel.DoWorkEventArgs) Handles bgArranque.DoWork
		Try
			
			
			Dim worker As DownloadWorker = CType(sender, DownloadWorker)
            CaptureDownloaderProgress()
			
			Dim ErrAct As Conexion.TipoError = Conexion.TipoError.SinErrores
			Me.ActualizarInformacionFichero(worker.Config, ErrAct, True)
			
			If ErrAct <> Conexion.TipoError.SinErrores Then
				' La función ActualizarInformacionFichero ya ha actualizado el estado de la descarga, no hacemos nada
				Exit Sub
			End If

			' B1-④:验证耗时(60s API 超时/大文件夹解密)期间用户已 Stop/关闭:直接退出,
			' 不得再建下载器(此前必复活)。
			If Me._StartupCancelled Then
				Log.WriteWarning("Startup cancelled during file info verification, not starting downloader for " & Me.FileID)
                Me.EstadoDescarga = Estado.EnCola
				Exit Sub
			End If

			Me.NumErroresChunk = 0
            ' B8: "清空 + 装配"必须在同一把锁下完成,后续全程使用局部引用 dl。
            ' downloader_Canceled 会在 Mutex.FicheroDownloader 内把 Me.Downloader 置 Nothing;
            ' 若上一轮 Canceled 恰好落在本轮 ActualizarInformacionFichero(最长 60s)之后、
            ' 装配之前,旧代码从 :478 起就会 NullReferenceException 并被引擎转成 Erroneo。
            Dim dl As FileDownloader = Nothing
            SyncLock Mutex.FicheroDownloader
                dl = Me.Downloader
                If dl Is Nothing Then
                    dl = New FileDownloader(True)
                    AddHandler dl.Resumed, AddressOf downloader_Started
                    AddHandler dl.Started, AddressOf downloader_Started
                    AddHandler dl.Paused, AddressOf downloader_Paused
                    AddHandler dl.CancelRequested, AddressOf downloader_CancelRequested
                    AddHandler dl.Canceled, AddressOf downloader_Canceled
                    AddHandler dl.Completed, AddressOf downloader_Completed
                    AddHandler dl.FileDownloadSucceeded, AddressOf downloader_FileDownloadSucceeded
                    AddHandler dl.FileDownloadFailed, AddressOf downloader_FileDownloadFailed
                    AddHandler dl.ChunkDownloadFailed, AddressOf downloader_ChunkDownloadFailed
                    AddHandler dl.FileRenamed, AddressOf downloader_FileRenamed
                    Me.Downloader = dl
                End If
            End SyncLock

            dl.setBufferAndPackageSize(worker.Config.TamanoBufferKB * 1024, worker.Config.TamanoPaqueteKB * 1024)

            'dl.PackageSize = worker.Config.TamanoPaqueteKB * 1024
            'dl.BufferSize = worker.Config.TamanoBufferKB * 1024
            dl.StopWatchCyclesAmount = 30
			dl.LocalDirectory = Me.RutaLocal
			dl.DeleteFilesAfterCancel = False
			dl.DeleteCompletedFilesAfterCancel = False
			dl.PartsPerFile = worker.Config.ConexionesPorFichero
			dl.NumConnections = If(worker.Config.ConexionesPorFichero < worker.NumConexionesDisponibles, worker.Config.ConexionesPorFichero, worker.NumConexionesDisponibles)
			dl.AddFileInfo(Me.FileID, Me.FileKey, Me.URLFichero, Me.DescargaNombre, Me.DatosPartes, Me.PartialFileName)
			Me.PartialFileName = dl.File.PartialFileName

			' B1-④:装配完成到 Start 之间的取消窗口同样要拦,否则建完即启动,前功尽弃。
			If Me._StartupCancelled Then
				Log.WriteWarning("Startup cancelled just before downloader start, disposing it for " & Me.FileID)
				Try
					dl.Dispose()
				Catch ex As Exception
					Log.WriteError("Error disposing cancelled startup downloader: " & Log.SafeException(ex))
				End Try
				' B8: 只清自己装配的实例,别把取消窗口里刚换上的新 downloader 抹掉。
				SyncLock Mutex.FicheroDownloader
					If Object.ReferenceEquals(Me.Downloader, dl) Then Me.Downloader = Nothing
				End SyncLock
                Me.EstadoDescarga = Estado.EnCola
				Exit Sub
			End If
			If dl.CanStart Then
				dl.Start()
			End If
		Catch ex As Exception
			Log.WriteError("Error on bgArranque_DoWork: " & Log.SafeException(ex))
			Me.EstablecerError("The download could not be started." & vbNewLine & _
				" * File code: " & Me.FileID & vbNewLine & _
				" * Internal info: " & Log.SafeException(ex))
		End Try
	End Sub
	Private Sub bgArranque_RunWorkerCompleted(sender As Object, e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bgArranque.RunWorkerCompleted
		If e.Error IsNot Nothing Then
			Log.WriteError("bgArranque completed with error: " & Log.SafeException(e.Error))
			If Me.EstadoDescarga <> Estado.Erroneo Then
				Me.EstablecerError("The download could not be started." & vbNewLine & _
					" * File code: " & Me.FileID & vbNewLine & _
					" * Internal info: " & Log.SafeException(e.Error))
			End If
		End If
        Dim worker As DownloadWorker = TryCast(sender, DownloadWorker)
        If worker IsNot Nothing Then worker.Dispose()
        If Object.ReferenceEquals(bgArranque, worker) Then bgArranque = Nothing
	End Sub
	
	
    Public Sub Start(ByRef Config As Configuracion, NumConexionesDisponibles As Integer)
        SyncLock Mutex.FicheroDownloader
            If UsesMegaAccount Then
                StartMegaAccountDownload()
                Return
            End If
            If disposedValue OrElse Estado.Erroneo = Me.DescargaEstado Then Return
            If bgArranque Is Nothing AndAlso (Downloader Is Nothing OrElse Downloader.CanStart) Then
                EstadoDescarga = Estado.CreandoLocal
                DescargaComenzada = True
                _StartupCancelled = False
                ' B7: 新一轮下载开始,允许后续取消再通知一次删除回调。
                Interlocked.Exchange(_cancellationNotified, 0)
                bgArranque = New DownloadWorker(Config, NumConexionesDisponibles)
                bgArranque.WorkerSupportsCancellation = False
                bgArranque.WorkerReportsProgress = False
                bgArranque.RunWorkerAsync()
            End If
        End SyncLock
    End Sub

    Private Sub CaptureDownloaderProgress()
        SyncLock Mutex.FicheroDownloader
            If Me.Downloader Is Nothing OrElse Me.Downloader.File Is Nothing Then Return
            Dim file As FileDownloader.FileInfo = Me.Downloader.File
            If file.DataPartInitialized AndAlso file.Size > 0 Then Me.DatosPartes = file.GetDataPart
            Me.PartialFileName = file.PartialFileName
        End SyncLock
    End Sub
	
	Public Sub [Resume]()
        If disposedValue Then Return
        If UsesMegaAccount Then
            StartMegaAccountDownload()
            Return
        End If
		If Me.Downloader IsNot Nothing AndAlso Me.Downloader.CanResume Then
            ThrottledStreamController.GetController.Continuar(Me.FileID)
			Me.Downloader.Resume()
		End If
	End Sub
	
	Public Sub Pause()
        If disposedValue Then Return
        If UsesMegaAccount Then
            CancelMegaAccountDownload(Estado.Pausado)
            Return
        End If
		If Me.Downloader IsNot Nothing AndAlso Me.Downloader.CanPause Then
			Me.Downloader.Pause()
            ' 唤醒可能仍在限速睡眠中的读线程，让暂停立刻生效（Resume 时由 Continuar 复位）。
            If Not String.IsNullOrEmpty(Me.FileID) Then ThrottledStreamController.GetController.Abortar(Me.FileID)
		End If
	End Sub
	
	Public Sub [Stop]()
        If disposedValue Then Return
        If UsesMegaAccount Then
            Interlocked.Exchange(_cancellationNotified, 0)
            CancelMegaAccountDownload(Estado.EnCola)
            Return
        End If
		' B1-④:先置验证取消标志,再等。bgArranque 不可 CancelAsync,只能靠标志自停。
		Me._StartupCancelled = True
		' B7: 每次显式 Stop 都开启一个新的通知周期。同一次取消里随后到达的
		' downloader_Canceled 会被门闩挡住,但下一次 Stop(例如删除任务)仍能通知到。
		System.Threading.Interlocked.Exchange(_cancellationNotified, 0)
		Dim CiclosMax As Integer = 100 ' 100*50 = 5 segundos
		Dim Ciclos As Integer = 0
		While Me._Actualizando And Ciclos < CiclosMax
			System.Threading.Thread.Sleep(50)
			Ciclos += 1
		End While
		If Me.Downloader Is Nothing OrElse Me.Downloader.CanStart Then
            Me.EstadoDescarga = Estado.EnCola
			NotifyCancellationComplete()
		ElseIf Me.Downloader.CanStop Then
			Me.Downloader.Stop()
            If Not String.IsNullOrEmpty(Me.FileID) Then ThrottledStreamController.GetController.AbortReads(Me.FileID)
		End If
	End Sub

	''' <summary>Deliver at most one completion notification per cancellation cycle.</summary>
	Private Sub NotifyCancellationComplete()
		If System.Threading.Interlocked.Exchange(_cancellationNotified, 1) = 0 Then
			RaiseEvent CancellationComplete(Me, New EventArgs)
		End If
	End Sub
	
	Public Sub DescompresionFinalizada(Optional ByVal success As Boolean = True, Optional ByVal errorMessage As String = "")
		If Me.EstadoDescarga = Estado.Descomprimiendo OrElse Me.EstadoDescarga = Estado.EsperandoVolumenes Then
			If success Then
				Me.EstadoDescarga = Estado.Completado
			Else
				Dim detail As String = If(String.IsNullOrEmpty(errorMessage), "", vbNewLine & " * Reason: " & errorMessage)
				Me.EstablecerError("Automatic extraction failed or was cancelled." & vbNewLine & " * File code: " & Me.FileID & detail)
			End If
		End If
	End Sub

	''' <summary>分卷尚未到齐:解压控制器已登记等待并会自行重试。
	''' 这不是失败,也不能留在 Descomprimiendo(关闭/自动关机会误判)。</summary>
	Public Sub DescompresionDiferida()
		If Me.EstadoDescarga = Estado.Descomprimiendo OrElse Me.EstadoDescarga = Estado.EsperandoVolumenes Then
			Me.EstadoDescarga = Estado.EsperandoVolumenes
		End If
	End Sub

	
	
    Private Sub ExtractionStateChanged(deferred As Boolean, success As Boolean, message As String)
        If disposedValue Then Return
        If deferred Then
            DescompresionDiferida()
        Else
            DescompresionFinalizada(success, message)
        End If
    End Sub

    Friend Sub RemovePendingExtraction()
        DescompresorController.GetController.RemoveDownload(_extractionCode)
    End Sub

	Private Sub downloader_Started(ByVal sender As System.Object, ByVal e As System.EventArgs)
		If TypeOf sender Is FileDownloader AndAlso Not DirectCast(sender, FileDownloader).IsBusy Then Return
		Me.EstadoDescarga = Estado.Descargando
		Me.DescargaComenzada = True
	End Sub
	
	Private Sub downloader_Paused(ByVal sender As System.Object, ByVal e As System.EventArgs)
		Me.EstadoDescarga = Estado.Pausado
	End Sub
	
	Private Sub downloader_CancelRequested(ByVal sender As System.Object, ByVal e As System.EventArgs)
		Me.EstadoDescarga = Estado.Pausado
	End Sub
	
	''' <summary>下载器落盘终名回写(重名时为 "name (2).ext" 这类真实名)。
	''' 故意不取任何锁:事件在 FileDownloader.MutexFile 锁外同步触发,而
	''' ActualizarDatosDescarga 的锁序是反方向(FicheroDownloader -&gt; 下载器内部锁),
	''' 取锁即 AB-BA 死锁;字符串引用赋值原子,与其它 handler 直接赋值同规矩。</summary>
	Private Sub downloader_FileRenamed(ByVal sender As System.Object, ByVal e As FileRenamedEventArgs)
		Try
			If e Is Nothing OrElse String.IsNullOrEmpty(e.FileName) Then Return
            RecordVerifiedOutput(CompletedOutputPath(e.FileName))
            completedFileName = e.FileName
			If Not String.Equals(Me.NombreFichero, e.FileName, StringComparison.Ordinal) Then
				Log.WriteInfo("Final file name for " & Me.FileID & ": " & e.FileName)
				Me.NombreFichero = e.FileName
			End If
		Catch ex As Exception
			Log.WriteError("downloader_FileRenamed failed: " & Log.SafeException(ex))
		End Try
	End Sub
	
	Private Sub downloader_FileDownloadFailed(ByVal sender As System.Object, ByVal e As System.Exception)
		If Me.EstadoDescarga = Estado.Completado Then
			Log.WriteWarning("downloader_FileDownloadFailed: stale failure after success ignored for " & Me.FileID & ": " & Log.SafeException(e))
			Return
		End If
		Dim Mensaje As String = ""
		Try
			' Si es un webexception intentamos sacar lo que ha devuelto el servidor...
			If TypeOf (e) Is Net.WebException AndAlso CType(e, Net.WebException).Response IsNot Nothing Then
				Using Stream = CType(e, Net.WebException).Response.GetResponseStream()
					Using reader = New IO.StreamReader(Stream)
						Mensaje = reader.ReadToEnd()
					End Using
				End Using
			End If
		Catch ex As Exception
			Log.WriteError("downloader_FileDownloadFailed: could not read server error response: " & Log.SafeException(ex))
		End Try
		Dim esQuota As Boolean = (TypeOf e Is MegaQuotaExceededException) OrElse FileDownloader.ReportQuotaIfMatch(e)
		If esQuota Then
			Me.EstablecerError("MEGA transfer quota exceeded (EOVERQUOTA / HTTP 509)." & vbNewLine & _
				" * File code: " & Me.FileID & vbNewLine & _
				" * Server response: " & Mensaje & vbNewLine & _
				" * Internal info: " & e.ToString, False, True)
		ElseIf DownloadAdvice.IsIntegrityText(e.Message) Then
			Me.EstablecerError(DownloadAdvice.IntegrityAdvice() & vbNewLine & _
				" * File code: " & Me.FileID & vbNewLine & _
				" * Internal info: " & e.ToString, False, False)
		Else
			Me.EstablecerError("File download failed." & vbNewLine & _
				" * File code: " & Me.FileID & vbNewLine & _
				" * Error type: An error occurred while trying to download the file." & vbNewLine & _
				" * Server response: " & Mensaje & vbNewLine & _
				" * Internal info: " & e.ToString)
		End If
		Log.WriteError(Me.DescripcionError)
	End Sub
	
	Private Sub downloader_ChunkDownloadFailed(ByVal sender As System.Object, ByVal e As System.Exception)
		Dim Mensaje As String = ""
		Try
			' Si es un webexception intentamos sacar lo que ha devuelto el servidor...
			If TypeOf (e) Is Net.WebException AndAlso CType(e, Net.WebException).Response IsNot Nothing Then
				Using Stream = CType(e, Net.WebException).Response.GetResponseStream()
					Using reader = New IO.StreamReader(Stream)
						Mensaje = reader.ReadToEnd()
					End Using
				End Using
			End If
		Catch ex As Exception
			Log.WriteError("downloader_ChunkDownloadFailed: could not read server error response: " & Log.SafeException(ex))
		End Try
		Dim descError As String = "Chunk download failed. Reconnecting. " & vbNewLine & _
			" * File code: " & Me.FileID & vbNewLine & _
			" * Error type: An error occurred while trying to download the file." & vbNewLine & _
			" * Server response: " & Mensaje & vbNewLine & _
			" * Internal info: " & e.ToString
		Log.WriteError(descError)
		Me.UltimoErrorChunk = e
		'  No hacemos nada, dejamos que vuelva a reconectarse, excepto si ha habido demasiados errores
		' 终身计数器会把几小时里 31 次各自都自动重连成功的瞬时抖动判成"错误过多"而停掉任务。
		' 改为连续失败语义:距上次分块错误超过冷却窗口即视为已恢复,重新计数。
		Dim detenerPorErrores As Boolean = False
		SyncLock Me._errorChunkLock
			If Me.FechaUltimoErrorChunk.HasValue AndAlso
			   (Now - Me.FechaUltimoErrorChunk.Value).TotalSeconds > Fichero.CHUNK_ERROR_COOLDOWN_SECONDS Then
				Me.NumErroresChunk = 0
			End If
			Me.FechaUltimoErrorChunk = Now
			Me.NumErroresChunk += 1
			detenerPorErrores = Me.NumErroresChunk > Fichero.NUM_MAX_ERRORES_CHUNK
		End SyncLock
		' Stop 放在锁外:它会取别的锁,持锁调用有死锁风险。
		If detenerPorErrores Then
			Me.Stop()
		End If
	End Sub
	
	Private Sub downloader_FileDownloadSucceeded(ByVal sender As System.Object, ByVal e As System.EventArgs)
		' B6: EnsurePathUnderRoot 会抛 UnauthorizedAccessException,GetFullPath 会抛
		' ArgumentException。原实现整个方法无 Catch,而 RaiseEvent 侧也没有,异常一旦
		' 逸出就会连下面的"完成态赋值"一起跳过 —— 真正下载完成却状态错乱、成品归属丢失。
		' 与兄弟处理器 downloader_FileRenamed 保持一致,在处理器内兜住并只记录日志。
        Try
            Dim source As FileDownloader = TryCast(sender, FileDownloader)
            If source IsNot Nothing AndAlso Not String.IsNullOrEmpty(source.CompletedFilePath) Then
                PathGuard.EnsurePathUnderRoot(Me.RutaLocal, source.CompletedFilePath, allowRoot:=False)
                If Not String.Equals(_verifiedOutputPath, source.CompletedFilePath, StringComparison.OrdinalIgnoreCase) Then
                    RecordVerifiedOutput(source.CompletedFilePath)
                End If
                completedFileName = System.IO.Path.GetFileName(source.CompletedFilePath)
            End If
        Catch ex As Exception
            Log.WriteError("Completed output path could not be verified for " & Me.FileID & ": " & Log.SafeException(ex))
        End Try
		If Not Me.ExtraccionFicheroAutomatica AndAlso String.IsNullOrEmpty(Me.MD5) AndAlso
		   Me.EstadoDescarga <> Estado.Erroneo AndAlso
		   Me.EstadoDescarga <> Estado.Descomprimiendo AndAlso Me.EstadoDescarga <> Estado.EsperandoVolumenes AndAlso
		   Me.EstadoDescarga <> Estado.ComprobandoMD5 Then
			Me.EstadoDescarga = Estado.Completado
		End If
	End Sub

	Private Sub downloader_Completed(ByVal sender As System.Object, ByVal e As System.EventArgs)
		If TypeOf sender Is FileDownloader AndAlso String.IsNullOrEmpty(DirectCast(sender, FileDownloader).CompletedFilePath) Then Return
		If Me.EstadoDescarga <> Estado.Erroneo Then
			Log.WriteWarning("File " & Me.FileID & " downloaded.")
			If Me.EstadoDescarga = Estado.EsperandoVolumenes OrElse Me.EstadoDescarga = Estado.Descomprimiendo Then Return
			
			' Obsolete, MEGA doesn't check MD5
			If Not String.IsNullOrEmpty(Me.MD5) Then
				Log.WriteInfo("Verifying MD5...")
				Me.EstadoDescarga = Estado.ComprobandoMD5
				Dim Hash As String = ""
				Try
					Hash = MD5Utils.MD5CalcFile(PathGuard.GetSafeFilePathUnderRoot(Me.RutaLocal, Me.NombreFichero))
					If Hash.ToUpper = Me.MD5.ToUpper Then
						Log.WriteInfo("MD5 file " & Me.FileID & " verified.")
					Else
						Me.EstablecerError("File downloaded correctly (aparently), but the MD5 verification has failed." & vbNewLine & _
							"This mean that the file is corrupted. Try opening and if it fails, download it again. " & _
							"After few tries if it is still corrupted, it could mean that it is corrupted on the server." & vbNewLine & _
							" * File code: " & Me.FileID & vbNewLine & _
							" * Error type: Error verifying MD5" & vbNewLine & _
							" * Internal info: calculated MD5 [" & Hash & "]; expected MD5 [" & Me.MD5 & "]")
						Log.WriteInfo("File " & Me.FileID & " checked, MD5 does not match.")
					End If
				Catch ex As Exception
					Log.WriteError("Error verifying MD5: " & Log.SafeException(ex))
					Me.EstablecerError("MD5 verification threw an exception; file cannot be marked complete." & vbNewLine & _
						" * File code: " & Me.FileID & vbNewLine & _
						" * Internal info: " & Log.SafeException(ex))
				End Try
				
			End If
		End If
		
        If Me.EstadoDescarga <> Estado.Erroneo AndAlso Not String.IsNullOrEmpty(PublicFolderAccountLink) AndAlso
           Not String.IsNullOrEmpty(completedFileName) Then
            Try
                Dim identity = BatchLinkPreflight.Identity(FileID, FileKey)
                PublicFolderSubscriptions.History.RecordPublic(PublicFolderSubscriptions.DeliveryScope, PublicFolderListing.NodeId(FileID),
                    CompletedOutputPath(completedFileName), PublicFolderListing.VersionOf(identity, TamanoBytes))
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is System.IO.IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Log.WriteWarning("Could not record public folder download: " & Log.SafeException(ex))
            End Try
        End If

		If Me.EstadoDescarga <> Estado.Erroneo Then
			' Descomprimimos fichero
			' Crear directorio al descomprimir?? De momento ponemos siempre que sí...
            If Me.ExtraccionFicheroAutomatica Then
                Me.EstadoDescarga = Estado.Descomprimiendo
                Try
                    Dim archiveName As String = If(String.IsNullOrEmpty(completedFileName), Me.NombreFichero, completedFileName)
                    ' F4: resolve the true completed name (do not re-sanitize: a 240-cap
                    ' collision suffix would truncate to a non-existent path).
                    Dim archive As String = CompletedOutputPath(archiveName)
                    Dim controller As DescompresorController = DescompresorController.GetController
                    If Not controller.EnqueueArchive(_extractionCode, archive, True, Me.DescargaExtraccionPassword, AddressOf ExtractionStateChanged) Then
                        If controller.IsCancelling Then
                            ' 关机取消导致未能入队：标成待续传（重启归一化回 EnCola 重解压），
                            ' 不能标 Completado——那会让重启后的任务永远不再自动解压。
                            Me.EstadoDescarga = Estado.EsperandoVolumenes
                        Else
                            Me.EstadoDescarga = Estado.Completado
                        End If
                    End If
                Catch ex As Exception
                    Log.WriteError("Could not enqueue automatic extraction: " & Log.SafeException(ex))
                    Me.DescompresionFinalizada(False, ex.Message)
                End Try
            Else
                Me.EstadoDescarga = Estado.Completado
            End If
		End If
		
	End Sub
	
	
    Private Sub DetachDownloader()
        Dim previous = Me.Downloader
        If previous Is Nothing Then Return
        RemoveHandler previous.Resumed, AddressOf downloader_Started
        RemoveHandler previous.Started, AddressOf downloader_Started
        RemoveHandler previous.Paused, AddressOf downloader_Paused
        RemoveHandler previous.CancelRequested, AddressOf downloader_CancelRequested
        RemoveHandler previous.Canceled, AddressOf downloader_Canceled
        RemoveHandler previous.Completed, AddressOf downloader_Completed
        RemoveHandler previous.FileDownloadSucceeded, AddressOf downloader_FileDownloadSucceeded
        RemoveHandler previous.FileDownloadFailed, AddressOf downloader_FileDownloadFailed
        RemoveHandler previous.ChunkDownloadFailed, AddressOf downloader_ChunkDownloadFailed
        RemoveHandler previous.FileRenamed, AddressOf downloader_FileRenamed
        Me.Downloader = Nothing
        previous.Dispose()
    End Sub

	Private Sub downloader_Canceled(ByVal sender As System.Object, ByVal e As System.EventArgs)
		' B8: 上一轮取消的迟到事件不能把新一轮刚装配好的 downloader 清成 Nothing,
		' 也不能把正在进行的下载状态改回 EnCola。
		SyncLock Mutex.FicheroDownloader
			If Not Object.ReferenceEquals(Me.Downloader, sender) Then
				Log.WriteWarning("Ignored a late cancellation from a replaced downloader for " & Me.FileID)
				Return
			End If
			DetachDownloader()
		End SyncLock
		
		If Me.MarcadoParaBorrarFicheroLocal Then
			Me.BorrarFicheroLocal()
		End If
		
		If Me.NumErroresChunk > Fichero.NUM_MAX_ERRORES_CHUNK Then
			Dim lastIsQuota As Boolean = (TypeOf Me.UltimoErrorChunk Is MegaQuotaExceededException) OrElse IsQuotaErrorText(If(Me.UltimoErrorChunk Is Nothing, "", Me.UltimoErrorChunk.ToString))
			If lastIsQuota Then FileDownloader.ReportQuotaIfMatch(Me.UltimoErrorChunk)
			Dim descError As String = "Download stopped because there were too many connection errors (" & Me.NumErroresChunk & "). " & vbNewLine & _
				"Last error: " & vbNewLine & _
				" * File code: " & Me.FileID & vbNewLine & _
				" * Error type: Connection error." & vbNewLine & _
				" * Internal info: " & If(Me.UltimoErrorChunk Is Nothing, "(no error detail recorded)", Me.UltimoErrorChunk.ToString)
			Me.EstablecerError(descError, False, lastIsQuota)
			Log.WriteError(descError)
		Else
			' Publish the queueable state only after the old instance is detached
			' and disposed; a new startup must not reassemble that same instance.
			Me.EstadoDescarga = Estado.EnCola
		End If
		
		NotifyCancellationComplete()
	End Sub
	
	
	''' <summary>P0-4:非活跃文件每 tick 只需清掉瞬态速度/ETA，不再进全局锁。
	''' 但完成/后处理态必须把进度收尾到 100%：下载可能在两个 tick 之间完成，
	''' 最后一次活跃 tick 的百分比会停在中间值（实测 55%），状态却已经是 Completado。</summary>
	Friend Sub ClearTransientProgress()
		If VelocidadKBs <> 0D Then VelocidadKBs = 0D
		If Not String.IsNullOrEmpty(TiempoEstimadoDescarga) Then TiempoEstimadoDescarga = ""
		If EstadoDescarga = Estado.Completado OrElse EstadoDescarga = Estado.ComprobandoMD5 OrElse
		   EstadoDescarga = Estado.Descomprimiendo OrElse EstadoDescarga = Estado.EsperandoVolumenes Then
			If Porcentaje <> 100D OrElse BytesDescargados <> TamanoBytes Then
				SyncLock Mutex.FicheroDownloader
					If EstadoDescarga = Estado.Completado OrElse EstadoDescarga = Estado.ComprobandoMD5 OrElse
					   EstadoDescarga = Estado.Descomprimiendo OrElse EstadoDescarga = Estado.EsperandoVolumenes Then
						BytesDescargados = TamanoBytes
						Porcentaje = 100D
					End If
				End SyncLock
			End If
		End If
	End Sub

	Public Sub ActualizarDatosDescarga()
		' B2-⑥:100% 回补的完整流程(MD5 全文件读+解压入队)不得在 FicheroDownloader/
		' ListaDescargas 锁内同步执行,否则 GB 级文件撞线时冻结 UI/调度数秒~数分钟。
		' 这里只在锁内预定(置 ComprobandoMD5 防重复投递),锁外投线程池真正执行。
		Dim estadoParaEta As Estado
		Dim velocidadParaEta As Decimal
		Dim tamanoParaEta As Long
		Dim porcentajeParaEta As Decimal
		Dim needDeferredCompletion As Boolean = False
		SyncLock Mutex.FicheroDownloader
			If Not UsesMegaAccount AndAlso Me.Downloader IsNot Nothing Then
				
				Me.NumeroConexionesAbiertas = Me.Downloader.OpenConnections
				
				If Me.Downloader.File IsNot Nothing AndAlso Me.Downloader.File.Size > 0 Then
					Me.DatosPartes = Me.Downloader.File.GetDataPart
				End If
				
				Me.VelocidadKBs = CDec(Me.Downloader.DownloadSpeed / 1024)
				If Me.Downloader.CurrentFileSize > 0 Or Me.TamanoBytes = 0 Then
					' Si paramos y arrancamos de nuevo, CurrentFileSize tarda en inicializarse.
					Me.TamanoBytes = Me.Downloader.CurrentFileSize
				End If
				If Me.Downloader.CurrentFileProgress > 0 Or Me.BytesDescargados = 0 Then
					' Si paramos y arrancamos de nuevo, CurrentFileSize tarda en inicializarse.
					Me.BytesDescargados = Me.Downloader.CurrentFileProgress
					If Me.BytesDescargados > Me.TamanoBytes Then Me.BytesDescargados = Me.TamanoBytes ' Evitamos mostrar más de un 100%
				End If
				If Me.TamanoBytes > 0 Then
					Me.Porcentaje = CDec(100 * Me.BytesDescargados / Me.TamanoBytes)
				End If

				' Fallback: if the download is at 100% and AllFinished is set, but the state
				' is still Descargando (because the Completed/FileDownloadSucceeded event was
				' delayed or missed), correct it here. This is a safety net for Bug 2.
				' NOTE: we must run the full completion flow (MD5 verification + automatic
				' extraction), not just flip the state — otherwise the UI shows "complete"
				' while integrity is never checked and auto-extract never fires.
				' B2-⑥:不得在此(双全局锁内)同步跑 MD5,只做预定并延迟到线程池执行。
				If Me.EstadoDescarga = Estado.Descargando AndAlso
				   Me.TamanoBytes > 0 AndAlso
				   Me.BytesDescargados >= Me.TamanoBytes AndAlso
				   Me.Downloader.File IsNot Nothing AndAlso
				   Me.Downloader.File.DataPartInitialized AndAlso
				   Me.Downloader.File.GetDataPart.AllFinished AndAlso
				   Me.Downloader.CanStart AndAlso
				   Not String.IsNullOrEmpty(Me.Downloader.CompletedFilePath) Then
					Log.WriteWarning("ActualizarDatosDescarga: download is 100% and AllFinished but state was still Descargando. Queueing deferred completion flow. File: " & Me.FileID)
					Me.EstadoDescarga = Estado.ComprobandoMD5
					needDeferredCompletion = True
				End If
			End If
			estadoParaEta = EstadoDescarga
			velocidadParaEta = VelocidadKBs
			tamanoParaEta = TamanoBytes
			porcentajeParaEta = Porcentaje
		End SyncLock
		' P0-4:ETA 字符串格式化移到全局锁外，锁内只捕获数值。
		If estadoParaEta = Estado.Descargando Then
			If velocidadParaEta = 0 Then
				TiempoEstimadoDescarga = " --- "
			Else
				Dim BytesRestantes As Decimal = tamanoParaEta - (porcentajeParaEta * tamanoParaEta / 100)
				Dim SegundosRestantes As Double = BytesRestantes / (1024 * velocidadParaEta)
				Dim t As TimeSpan = TimeSpan.FromSeconds(SegundosRestantes)
				If t.TotalHours >= 1 Then
					TiempoEstimadoDescarga = String.Format("{0:D2}h:{1:D2}m:{2:D2}s",
						(t.Days * 24) + t.Hours,
						t.Minutes,
						t.Seconds)
				Else
					TiempoEstimadoDescarga = String.Format("{0:D2}m:{1:D2}s",
						t.Minutes,
						t.Seconds)
				End If
			End If
		Else
			TiempoEstimadoDescarga = ""
		End If
		If needDeferredCompletion Then
			Try
				System.Threading.ThreadPool.QueueUserWorkItem(AddressOf RunDeferredCompletion)
			Catch ex As Exception
				Log.WriteError("ActualizarDatosDescarga: failed to queue deferred completion: " & Log.SafeException(ex))
			End Try
		End If
	End Sub

	''' <summary>
	''' B2-⑥:锁外执行的延迟补完流程(对应 ActualizarDatosDescarga 内预定的回补)。
	''' 在线程池运行,可安全做 MD5 全文件读与解压入队,不阻塞 ListaDescargas 调度与 UI 刷新。
	''' downloader_Completed 内部自带 Estado 非 Erroneo 守卫,重复投递 harmless(第二次 MD5 命中已 Completado 可接受)。
	''' </summary>
	Private Sub RunDeferredCompletion(ByVal state As Object)
		Try
			Me.downloader_Completed(Nothing, EventArgs.Empty)
		Catch ex As Exception
			Log.WriteError("RunDeferredCompletion failed: " & Log.SafeException(ex))
		End Try
	End Sub
	
	Friend Sub EstablecerError(ByVal msj As String)
		EstablecerError(msj, IsPermanentErrorText(msj), IsQuotaErrorText(msj))
	End Sub

	Private Sub EstablecerError(ByVal msj As String, ByVal esPermanente As Boolean, ByVal esQuota As Boolean, Optional accountCode As Integer? = Nothing)
		Me.DescripcionError = msj
		Me.FechaUltimoError = Now
		Me.EsErrorPermanente = esPermanente AndAlso Not esQuota
		Me.FailedByQuota = esQuota
		Me.MegaAccountErrorCode = accountCode
		Me.EstadoDescarga = Estado.Erroneo
	End Sub

	''' <summary>v2.5 beta: 永久失败码 -9 ENOENT / -11 EACCESS / -14 EKEY / -16 EBLOCKED。仅匹配错误码语义,不做泛文本匹配。</summary>
	Friend Shared Function IsPermanentErrorText(s As String) As Boolean
		If String.IsNullOrEmpty(s) Then Return False
		If s.IndexOf("-9", StringComparison.Ordinal) >= 0 AndAlso s.IndexOf("ENOENT", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
		If s.IndexOf("-11", StringComparison.Ordinal) >= 0 AndAlso s.IndexOf("EACCESS", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
		If s.IndexOf("-14", StringComparison.Ordinal) >= 0 AndAlso s.IndexOf("EKEY", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
		If s.IndexOf("-16", StringComparison.Ordinal) >= 0 AndAlso s.IndexOf("EBLOCKED", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
		Return False
	End Function

	Friend Shared Function IsQuotaErrorText(s As String) As Boolean
		If String.IsNullOrEmpty(s) Then Return False
		If s.IndexOf("EOVERQUOTA", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
		If s.IndexOf("MegaQuotaExceededException", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
		If s.IndexOf("transfer quota exceeded", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
		Return False
	End Function

	''' <summary>Clear errors and optionally discard the partial file and its resume data.</summary>
	Public Sub ResetearDescarga(Optional ByVal preserveProgress As Boolean = False)
        If disposedValue Then Return
        CaptureDownloaderProgress()
        If EstadoDescarga = Estado.Erroneo AndAlso Not String.IsNullOrEmpty(MegaAccountTransferEmail) Then
            HasAvailableMegaAccountForRetry(allowUnknownDelay:=True)
        End If
		If preserveProgress Then
			SyncLock Me._errorChunkLock
				Me.NumErroresChunk = 0
				Me.FechaUltimoErrorChunk = Nothing
			End SyncLock
			Me.UltimoErrorChunk = Nothing
			Me.DescripcionError = Nothing
			Me.FechaUltimoError = Nothing
			Me.EsErrorPermanente = False
			Me.FailedByQuota = False
			Me.MegaAccountErrorCode = Nothing
			Me.TiempoEstimadoDescarga = ""
			Return
		End If
        DiscardPrivateMegaCheckpoint()
		' 重置分块状态：AllFinished=False 且所有 chunk 回到未下载
		If Me.DatosPartes IsNot Nothing Then
			Me.DatosPartes.AllFinished = False
			If Me.DatosPartes.ChunkList IsNot Nothing Then
				For Each c As FileDownloader.DataPart.Chunk In Me.DatosPartes.ChunkList
					c.Index = 0
					c.SyncedIndex = 0
					c.Available = True
				Next
			End If
		End If
		Me.BytesDescargados = 0
		Me.Porcentaje = 0
		SyncLock Me._errorChunkLock
			Me.NumErroresChunk = 0
			Me.FechaUltimoErrorChunk = Nothing
		End SyncLock
		Me.UltimoErrorChunk = Nothing
		Me.DescripcionError = Nothing
		Me.FechaUltimoError = Nothing
		Me.EsErrorPermanente = False
		Me.FailedByQuota = False
		Me.MegaAccountErrorCode = Nothing
		Me.TiempoEstimadoDescarga = ""

		' 删除可能残留的 .part 文件（可能已损坏或处于不一致状态）
		If Not UsesMegaAccount AndAlso Not String.IsNullOrWhiteSpace(Me.RutaLocal) AndAlso Not String.IsNullOrWhiteSpace(Me.NombreFichero) Then
			Try
				Dim partPath As String = FileDownloader.GetPartialFilePath(Me.RutaLocal, Me.NombreFichero, Me.PartialFileName)
				If System.IO.File.Exists(partPath) Then
					System.IO.File.Delete(partPath)
					Log.WriteInfo("Deleted .part file during reset: " & partPath)
				End If
			Catch ex As Exception
				Log.WriteWarning("Could not delete .part file during reset: " & Log.SafeException(ex))
			End Try
		End If
	End Sub
	
	
	#End Region
	
	
	
	#Region "IDisposable Support"
	Private disposedValue As Boolean ' To detect redundant calls
	
	' IDisposable
	Protected Overridable Sub Dispose(disposing As Boolean)
        If UsesMegaAccount AndAlso disposing Then
            CancelMegaAccountDownload(Estado.Pausado, disposing:=True)
            Return
        End If
		If Not Me.disposedValue Then
			' B1-④:释放即取消验证,防关机后复活。
			Me._StartupCancelled = True
			If disposing Then
				Try
					If Me.Downloader IsNot Nothing Then
						Me.Downloader.Dispose()
						Me.Downloader = Nothing
					End If
				Catch ex As Exception
					Log.WriteError("Error disposing downloader: " & Log.SafeException(ex))
				End Try
				' bgArranque is a BackgroundWorker that is only disposed in its
				' RunWorkerCompleted handler. If the Fichero is disposed while the
				' startup worker is still running (e.g. app closed during link
				' resolution), RunWorkerCompleted never fires and the worker leaks.
				Try
					If Me.bgArranque IsNot Nothing Then
						' bgArranque.WorkerSupportsCancellation=False,调 CancelAsync 必抛
						' InvalidOperationException;取消靠入口处的 _StartupCancelled 标志,
						' 这里只释放不取消。
						Me.bgArranque.Dispose()
						Me.bgArranque = Nothing
					End If
				Catch ex As Exception
					Log.WriteError("Error disposing bgArranque: " & Log.SafeException(ex))
				End Try
			End If
		End If
		Me.disposedValue = True
	End Sub
	
	' This code added by Visual Basic to correctly implement the disposable pattern.
	Public Sub Dispose() Implements IDisposable.Dispose
		' Do not change this code.  Put cleanup code in Dispose(ByVal disposing As Boolean) above.
		Dispose(True)
		GC.SuppressFinalize(Me)
	End Sub
	#End Region
	
	
	
    Friend Shared Function ReadQueueDecimal(value As String) As Decimal
        ' Older saves used Decimal.ToString() with the writer's decimal separator and no grouping.
        Dim result As Decimal
        Const style As Globalization.NumberStyles = Globalization.NumberStyles.Float
        If Decimal.TryParse(value, style, Globalization.CultureInfo.InvariantCulture, result) OrElse
           Decimal.TryParse(value, style, Globalization.CultureInfo.CurrentCulture, result) Then Return result
        Decimal.TryParse(value.Replace(","c, "."c), style, Globalization.CultureInfo.InvariantCulture, result)
        Return result
    End Function

    Public Sub CargarXML(ByVal XML As XmlNode)

        ' IsNumeric 放行超出 Int32 的值(如 "2147483648"/"1e10"),CInt 会抛 OverflowException
        ' 并让整个下载列表加载失败。与下面日期字段同样按"单个坏字段不拖垮整份队列"处理。
        Dim versionAttr As Integer = 1
        If XML.Attributes("v") IsNot Nothing AndAlso Integer.TryParse(XML.Attributes("v").Value, versionAttr) Then
            Version = versionAttr
        Else
            Version = 1
        End If

        CacheSecureData = Nothing
        Dim loadedCache As New Cache()
        Me._FileID = Criptografia.DecryptStringWithCacheInfo(LeerNodo(XML, "FileID", ""), loadedCache.FileID)
        Me._FileKey = Criptografia.DecryptStringWithCacheInfo(LeerNodo(XML, "FileKey", ""), loadedCache.FileKey)
        Me._URL = Criptografia.DecryptStringWithCacheInfo(LeerNodo(XML, "URL", ""), loadedCache.URL)
        Me._URLFichero = Criptografia.DecryptStringWithCacheInfo(LeerNodo(XML, "URLFichero", ""), loadedCache.URLFichero)

        ' Hacemos el link no visible
        Dim UrlPlain As String = Criptografia.ToInsecureString(Me._URL)
        Me.LinkVisible = Not UrlPlain.StartsWith(HIDDEN_LINK, StringComparison.Ordinal)
        If Not Me.LinkVisible Then
            Me._URL.Dispose()
            Me._URL = Criptografia.ToSecureString(UrlPlain.Replace(HIDDEN_LINK, ""))
        End If
        ' Reuse only successfully decrypted current-format ciphertext. Historical
        ' entropy values and failed/missing fields must still be migrated on save.
        If loadedCache.FileID IsNot Nothing AndAlso loadedCache.FileKey IsNot Nothing AndAlso
           loadedCache.URL IsNot Nothing AndAlso loadedCache.URLFichero IsNot Nothing Then
            CaptureCacheSources(loadedCache)
            CacheSecureData = loadedCache
        End If


        Me.MegaAccountEmail = LeerNodo(XML, "MegaAccountEmail", "")
        Boolean.TryParse(LeerNodo(XML, "FixedDownloadIdentity", "false"), FixedDownloadIdentity)
        Dim shareChild = LeerNodo(XML, "PublicFolderAccountLink", "")
        If shareChild <> "" Then
            Using decoded = Criptografia.DecryptStringWithCacheInfo(shareChild, loadedCache.PublicFolderAccountLink)
                PublicFolderAccountLink = Criptografia.ToInsecureString(decoded)
            End Using
            loadedCache.PublicFolderAccountLinkSource = PublicFolderAccountLink
        End If
        Dim driveHandle As ULong
        Me.MegaDriveNodeHandle = If(ULong.TryParse(LeerNodo(XML, "MegaDriveNodeHandle", ""), Globalization.NumberStyles.None,
                                                 Globalization.CultureInfo.InvariantCulture, driveHandle), CType(driveHandle, ULong?), Nothing)
        Dim driveModified As Long
        Me.MegaDriveNodeModified = If(Long.TryParse(LeerNodo(XML, "MegaDriveNodeModified", ""), Globalization.NumberStyles.Integer,
                                                    Globalization.CultureInfo.InvariantCulture, driveModified), CType(driveModified, Long?), Nothing)
        If MegaDriveNodeHandle.HasValue Then Me.LinkVisible = False
        Me.MegaAccountTransferEmail = If(UsesMegaAccount AndAlso Not AccountIsBound, LeerNodo(XML, "MegaAccountTransferEmail", ""), "")
        Me.NombreFichero = LeerNodo(XML, "NombreFichero", "")
        Me.PartialFileName = LeerNodo(XML, "PartialFileName", "")
        If Not String.IsNullOrEmpty(Me.PartialFileName) Then
            Try
                FileDownloader.ValidatePartialFileName(Me.PartialFileName)
            Catch ex As ArgumentException
                Log.WriteWarning("Invalid persisted partial file name; assigning a new task file.")
                Me.PartialFileName = FileDownloader.CreatePartialFileName()
            End Try
        End If
        If MegaDriveNodeHandle.HasValue AndAlso String.IsNullOrEmpty(PartialFileName) Then
            PartialFileName = FileDownloader.CreatePartialFileName()
        End If
        Me.RutaRelativa = LeerNodo(XML, "RutaRelativa", "")
        Me.RutaLocal = LeerNodo(XML, "RutaLocal", "")
        Dim completedNode As XmlNode = XML.SelectSingleNode("CompletedFileName")
        completedFileName = If(completedNode Is Nothing, Nothing, completedNode.InnerText)
        _verifiedOutputIdentity = Nothing
        _verifiedOutputPath = Nothing
        If Not String.IsNullOrEmpty(completedFileName) Then
            Try
                Dim path = CompletedOutputPath(completedFileName)
                Dim identity = LeerNodo(XML, "CompletedFileIdentity", "")
                If identity <> "" Then
                    _verifiedOutputIdentity = identity
                    _verifiedOutputPath = path
                End If
            Catch ex As ArgumentException
                completedFileName = ""
                Log.WriteWarning("Invalid persisted completed file name; keeping existing files.")
            Catch ex As UnauthorizedAccessException
                completedFileName = ""
                Log.WriteWarning("Completed file path is outside the task directory; keeping existing files.")
            Catch ex As System.IO.IOException
                completedFileName = ""
                Log.WriteWarning("Unreadable persisted completed file path; keeping existing files.")
            End Try
        End If
        Long.TryParse(LeerNodo(XML, "TamanoBytes", "0"), TamanoBytes)
        Integer.TryParse(LeerNodo(XML, "NumeroConexionesAbiertas", "0"), NumeroConexionesAbiertas)
        Integer.TryParse(LeerNodo(XML, "NumeroChunksAsignados", "0"), NumeroChunksAsignados)
        Dim strFecha As String = LeerNodo(XML, "FechaUltimoError", "")
        If Not String.IsNullOrEmpty(strFecha) Then
            ' CDate 区域性相关且会抛异常:单个损坏的队列文件不应导致整个下载列表加载失败(启动即崩)
            Dim fecha As Date
            If Date.TryParse(strFecha, fecha) OrElse Date.TryParse(strFecha, Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.None, fecha) Then
                FechaUltimoError = fecha
            Else
                Log.WriteWarning("Invalid FechaUltimoError in queue XML, ignored: " & strFecha)
            End If
        End If
        Porcentaje = ReadQueueDecimal(LeerNodo(XML, "Porcentaje", "0"))
        Boolean.TryParse(LeerNodo(XML, "DescargaComenzada", "false"), DescargaComenzada)
        Boolean.TryParse(LeerNodo(XML, "DescargaProcesada", "false"), DescargaProcesada)
        Boolean.TryParse(LeerNodo(XML, "ExtraccionFicheroAutomatica", "false"), ExtraccionFicheroAutomatica)
        Dim tempPass As String = LeerNodo(XML, "ExtraccionFicheroPassword", "")
        If Not String.IsNullOrEmpty(tempPass) Then
            ' Decrypt with DPAPI (current scheme, machine/user bound).
            Dim decrypted As String = ""
            Try
                decrypted = Criptografia.ToInsecureString(Criptografia.DecryptString_DPAPI(tempPass))
            Catch ex As Exception
                Log.WriteWarning("ExtraccionFicheroPassword: DPAPI decrypt failed, trying legacy AES fallback: " & ex.Message)
            End Try
            ' Legacy fallback for queue files saved before the DPAPI migration.
            ' Kept for backward compatibility only; new saves always use DPAPI.
            If String.IsNullOrEmpty(decrypted) Then
                decrypted = Criptografia.AES_DecryptString(tempPass, "passZIP")
            End If
            If Not String.IsNullOrEmpty(decrypted) Then
                Me.ExtraccionFicheroPassword = decrypted
            End If
        End If


        Integer.TryParse(LeerNodo(XML, "Prioridad", "0"), Prioridad)



        VelocidadKBs = ReadQueueDecimal(LeerNodo(XML, "VelocidadKBs", "0"))
        Long.TryParse(LeerNodo(XML, "BytesDescargados", "0"), BytesDescargados)

        EstadoDescarga = Estado.EnCola
        If [Enum].IsDefined(GetType(Estado), LeerNodo(XML, "EstadoDescarga", "")) Then
            EstadoDescarga = CType([Enum].Parse(GetType(Estado), LeerNodo(XML, "EstadoDescarga", "")), Estado)
        End If
        If MegaDriveNodeHandle.HasValue Then
            Boolean.TryParse(LeerNodo(XML, "MegaDriveWaitingForQuota", "false"), MegaDriveWaitingForQuota)
            If DescargaComenzada AndAlso String.IsNullOrEmpty(completedFileName) AndAlso EstadoDescarga <> Estado.Completado Then
                RestorePrivateMegaProgress()
            End If
        End If
        ' RC:重启后查看错误空白/永久失败诈尸的根因——此前只存 Estado,不存描述与标记。
        Me.DescripcionError = LeerNodo(XML, "DescripcionError", "")
        If String.IsNullOrEmpty(Me.DescripcionError) Then Me.DescripcionError = Nothing
        Boolean.TryParse(LeerNodo(XML, "EsErrorPermanente", "false"), EsErrorPermanente)
        Boolean.TryParse(LeerNodo(XML, "FailedByQuota", "false"), FailedByQuota)
        MegaAccountErrorCode = Nothing
        If UsesMegaAccount Then
            Dim code As Integer
            If Integer.TryParse(LeerNodo(XML, "MegaAccountErrorCode", ""), code) Then
                MegaAccountErrorCode = code
            ElseIf EstadoDescarga = Estado.Erroneo AndAlso Not String.IsNullOrEmpty(DescripcionError) Then
                ' Older account tasks stored only the localized description.
                If DescripcionError = MegaAccountService.ErrorText(MegaAccountService.OverQuota) Then
                    FailedByQuota = True
                ElseIf DescripcionError = MegaAccountService.ErrorText(MegaAccountService.SessionExpired) Then
                    MegaAccountErrorCode = MegaAccountService.SessionExpired
                Else
                    code = transientMegaAccountErrors.FirstOrDefault(Function(value) DescripcionError = MegaAccountService.ErrorText(value))
                    If code <> 0 Then MegaAccountErrorCode = code
                End If
            End If
        ElseIf DownloadAdvice.IsIntegrityText(Me.DescripcionError) Then
            ' Legacy queues persisted verification failures as dead links.
            EsErrorPermanente = False
            If DescripcionError.StartsWith("File download failed.", StringComparison.Ordinal) Then
                DescripcionError = DownloadAdvice.IntegrityAdvice() & DescripcionError.Substring("File download failed.".Length).
                    Replace(" The partial file has been reset; the download will restart from the beginning.", "")
            End If
        ElseIf Not EsErrorPermanente AndAlso Not FailedByQuota AndAlso Not String.IsNullOrEmpty(Me.DescripcionError) Then
            EsErrorPermanente = IsPermanentErrorText(Me.DescripcionError)
            If Not EsErrorPermanente Then FailedByQuota = IsQuotaErrorText(Me.DescripcionError)
            If FailedByQuota Then EsErrorPermanente = False
        End If
        Boolean.TryParse(LeerNodo(XML, "MarcadoParaBorrarFicheroLocal", "false"), MarcadoParaBorrarFicheroLocal)
        Boolean.TryParse(LeerNodo(XML, "DescargaIndividual", "false"), DescargaIndividual)
        Boolean.TryParse(LeerNodo(XML, "PausaIndividual", "false"), PausaIndividual)
        Me.TiempoEstimadoDescarga = LeerNodo(XML, "TiempoEstimadoDescarga", "")
        Integer.TryParse(LeerNodo(XML, "LimiteVelocidad", "0"), LimiteVelocidad)

        If XML.SelectSingleNode("DatosPartes") IsNot Nothing Then
            Dim NodoDatosPartes As XmlNode = XML.SelectSingleNode("DatosPartes")
            Me.DatosPartes = New FileDownloader.DataPart
            Boolean.TryParse(LeerNodo(NodoDatosPartes, "AllFinished", "false"), Me.DatosPartes.AllFinished)
            If NodoDatosPartes.SelectSingleNode("ChunkList") IsNot Nothing Then
                Dim NodoChunkList As XmlNode = NodoDatosPartes.SelectSingleNode("ChunkList")
                Me.DatosPartes.ChunkList = New Generic.List(Of FileDownloader.DataPart.Chunk)
                For Each NodoChunk As XmlNode In NodoChunkList.SelectNodes("Chunk")
                    Dim Chunk As New FileDownloader.DataPart.Chunk
                    Long.TryParse(LeerNodo(NodoChunk, "Index", "0"), Chunk.Index)
                    Long.TryParse(LeerNodo(NodoChunk, "Size", "0"), Chunk.Size)
                    Long.TryParse(LeerNodo(NodoChunk, "StartIndex", "0"), Chunk.StartIndex)
                    Boolean.TryParse(LeerNodo(NodoChunk, "Available", "false"), Chunk.Available)
                    ' 方案B：旧版本 XML 无 SyncedIndex 记账，但历史进度在旧版每次落盘都 fsync，
                    ' 直接继承为已同步边界，避免升级后重启把存量进度钳到 0 重下。
                    Chunk.SyncedIndex = Chunk.Index
                    Me.DatosPartes.ChunkList.Add(Chunk)
                Next
            End If
            ' Do not trust AllFinished without a consistent layout / full progress
            If Me.DatosPartes.ChunkList Is Nothing OrElse Me.DatosPartes.ChunkList.Count = 0 Then
                Me.DatosPartes.AllFinished = False
            ElseIf Me.TamanoBytes > 0 Then
                Me.DatosPartes.ValidateAndNormalize(Me.TamanoBytes)
            Else
                Dim anyIncomplete As Boolean = False
                For Each c As FileDownloader.DataPart.Chunk In Me.DatosPartes.ChunkList
                    If c.Index <> c.Size Then anyIncomplete = True
                Next
                If anyIncomplete Then Me.DatosPartes.AllFinished = False
            End If
        End If

    End Sub



    Public Function GuardarXML(ByVal XML As XmlDocument, IncluirDatosCifrados As Boolean) As XmlNode
        ' B2-⑩:序列化与 ActualizarInformacionFichero 回写同锁,防关机撕裂(半新半旧队列)。
        ' 锁序与 ActualizarDatosDescarga 一致(ListaDescargas->FicheroDownloader),无反转死锁。
        SyncLock Mutex.FicheroDownloader
        Dim NodoFic As XmlNode = XML.CreateElement("Fichero")
        NodoFic.Attributes.Append(XML.CreateAttribute("v")).Value = Me.Version.ToString

        If IncluirDatosCifrados Then
            If CacheSecureData Is Nothing OrElse Not CacheSecureData.Matches(Me) Then RegenerateCacheSecureData()

            NodoFic.AppendChild(XML.CreateElement("FileID")).InnerText = CacheSecureData.FileID
            NodoFic.AppendChild(XML.CreateElement("FileKey")).InnerText = CacheSecureData.FileKey
            NodoFic.AppendChild(XML.CreateElement("URL")).InnerText = CacheSecureData.URL
            NodoFic.AppendChild(XML.CreateElement("URLFichero")).InnerText = CacheSecureData.URLFichero
            If Not String.IsNullOrEmpty(CacheSecureData.PublicFolderAccountLink) Then
                NodoFic.AppendChild(XML.CreateElement("PublicFolderAccountLink")).InnerText = CacheSecureData.PublicFolderAccountLink
            End If
        Else
            NodoFic.AppendChild(XML.CreateElement("FileID")).InnerText = Criptografia.ToInsecureString(_FileID)
            If Not String.IsNullOrEmpty(PublicFolderAccountLink) Then
                NodoFic.AppendChild(XML.CreateElement("PublicFolderAccountLinkHash")).InnerText = Utils.SecretFingerprint(PublicFolderAccountLink)
            End If
        End If
        If FixedDownloadIdentity Then NodoFic.AppendChild(XML.CreateElement("FixedDownloadIdentity")).InnerText = "true"
        If UsesMegaAccount Then
            NodoFic.AppendChild(XML.CreateElement("MegaAccountEmail")).InnerText = MegaAccountEmail
            If MegaDriveNodeHandle.HasValue Then
                NodoFic.AppendChild(XML.CreateElement("MegaDriveNodeHandle")).InnerText = MegaDriveNodeHandle.Value.ToString(Globalization.CultureInfo.InvariantCulture)
                If MegaDriveNodeModified.HasValue Then
                    NodoFic.AppendChild(XML.CreateElement("MegaDriveNodeModified")).InnerText = MegaDriveNodeModified.Value.ToString(Globalization.CultureInfo.InvariantCulture)
                End If
                If MegaDriveWaitingForQuota Then NodoFic.AppendChild(XML.CreateElement("MegaDriveWaitingForQuota")).InnerText = "true"
            ElseIf MegaAccountTransferEmail <> "" Then
                NodoFic.AppendChild(XML.CreateElement("MegaAccountTransferEmail")).InnerText = MegaAccountTransferEmail
            End If
        End If
        NodoFic.AppendChild(XML.CreateElement("NombreFichero")).InnerText = NombreFichero
        NodoFic.AppendChild(XML.CreateElement("PartialFileName")).InnerText = PartialFileName
        If completedFileName IsNot Nothing Then NodoFic.AppendChild(XML.CreateElement("CompletedFileName")).InnerText = completedFileName
        If Not String.IsNullOrEmpty(completedFileName) AndAlso _verifiedOutputIdentity IsNot Nothing Then
            NodoFic.AppendChild(XML.CreateElement("CompletedFileIdentity")).InnerText = _verifiedOutputIdentity
        End If
        NodoFic.AppendChild(XML.CreateElement("RutaLocal")).InnerText = RutaLocal
        NodoFic.AppendChild(XML.CreateElement("RutaRelativa")).InnerText = RutaRelativa
        NodoFic.AppendChild(XML.CreateElement("TamanoBytes")).InnerText = TamanoBytes.ToString
        NodoFic.AppendChild(XML.CreateElement("NumeroConexionesAbiertas")).InnerText = NumeroConexionesAbiertas.ToString
        NodoFic.AppendChild(XML.CreateElement("NumeroChunksAsignados")).InnerText = NumeroChunksAsignados.ToString
        If FechaUltimoError.HasValue Then
            NodoFic.AppendChild(XML.CreateElement("FechaUltimoError")).InnerText = FechaUltimoError.Value.ToString("s")
        End If
        NodoFic.AppendChild(XML.CreateElement("Porcentaje")).InnerText = Porcentaje.ToString(Globalization.CultureInfo.InvariantCulture)
        NodoFic.AppendChild(XML.CreateElement("DescargaComenzada")).InnerText = DescargaComenzada.ToString
        NodoFic.AppendChild(XML.CreateElement("DescargaProcesada")).InnerText = DescargaProcesada.ToString
        NodoFic.AppendChild(XML.CreateElement("ExtraccionFicheroAutomatica")).InnerText = ExtraccionFicheroAutomatica.ToString

        ' DPAPI 密文(随机盐,每次不同)只写真盘、不进比对快照,理由同 Paquete.GuardarXML。
        If IncluirDatosCifrados AndAlso Not String.IsNullOrEmpty(ExtraccionFicheroPassword) Then
            NodoFic.AppendChild(XML.CreateElement("ExtraccionFicheroPassword")).InnerText = Criptografia.EncryptString_DPAPI(Criptografia.ToSecureString(ExtraccionFicheroPassword))
        End If
        If Not IncluirDatosCifrados Then
            NodoFic.AppendChild(XML.CreateElement("ExtraccionFicheroPasswordHash")).InnerText = Utils.SecretFingerprint(ExtraccionFicheroPassword)
        End If

        NodoFic.AppendChild(XML.CreateElement("Prioridad")).InnerText = Prioridad.ToString
        NodoFic.AppendChild(XML.CreateElement("VelocidadKBs")).InnerText = VelocidadKBs.ToString(Globalization.CultureInfo.InvariantCulture)
        NodoFic.AppendChild(XML.CreateElement("BytesDescargados")).InnerText = BytesDescargados.ToString

        NodoFic.AppendChild(XML.CreateElement("EstadoDescarga")).InnerText = [Enum].GetName(GetType(Estado), EstadoDescarga)
        ' RC:持久化错误描述与标记(重启后查看错误不再空白,永久/配额标记不再丢失)。
        ' 描述含内部堆栈,截断到 4000 字防队列文件膨胀;标记缺省 false 兼容旧版。
        Dim descToSave As String = If(DescripcionError, "")
        If descToSave.Length > 4000 Then descToSave = descToSave.Substring(0, 4000)
        NodoFic.AppendChild(XML.CreateElement("DescripcionError")).InnerText = descToSave
        NodoFic.AppendChild(XML.CreateElement("EsErrorPermanente")).InnerText = EsErrorPermanente.ToString
        NodoFic.AppendChild(XML.CreateElement("FailedByQuota")).InnerText = FailedByQuota.ToString
        If MegaAccountErrorCode.HasValue Then
            NodoFic.AppendChild(XML.CreateElement("MegaAccountErrorCode")).InnerText = MegaAccountErrorCode.Value.ToString(Globalization.CultureInfo.InvariantCulture)
        End If
        NodoFic.AppendChild(XML.CreateElement("MarcadoParaBorrarFicheroLocal")).InnerText = MarcadoParaBorrarFicheroLocal.ToString
        NodoFic.AppendChild(XML.CreateElement("TiempoEstimadoDescarga")).InnerText = TiempoEstimadoDescarga
        NodoFic.AppendChild(XML.CreateElement("PausaIndividual")).InnerText = PausaIndividual.ToString
        NodoFic.AppendChild(XML.CreateElement("DescargaIndividual")).InnerText = DescargaIndividual.ToString
        NodoFic.AppendChild(XML.CreateElement("LimiteVelocidad")).InnerText = LimiteVelocidad.ToString

        If Me.DatosPartes IsNot Nothing Then
            Dim NodoDatosPartes As XmlNode = NodoFic.AppendChild(XML.CreateElement("DatosPartes"))
            NodoDatosPartes.AppendChild(XML.CreateElement("AllFinished")).InnerText = Me.DatosPartes.AllFinished.ToString
            If Me.DatosPartes.ChunkList IsNot Nothing Then
                Dim NodoChunkList As XmlNode = NodoDatosPartes.AppendChild(XML.CreateElement("ChunkList"))
                For Each chunk As FileDownloader.DataPart.Chunk In Me.DatosPartes.ChunkList
                    Dim NodoChunk As XmlNode = NodoChunkList.AppendChild(XML.CreateElement("Chunk"))
                    NodoChunk.AppendChild(XML.CreateElement("StartIndex")).InnerText = chunk.StartIndex.ToString
                    NodoChunk.AppendChild(XML.CreateElement("Size")).InnerText = chunk.Size.ToString
                    ' 方案B 红线：只持久化已 fsync 的边界。内存 Index 可能超前（节流窗口内），
                    ' 取 Min 后断电重启最多重下窗口内数据，永不出现空洞。
                    Dim persistedIndex As Long = Math.Min(chunk.Index, chunk.SyncedIndex)
                    If persistedIndex < 0 Then persistedIndex = 0
                    NodoChunk.AppendChild(XML.CreateElement("Index")).InnerText = persistedIndex.ToString
                    NodoChunk.AppendChild(XML.CreateElement("Available")).InnerText = chunk.Available.ToString
                Next
            End If

        End If

        Return NodoFic
        End SyncLock

    End Function
	
	Private Shared Function LeerNodo(ByRef NodoXML As XmlNode, ByRef Path As String, ByVal ValorDefecto As String) As String
		Dim nodo As XmlNode = NodoXML.SelectSingleNode(Path)
		If nodo Is Nothing Then
			Return ValorDefecto
		Else
			Return nodo.InnerText
		End If
	End Function
	
End Class
