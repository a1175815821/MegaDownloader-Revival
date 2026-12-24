Imports BrightIdeasSoftware
Imports System.ComponentModel
Imports System.Runtime.InteropServices
Imports System.Threading.Tasks

Public Class Main
    Implements IDownloaderService

    Public Sub New()
        SuspendLayout()
        InitializeComponent()
        UiStyles.InitializeForm(Me)
        ResumeLayout(False)
    End Sub

#Region "Variables internas"

    ''' <summary>
    ''' Configuración de la aplicación (usuario, password, configuración por defecto, etc)
    ''' </summary>
    ''' <remarks>Es pública para que se pueda modificar desde la pantalla "Configuration".</remarks>
    Public Config As Configuracion

    ''' <summary>B1/B2: 启动期文件被瞬时占用时,驱动"锁释放后自动重载"的计时器与状态提示。</summary>
    Private _recoveryTimer As System.Windows.Forms.Timer = Nothing

    ''' <summary>复用的设置窗口实例(关闭时隐藏,主窗口退出时释放)。</summary>
    Private _settingsForm As Configuration = Nothing
    Private _recoveryBusy As Boolean = False
    Private _recoveryStatusLabel As System.Windows.Forms.ToolStripStatusLabel = Nothing

    ''' <summary>
    ''' Indica si ha fallado el usuario y password. Se usa para evitar peticiones innecesarias 
    ''' (si falla la identificacion no tiene sentido seguir intentandolo).
    ''' </summary>
    ''' <remarks>Es pública para que se pueda modificar desde la pantalla "Configuration".</remarks>
    Public NecesitaCambiarUsuarioYPassword As Boolean = False

    ''' <summary>
    ''' Listado de paquetes y descargas
    ''' </summary>
    ''' <remarks></remarks>
    Private ListaPaquetes As Generic.List(Of Paquete)

    ''' <summary>
    ''' Objeto que se ocupa de mirar en el portapapeles si hay links
    ''' </summary>
    ''' <remarks></remarks>
    Private WithEvents clipChange As ClipboardViewer

    ''' <summary>
    ''' Objeto interno que se encarga de gestionar el "drag and drop" del listado.
    ''' </summary>
    ''' <remarks></remarks>
    Private WithEvents dropSink As SimpleDropSink

    ''' <summary>
    ''' 进度条渲染器(主题切换时需同步颜色)。自定义绘制解决 OLV BarRenderer 三个固有问题:
    ''' 背景底色整条灰、渐变分支忽略 FillColor、小进度整型截断无填充。
    ''' </summary>
    Private progressBarRenderer As ThemeBarRenderer

    Private Class QueueTreeRenderer
        Inherits BrightIdeasSoftware.TreeListView.TreeRenderer

        Public Overrides Sub Render(g As Drawing.Graphics, r As Drawing.Rectangle)
            DrawBackground(g, r)
            MyBase.Render(g, r)
        End Sub
    End Class

    ''' <summary>进度条与百分比共用一列，先清除原生单元格文字，再绘制主题感知的进度与数值。</summary>
    Private Class ThemeBarRenderer
        Inherits BrightIdeasSoftware.BarRenderer

        Public Overrides Sub Render(g As Drawing.Graphics, r As Drawing.Rectangle)
            Try
                DrawBackground(g, r)
                Dim minV As Double = Me.MinimumValue
                Dim maxV As Double = Me.MaximumValue
                Dim cur As Double = 0.0
                If Me.Aspect IsNot Nothing AndAlso IsNumeric(Me.Aspect) Then
                    cur = CDbl(Me.Aspect)
                End If
                Dim frac As Double = 0.0
                If maxV > minV Then
                    frac = (cur - minV) / (maxV - minV)
                End If
                If frac < 0.0 Then frac = 0.0
                If frac > 1.0 Then frac = 1.0
                Dim scale As Single = g.DpiX / 96.0F
                Dim labelWidth As Integer = CInt(46 * scale)
                Dim barH As Integer = Math.Max(3, CInt(5 * scale))
                Dim barR As New Drawing.Rectangle(r.X + CInt(8 * scale), r.Y + (r.Height - barH) \ 2,
                                                  Math.Max(0, r.Width - labelWidth - CInt(20 * scale)), barH)
                Dim model = TryCast(RowObject, IDescarga)
                Dim fill As Drawing.Color = ThemeManager.GetColor("ProgressFill")
                If model IsNot Nothing Then
                    If model.DescargaEstado = Estado.Completado Then fill = ThemeManager.GetColor("SuccessFore")
                    If model.DescargaEstado = Estado.Erroneo Then fill = ThemeManager.GetColor("ErrorFore")
                End If
                Using brush As New Drawing.SolidBrush(ThemeManager.GetColor("ProgressBack"))
                    g.FillRectangle(brush, barR)
                End Using
                If frac > 0 AndAlso barR.Width > 0 Then
                    Using brush As New Drawing.SolidBrush(fill)
                        g.FillRectangle(brush, New Drawing.Rectangle(barR.X, barR.Y, Math.Min(barR.Width, Math.Max(1, CInt(barR.Width * frac))), barR.Height))
                    End Using
                End If
                Dim label As New Drawing.Rectangle(r.Right - labelWidth - CInt(4 * scale), r.Top, labelWidth, r.Height)
                Using format As New Drawing.StringFormat With {.Alignment = Drawing.StringAlignment.Far, .LineAlignment = Drawing.StringAlignment.Center}
                    Using brush As New Drawing.SolidBrush(ThemeManager.GetColor("Muted"))
                        g.DrawString(cur.ToString("0") & "%", ListView.Font, brush, label, format)
                    End Using
                End Using

            Catch ex As Exception
                MyBase.Render(g, r)
            End Try
        End Sub
    End Class


    ' WORKERS

    ''' <summary>
    '''  Se ocupa de comprobar periodicamente el número de conexiones máximas
    ''' </summary>
    ''' <remarks></remarks>
    Private WithEvents bgwComprobarMaxConexiones As New BackgroundWorker

    ''' <summary>
    ''' Se ocupa de refrescar el listado de descarga
    ''' </summary>
    ''' <remarks></remarks>
    Private WithEvents bgwActualizadorListaDescargas As New BackgroundWorker

    ''' <summary>
    ''' Se ocupa de ir actualizando la información de ficheros en cola y de configuracion
    ''' </summary>
    ''' <remarks></remarks>
    Private WithEvents bgwActualizadorDatosDisco As New BackgroundWorker

    ''' <summary>
    ''' Se ocupa de descomprimir los ficheros en segundo plano
    ''' </summary>
    ''' <remarks></remarks>
    Private WithEvents bgwDescompresor As New BackgroundWorker

    Private bgwComprobarMaxConexionesCompleted As Boolean = False
    Private bgwActualizadorListaDescargasCompleted As Boolean = False
    Private bgwActualizadorDatosDiscoCompleted As Boolean = False
    ' P1-2:解压 worker 看门狗的重启防风暴计数。该 worker 是常驻循环,正常只在关闭时结束;
    ' 若它启动即崩,无节制重启会变成 3 秒一次的死循环(比原 bug 更吵)。
    ' 记录上次启动时刻:上一轮存活不足 30s 即视为崩溃,连续 5 次则放弃重启并写日志。
    Private _descompresorLastStartUtc As Date = DateTime.MinValue
    Private _descompresorCrashCount As Integer = 0

    ' ACCIONES

    ''' <summary>
    ''' Indica cuando se ha solicitado guardar la configuración en disco
    ''' </summary>
    ''' <remarks></remarks>
    Private PeticionGuardadoConfig As Date = Date.MinValue

    ''' <summary>
    ''' Indica cuando se ha guardado la configuración en disco
    ''' </summary>
    ''' <remarks></remarks>
    Private UltimoGuardadoConfig As Date = Date.MinValue

    ''' <summary>
    ''' Indica cuando se ha solicitado guardar el listado de paquetes en disco
    ''' </summary>
    ''' <remarks></remarks>
    Private PeticionGuardadoFichero As Date = Date.MinValue

    ''' <summary>
    ''' Indica cuando se ha guardado el listado de paquetes en disco
    ''' </summary>
    ''' <remarks></remarks>
    Private UltimoGuardadoFichero As Date = Date.MinValue

    ''' <summary>
    ''' Indica la próxima comprobación del número máximo de conexiones
    ''' </summary>
    ''' <remarks></remarks>
    Private ProximaComprobacionMaxConexiones As Date = Now

    ''' <summary>
    ''' Velocidad global de todas las descargas en conjunto
    ''' </summary>
    ''' <remarks></remarks>
    Private VelocidadGlobalDescarga As Decimal? = Nothing

    ''' <summary>
    ''' Número de descarga activas (bajando)
    ''' </summary>
    ''' <remarks></remarks>
    Private NumDescargasActivas As Integer? = Nothing

    ''' <summary>
    ''' Número de descargas en cola
    ''' </summary>
    ''' <remarks></remarks>
    Private NumDescargasEnCola As Integer? = Nothing

    ''' <summary>
    ''' Número de descargas que han dado error
    ''' </summary>
    ''' <remarks></remarks>
    Private NumDescargasErroneas As Integer? = Nothing

    ''' <summary>
    ''' Número de descargas que se han completado
    ''' </summary>
    ''' <remarks></remarks>
    Private NumDescargasCompletadas As Integer? = Nothing

    ''' <summary>
    ''' 完成/失败通知的状态（仅 430ms 后台循环读写，无需加锁）。
    ''' 按"跃迁"通知：首次见到的已完成/已失败不弹（避免启动时对存量红字刷屏），
    ''' 只有本轮新进入终态的才弹；包完成只弹一次，重试后再次完成可重弹。
    ''' </summary>
    Private _lastFileEstado As New Generic.Dictionary(Of Fichero, Estado)
    ' P0-2:与 _lastFileEstado/_notifiedPackages 轮换使用，Clear 保留容量，避免每 tick 新建大字典。
    Private _lastFileEstadoScratch As New Generic.Dictionary(Of Fichero, Estado)
    Private _notifiedPackages As New Generic.Dictionary(Of Paquete, Boolean)
    Private _notifiedPackagesScratch As New Generic.Dictionary(Of Paquete, Boolean)
    Private ReadOnly _newFailuresScratch As New Generic.List(Of Fichero)
    Private _recentBalloonTimes As New Generic.List(Of Date)
    ' P0-8:本 tick 未验证文件数。磁盘 worker 的验证泵据此跳过空转全表扫描。
    Private _pendingVerifyCandidates As Integer = 1
    ' P0-8:状态机不再借 Mutex.ListaDescargas 串行，改用窗体实例锁，
    ' 避免并发重复开/停同一文件；用 Me 而不是新增字段，FormatterServices 反序列化的测试对象也能工作。

    ''' <summary>
    ''' Indica el número máximo de conexiones 
    ''' </summary>
    ''' <remarks></remarks>
    Private NumeroConexionesMaxima As Integer

    ''' <summary>
    ''' Nueva versión (si está disponible) del Megadowloader
    ''' </summary>
    ''' <remarks></remarks>
    Private UrlNuevaVersionMegadownloader As String
    Private VersionNuevaVersionMegadownloader As String
    ' 手动检查的失败原因(网络/解析):用于区分"已是最新"和"检查失败"。
    Private _lastUpdateCheckError As String


    ' Enabled after Shown; the refresh worker owns the sampler and its Process handle.
    Private _resourceMonitoringEnabled As Integer
    Private _startupReady As Boolean = False
    Private _startupCompleting As Boolean
    Private _startupNeedsAttention As Boolean = False
    Private _firstPaintLogged As Boolean = False
    Private _lastClipboardText As String = Nothing
    Private _pendingClipboardText As String = Nothing
    Private _pendingClipboardExtraer As Boolean = True
    Private _clipboardPromptBusy As Boolean

    Private Sub LogStartupStage(stage As String)
        Log.WriteWarning("Startup timing " & stage & ": " & My.MyApplication.StartupClock.ElapsedMilliseconds.ToString() & " ms")
    End Sub


    ''' <summary>
    ''' Indica el estado de la aplicación (descargando, pausa, parado)
    ''' </summary>
    ''' <remarks></remarks>
    Private EstadoAplicacion As TipoEstadoAplicacion = TipoEstadoAplicacion.Parado

    Friend Enum TipoEstadoAplicacion
        Descargando
        Pausa
        Parado
    End Enum

#End Region

#Region "Carga del formulario"


    Private Sub Main_Load(ByVal sender As Object, ByVal e As System.EventArgs) Handles Me.Load

        My.MyApplication.Main_Form = Me

        Log.WriteError("Starting Megadownloader")

        Log.WriteError("Version: " & InternalConfiguration.ObtenerValueFromInternalConfig("VERSION_MEGADOWNLOADER"))

        PrepareStartupQueue()
        ' A locked config is write-protected and recovered without sleeping on the UI.
        Config = New Configuracion(Nothing, 1)
        LogStartupStage("configuration loaded")
        Log.SetLogLevel = Config.NivelLog
        Language.InitLanguage(Config.Idioma)
        UiStyles.SetAppFont(Me, Me.Font.SizeInPoints)
        LogStartupStage("language loaded")

        Dim Silent As Boolean = IsSilent()

        Dim s As SplashScreen = Nothing
        If Not Silent Then
            s = New SplashScreen()
            s.Show()
        End If

        Me.Visible = False
        Me.StartPosition = FormStartPosition.CenterScreen

        Me.Translate()

        clipChange = New ClipboardViewer
        clipChange.AssignHandle(Handle)
        clipChange.Install()

        CrearMenus()
        InitWorkbench()
        InitBatchMenu()
        InitQuotaBanner()
        InitFailureBanner()
        InitDownloadAreaLayout()

        'btnCollaborate.Visible = Not Config.HideCollaborateButton
        btnCollaborate.Visible = False ' Lo quitamos... nadie lo usa...
        btnUpdate.Visible = False
        ' RC:状态栏 RAM/Proc 固定 90px 运行时必截断,改自动宽度。
        Try
            RAMProcToolStripStatusLabel.AutoSize = True
        Catch
        End Try

        If Me.WindowState <> FormWindowState.Minimized Then
            Me.IconoMinimizado.Visible = False
        End If

        ' The initial empty view is replaced atomically after background recovery.

        ' Usamos esta librería para pintar la lista de descargas:
        ' http://objectlistview.sourceforge.net/cs/index.html
        DefinirColumnas()
        CaptureQueueTree()
        ApplyNavRoots(replaceObjects:=True)

        ' 左栏总览/快捷入口:必须在 DefinirColumnas→InitNavList 建好 5 个过滤器项之后再建,
        ' 否则 navListBox.Items.Count 还是 0,拿不到正确高度,总览会压在列表上。
        InitNavRail()
        UpdateNavRailOverview()
        ' Apply colors before the first visible frame, including all runtime controls.
        Try
            ApplyCurrentTheme()
        Catch ex As Exception
            Log.WriteError("Failed to apply theme: " & ex.ToString)
        End Try

        DescompresionThrottle.DecompressionPriority = Config.PrioridadDescompresion

        Conexion.PingMega()

        Me.NumeroConexionesMaxima = Config.MaxConexionesGuardadas

        If Config.IniciarConWindows Then
            Configuracion.RegisterInStartup(True) ' Actualizamos con la ruta actual (por si hemos movido el ejecutable de sitio)
        End If

        If Not Silent Then
            s.Close()
            Me.Visible = True
        End If

    End Sub

    ''' <summary>
    ''' F5:mega:// 协议按需注册。已指向当前 exe 时不打扰;否则弹出
    ''' "是 / 否 / 不再提示" 自定义窗体,选择"不再提示"会持久化到配置。
    ''' </summary>
    Private Sub PromptMegaProtocolRegistration()
        Try
            If MegaURIProtocol.IsRegisteredForCurrentExe() Then Return
            If Config.NoMostrarAvisoURI Then Return

            Select Case MegaProtocolPromptForm.ShowPrompt(Me)
                Case MegaProtocolPromptForm.PromptChoice.Register
                    Dim uriRegError As Exception = MegaURIProtocol.RegisterUrlProtocol()
                    If uriRegError IsNot Nothing Then
                        Log.WriteWarning("mega:// protocol registration failed: " & Log.SafeException(uriRegError))
                        MessageBox.Show(Me, Language.GetText("MegaProtocol_RegisterFailed"), Language.GetText("Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    End If
                Case MegaProtocolPromptForm.PromptChoice.NeverAsk
                    Config.NoMostrarAvisoURI = True
                    If Config.LoadErrorConfig = Configuracion.ErrorConfigClass.SinErrores AndAlso Config.CondicionesAceptadas Then Config.GuardarXML(False)
            End Select
        Catch ex As Exception
            Log.WriteError("mega:// protocol prompt failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub Main_Shown(sender As Object, e As System.EventArgs) Handles Me.Shown

        LogStartupStage("shown event")

        Me.Text = InternalConfiguration.ObtenerNombreApp & InternalConfiguration.ObtenerValueFromInternalConfig("VERSION_MEGADOWNLOADER")

        If Config.ConfigUI.AltoVentanaPrincipal > 0 And Config.ConfigUI.AnchoVentanaPrincipal > 0 Then
            Log.WriteDebug("Window size - X: " & Config.ConfigUI.AnchoVentanaPrincipal & " Y:" & Config.ConfigUI.AltoVentanaPrincipal)
            Me.Size = New System.Drawing.Size(Config.ConfigUI.AnchoVentanaPrincipal, _
                                              Config.ConfigUI.AltoVentanaPrincipal)
            Me.StartPosition = FormStartPosition.CenterScreen
            Main_Resize(Nothing, Nothing)
        End If

        ' Centramos la pantalla
        ' http://stackoverflow.com/questions/7892090/how-to-set-winform-start-position-at-top-right
        Dim scr = Screen.FromPoint(Me.Location)
        ClampMainWindowToWorkingArea(scr.WorkingArea)
        Me.Size = New Size(Math.Min(Me.Width, scr.WorkingArea.Width), Math.Min(Me.Height, scr.WorkingArea.Height))
        Me.Location = New Point(scr.WorkingArea.Left + (scr.WorkingArea.Width - Me.Width) \ 2,
                                scr.WorkingArea.Top + (scr.WorkingArea.Height - Me.Height) \ 2)


        If Config.ConfigUI.EstadoLista IsNot Nothing Then
            Log.WriteDebug("Restoring columns")
            If Not ListaDescargas.RestoreState(Config.ConfigUI.EstadoLista) Then
                ' Single-account builds saved ten columns. Restore their layout before adding the identity column.
                ListaDescargas.AllColumns.Remove(queueIdentityColumn)
                ListaDescargas.RestoreState(Config.ConfigUI.EstadoLista)
                ListaDescargas.AllColumns.Add(queueIdentityColumn)
                PlaceQueueIdentityColumn()
                ListaDescargas.RebuildColumns()
            End If
        End If

        ' P0-1 UI:一次性列默认集(开 Progreso%、藏 Descargado、Estado 加宽)。只跑一次,不覆盖用户之后的手动调整。
        If Not Config.ColumnUIDefaultsMigratedV26 Then
            ApplyColumnDefaults()
            Config.ColumnUIDefaultsMigratedV26 = True
            Config.ConfigUI.EstadoLista = ListaDescargas.SaveState
            If Config.LoadErrorConfig = Configuracion.ErrorConfigClass.SinErrores AndAlso Config.CondicionesAceptadas Then Config.GuardarXML(False)
        ElseIf RepairColumnStateIfCorrupted() Then
            ' 坏列状态自愈:持久化曾被拖成 0/上千像素(# 0 + 文件名 0 + 横向滚动条),
            ' 迁移已跑过不会重跑,此处按宽度 sanity 修一次并落盘,用户重启即恢复。
            Config.ConfigUI.EstadoLista = ListaDescargas.SaveState
            If Config.LoadErrorConfig = Configuracion.ErrorConfigClass.SinErrores AndAlso Config.CondicionesAceptadas Then Config.GuardarXML(False)
        End If

        ' The first visual upgrade replaces the old index-based column layout.
        ' Later column-menu choices remain authoritative across restarts.
        If Not Config.WorkbenchColumnsMigrated Then
            ' TreeListView uses its first column for the tree. Move the name to
            ' that slot and migrate the old index-based column state once.
            ApplyColumnDefaults()
            Config.WorkbenchColumnsMigrated = True
            Config.ConfigUI.EstadoLista = ListaDescargas.SaveState
            If Config.LoadErrorConfig = Configuracion.ErrorConfigClass.SinErrores AndAlso Config.CondicionesAceptadas Then Config.GuardarXML(False)
        End If
        ' RestoreState / RebuildColumns can recreate the native list and its header.
        ThemeManager.RefreshListTheme(ListaDescargas)

        If IsSilent() Then
            Me.IconoMinimizado.Text = "MegaDownloader started"
            Me.WindowState = FormWindowState.Minimized
        End If
        If _startupQueueLoading Then
            BeginStartupQueueLoad()
        Else
            ContinueStartupAfterQueueLoad()
        End If
    End Sub

    Private Sub CompleteStartup()
        If _startupReady OrElse _startupCompleting OrElse Cerrando OrElse IsDisposed OrElse
           System.Threading.Volatile.Read(_startupQueueLoading) OrElse Paquete.HasTransientLoadError OrElse Config Is Nothing Then Return
        _startupCompleting = True
        Try
            CompleteStartupCore()
        Finally
            _startupCompleting = False
        End Try
    End Sub

    Private Sub CompleteStartupCore()
        IniciarRecuperacionTransitoria()
        ' Defaults do not represent the user's start, proxy, speed or schedule
        ' preferences. Keep the UI/recovery timer alive without starting workers.
        If Config.LoadTransientError OrElse Config.LoadForbiddenError Then Return
        NotifyRecoveredFromBackupOnce()
        _startupNeedsAttention = False
        If Not CheckMEGAConditions() Then Exit Sub
        CheckVersionStatistics()
        ' B1: 瞬时占用不是"配置损坏"。磁盘文件可能完全完好,此时不得强制弹首次配置
        ' 向导(否则用户保存必失败、关窗即强退);恢复计时器会在锁释放后自动重载。
        If Config.LoadErrorConfig <> Configuracion.ErrorConfigClass.SinErrores AndAlso
           Not Config.LoadTransientError AndAlso Not Config.LoadForbiddenError Then
            Log.WriteWarning("Invalid configuration, opening configuration form.")
            Using frmName As New Configuration
                frmName.MainForm = Me
                frmName.Config = Config
                frmName.RequiereConfiguracion = True
                frmName.ShowDialog(Me)
                ' B1: 降级保存失败已在 Configuration.btnGuardar_Click 里置位并结束向导,
                ' 这里再兜一层,任何情况下都不因"文件被占用"把整个程序关掉。
                If Not frmName.StartupConfigurationSaved AndAlso Not Config.LoadTransientError AndAlso Not Config.LoadForbiddenError Then
                    Log.WriteWarning("Startup cancelled before configuration was saved.")
                    _ForzarCierre = True
                    Me.Close()
                    Return
                End If
            End Using
        End If

        ApplyRuntimeDownloadSettings()
        RestoreMegaAccount()
        If Config.ComenzarDescargando AndAlso Config.DownloadSchedule.AllowsDownload(DateTime.Now) Then
            Me.EstadoAplicacion = TipoEstadoAplicacion.Descargando
        End If
        InitDownloadScheduler()
        Log.WriteInfo("Starting workers")
        bgwComprobarMaxConexiones.WorkerReportsProgress = True
        bgwComprobarMaxConexiones.WorkerSupportsCancellation = True
        bgwActualizadorListaDescargas.WorkerReportsProgress = True
        bgwActualizadorListaDescargas.WorkerSupportsCancellation = True
        bgwActualizadorDatosDisco.WorkerReportsProgress = True
        bgwActualizadorDatosDisco.WorkerSupportsCancellation = True
        AddHandler bgwDescompresor.DoWork, AddressOf DescompresorController.DescompresorController_DoWork
        bgwDescompresor.WorkerReportsProgress = True
        bgwDescompresor.WorkerSupportsCancellation = True
        _descompresorLastStartUtc = DateTime.UtcNow
        _startupReady = True
        Dim updateReminderTimer As New System.Windows.Forms.Timer(Me.components) With {.Interval = 1000}
        AddHandler updateReminderTimer.Tick, AddressOf UpdateReminder_Tick
        updateReminderTimer.Start()
        bgwComprobarMaxConexiones.RunWorkerAsync()
        bgwActualizadorListaDescargas.RunWorkerAsync()
        bgwActualizadorDatosDisco.RunWorkerAsync()
        bgwDescompresor.RunWorkerAsync()

        StartConfiguredWebServers()

        ProcessArgs(Environment.GetCommandLineArgs)
        ProcessDeferredStartupArguments()

        ' Resource statistics must not hold up the first window. Sampling starts on the
        ' existing refresh worker after the Shown handler has finished preparing the UI.
        System.Threading.Volatile.Write(_resourceMonitoringEnabled, 1)
        Log.WriteInfo("Start process finished")
        LogStartupStage("startup ready")
        If _startupQueueCompletion IsNot Nothing Then _startupQueueCompletion.TrySetResult(True)

        ' F5:启动时不再静默写入 mega:// 注册表(行为检测误报的候选触发点)。
        ' 主窗口完成启动后再询问一次，避免阻塞标题栏、队列恢复与首屏初始化。
        If My.MyApplication.Main_Form Is Me AndAlso Not IsSilent() Then
            Me.BeginInvoke(New Action(AddressOf PromptMegaProtocolRegistration))
        End If
    End Sub

    Private Sub ApplyRuntimeDownloadSettings()
        SyncLock Mutex.NumeroConexionesMaxima
            NumeroConexionesMaxima = Config.MaxConexionesGuardadas
        End SyncLock
        DescompresionThrottle.DecompressionPriority = Config.PrioridadDescompresion
    End Sub

    Private Sub StartConfiguredWebServers()
        Dim strErrServidorWeb As String = ServidorWebController.StartWebServer(Me, Me.Config)
        If Not String.IsNullOrEmpty(strErrServidorWeb) Then
            Log.WriteError("Error starting web server: " & strErrServidorWeb)
            If IsSilent() AndAlso Me.WindowState = FormWindowState.Minimized Then
                IconoMinimizado.ShowBalloonTip(5000, Me.Text, Language.GetText("Error starting web server") & ": " & strErrServidorWeb, ToolTipIcon.Error)
            Else
                MessageBox.Show(Language.GetText("Error starting web server") & ": " & strErrServidorWeb, Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End If
        End If
    End Sub

    Private Sub ResumeAfterConfigurationRecovery()
        NotifyRecoveredFromBackupOnce()
        UpdateStartupActionAvailability()
        If Not _startupReady Then
            If IsSilent() AndAlso WindowState = FormWindowState.Minimized AndAlso
               (Not Config.CondicionesAceptadas OrElse Config.LoadErrorConfig <> Configuracion.ErrorConfigClass.SinErrores) Then
                _startupNeedsAttention = True
                IconoMinimizado.ShowBalloonTip(5000, Me.Text, Language.GetText("Startup requires attention. Open the main window to continue."), ToolTipIcon.Warning)
                Return
            End If
            CompleteStartup()
            Return
        End If
        ApplyRuntimeDownloadSettings()
        ServidorWebController.StopWebServer()
        StartConfiguredWebServers()
        scheduleController.Reset()
        ScheduleTick(Nothing, EventArgs.Empty)
    End Sub

    Private Sub NotifyRecoveredFromBackupOnce()
        If Config Is Nothing OrElse Not Config.RecoveredFromBackup OrElse IsDisposed OrElse Disposing Then Return
        Config.RecoveredFromBackup = False
        Try
            ToastForm.ShowToast(Me, Language.GetText("Config_LoadRecoveredFromBackup"))
        Catch ex As Exception
            Log.WriteWarning("Could not show backup-recovery notice: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>B1/B2: 启动降级后每秒尝试一次重载,并在状态栏持续提示。
    ''' 计时器由消息泵驱动、只在未恢复期间运行,不触碰 430ms 下载刷新主循环。</summary>
    Private Function HayCargaBloqueada() As Boolean
        Return (Config IsNot Nothing AndAlso (Config.LoadTransientError OrElse Config.LoadForbiddenError)) OrElse
               Paquete.HasTransientLoadError OrElse
               StreamingLibraryManager.HasPendingRecovery()
    End Function

    Private Sub IniciarRecuperacionTransitoria()
        ' The streaming library instance is created lazily on first use, so a lock on
        ' that file can be detected *after* startup. Keep a 1s heartbeat (three cheap
        ' boolean reads) instead of only arming the timer when startup already saw a
        ' degraded source; the tick stops it while the form is closing.
        If _recoveryTimer Is Nothing Then
            _recoveryTimer = New System.Windows.Forms.Timer()
            _recoveryTimer.Interval = 1000
            AddHandler _recoveryTimer.Tick, AddressOf RecuperacionTransitoria_Tick
        End If
        If HayCargaBloqueada() Then
            MostrarAvisoCargaBloqueada()
            Log.WriteWarning("Startup data is degraded by a transient file lock; automatic recovery is active.")
        End If
        If Not _recoveryTimer.Enabled Then _recoveryTimer.Start()
    End Sub

    Private Sub MostrarAvisoCargaBloqueada()
        Try
            If _recoveryStatusLabel Is Nothing Then
                _recoveryStatusLabel = New System.Windows.Forms.ToolStripStatusLabel()
                _recoveryStatusLabel.Name = "RecoveryStatusLabel"
                _recoveryStatusLabel.ForeColor = Drawing.Color.OrangeRed
                StatusStrip1.Items.Add(_recoveryStatusLabel)
            End If
            ' 损坏与被占用是两回事:前者不会"文件释放后自动恢复",照抄占用文案会让用户白等。
            ' 媒体库保存暂停重试同理:非瞬时失败不会因等锁释放而变好,要直说。
            If Paquete.HasCorruptLoadError Then
                _recoveryStatusLabel.Text = Language.GetText("Queue_LoadCorruptWarning")
            ElseIf StreamingLibraryManager.HasCorruptLoadError() Then
                _recoveryStatusLabel.Text = Language.GetText("StreamingLibrary_LoadCorruptWarning")
            ElseIf StreamingLibraryManager.HasSuspendedSave() Then
                _recoveryStatusLabel.Text = Language.GetText("StreamingLibrary_SaveSuspended")
            ElseIf Config IsNot Nothing AndAlso Config.LoadForbiddenError Then
                _recoveryStatusLabel.Text = Language.GetText("Config_LoadForbiddenWarning")
            Else
                _recoveryStatusLabel.Text = Language.GetText("Config_LoadLockedWarning")
            End If
        Catch ex As Exception
            Log.WriteError("Showing transient-lock banner failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub ReplayPendingClipboardIfPossible()
        If _clipboardPromptBusy OrElse String.IsNullOrEmpty(_pendingClipboardText) Then Return
        If IsFormAlreadyOpen(GetType(PantallaMsg)) IsNot Nothing OrElse
           IsFormAlreadyOpen(GetType(ELCForm)) IsNot Nothing OrElse
           IsFormAlreadyOpen(GetType(EncodeLinksForm)) IsNot Nothing Then Return
        Dim inbox As AddLinks = TryCast(IsFormAlreadyOpen(GetType(AddLinks)), AddLinks)
        If inbox IsNot Nothing AndAlso inbox.ContainsFocus Then Return
        Dim text As String = _pendingClipboardText
        Dim extract As Boolean = _pendingClipboardExtraer
        _pendingClipboardText = Nothing
        _clipboardPromptBusy = True
        Try
            ComprobarYAgregarLinks(text, extract, False, True)
        Finally
            _clipboardPromptBusy = False
        End Try
    End Sub

    Private Async Sub RecuperacionTransitoria_Tick(sender As Object, e As EventArgs)
        If Cerrando OrElse IsDisposed Then
            If _recoveryTimer IsNot Nothing Then _recoveryTimer.Stop()
            Return
        End If
        If _recoveryBusy Then Return
        _recoveryBusy = True
        Try
            If HayCargaBloqueada() Then MostrarAvisoCargaBloqueada()
            Dim configRecovered As Boolean = False
            Dim queueRecovered As Boolean = False
            Dim libraryRecovered As Boolean = False

            If Config IsNot Nothing AndAlso Config.LoadTransientError Then
                configRecovered = Await System.Threading.Tasks.Task.Run(Function() Config.TryRecoverFromTransientLock())
                If Cerrando OrElse IsDisposed Then Return
                If configRecovered Then
                    ' Final fix: the startup language was picked from the default
                    ' config (Idioma="auto"). CargaXMLInterno(True) restores the
                    ' persisted Idioma, but the static language packs and every
                    ' translated label were still the degraded ones. Re-initialise
                    ' and re-translate once, so the settings dialog and the UI agree.
                    Try
                        Language.InitLanguage(Config.Idioma)
                        Me.Translate()
                    Catch ex As Exception
                        Log.WriteError("Language refresh after config recovery failed: " & Log.SafeException(ex))
                    End Try
                    Try
                        ApplyCurrentTheme()
                    Catch ex As Exception
                        Log.WriteError("Theme refresh after config recovery failed: " & Log.SafeException(ex))
                    End Try
                End If
            End If

            If Not System.Threading.Volatile.Read(_startupQueueLoading) AndAlso Paquete.HasTransientLoadError Then
                Dim real As Generic.List(Of Paquete) = Await System.Threading.Tasks.Task.Run(Function() Paquete.TryReloadAfterTransientLock())
                If Cerrando OrElse IsDisposed Then
                    Paquete.DisposeLoadedQueue(real)
                    Return
                End If
                If real IsNot Nothing Then
                    SyncLock Mutex.ListaDescargas
                        ' 降级期间队列从空开始,当前列表里的都是用户新建的任务;
                        ' 追加到真实队列之后,避免恢复动作把新任务静默丢掉。
                        If ListaPaquetes IsNot Nothing Then real.AddRange(ListaPaquetes)
                        ListaPaquetes = real
                        ' Final fix: keep write protection armed until the merged list
                        ' is the live queue. Releasing it inside TryReload... let the
                        ' 250ms disk worker persist the incomplete degraded queue and
                        ' rotate the freshly recovered queue into .bak.
                        Paquete.CommitTransientRecovery()
                    End SyncLock
                    RefreshListaDescargas(True)
                    ClearStartupQueueBanner()
                    ListaDescargas.EmptyListMsg = Language.GetText("OLV_EmptyList")
                    UpdateStartupActionAvailability()
                    queueRecovered = True
                End If
            End If

            If StreamingLibraryManager.HasPendingRecovery() Then
                libraryRecovered = Await System.Threading.Tasks.Task.Run(Function() StreamingLibraryManager.TryRecoverPending())
                If Cerrando OrElse IsDisposed Then Return
            End If

            If configRecovered Then
                ResumeAfterConfigurationRecovery()
                If queueRecovered AndAlso _startupReady Then ProcessDeferredStartupArguments()
            ElseIf queueRecovered Then
                If _startupReady Then
                    ProcessDeferredStartupArguments()
                Else
                    ContinueStartupAfterQueueLoad()
                End If
            End If

            If configRecovered OrElse queueRecovered OrElse libraryRecovered Then
                Log.WriteInfo("On-disk application data was recovered.")
            End If

            ' Only celebrate once, when every degraded source is healthy again:
            ' config/queue/library often unlock on different ticks, and showing a
            ' toast per source produced a stack of identical notifications.
            ' The banner is a natural one-shot latch (it is removed here).
            If Not HayCargaBloqueada() AndAlso _recoveryStatusLabel IsNot Nothing Then
                ToastForm.ShowToast(Me, Language.GetText("Config_LoadRecovered"))
                StatusStrip1.Items.Remove(_recoveryStatusLabel)
                _recoveryStatusLabel.Dispose()
                _recoveryStatusLabel = Nothing
                Log.WriteInfo("Transient file lock recovery finished; writes are enabled again.")
            End If
            Try
                ReplayPendingClipboardIfPossible()
            Catch ex As Exception
                Log.WriteWarning("Pending clipboard replay failed: " & Log.SafeException(ex))
            End Try
        Catch ex As Exception
            Log.WriteError("Transient load recovery tick failed: " & Log.SafeException(ex))
        Finally
            _recoveryBusy = False
        End Try
    End Sub

    Private Sub Main_FirstPaint(sender As Object, e As PaintEventArgs) Handles Me.Paint
        If _firstPaintLogged Then Return
        _firstPaintLogged = True
        LogStartupStage("first main window paint")
    End Sub

    Private Sub Translate()
        Me.Text = "MegaDownloader"
        Me.OlvColumnVelocidad.Text = Language.GetText("Speed")
        Me.OlvColumnEDT.Text = Language.GetText("Estimated")
        Me.OlvColumnProgreso.Text = Language.GetText("Progress")
        Me.OlvColumnProgresoPorc.Text = Language.GetText("Progress %")
        Me.OlvColumnEstado.Text = Language.GetText("Status")
        queueIdentityColumn.Text = Language.GetText("DownloadIdentity")
        Me.OlvColumnTamano.Text = Language.GetText("Size")
        Me.OlvColumnDescargado.Text = Language.GetText("Downloaded")
        Me.OlvColumnNombre.Text = Language.GetText("Name")
        Me.OlvColumnRestante.Text = Language.GetText("Remaining")
        Me.ListaDescargas.EmptyListMsg = Language.GetText("OLV_EmptyList")
        Me.detailGroup.Text = Language.GetText("Detail_Title")
        ApplyNavListColors()
        UpdateNavRailTexts()
        UpdateNavCounts()
        UpdateDetailPanel()
        Me.AbrirEnCarpetaToolStripMenuItem.Text = Language.GetText("Open directory")
        Me.SubirPrioridadMenuItem.Text = Language.GetText("Increase priority")
        Me.BajarPrioridadMenuItem.Text = Language.GetText("Decrease priority")
        Me.PausarStripMenuItem.Text = Language.GetText("Pause")
        Me.ForceDownloadStripMenuItem.Text = Language.GetText("Force download")
        Me.EliminarMenuItem.Text = Language.GetText("Delete from list")
        Me.EliminarYBorrarMenuItem.Text = Language.GetText("Delete from list and disk")
        Me.VerErrorToolStripMenuItem.Text = Language.GetText("See error")
        Me.VerLinksToolStripMenuItem.Text = Language.GetText("See links")
        Me.VerLinksDescToolStripMenuItem.Text = Language.GetText("See links + desc")
        Me.OcultarEnlacesImagenMenuItem.Text = Language.GetText("Hide links inside an image")
        Me.ResetToolStripMenuItem.Text = Language.GetText("Reset")
        Me.VerProgresoDescompresionToolStripMenuItem.Text = Language.GetText("See decompression progress")
        Me.PropiedadesToolStripMenuItem.Text = Language.GetText("Properties")
        Me.AgregarLinksToolStripMenuItem.Text = Language.GetText("Add links")
        Me.LimpiarCompletados2ToolStripMenuItem.Text = Language.GetText("Clean completed")
        Me.LimpiarCompletadosToolStripMenuItem.Text = Language.GetText("Clean completed")
        Me.AbrirToolStripMenuItem1.Text = Language.GetText("Open")
        Me.AgregarLinkStripMenuItem.Text = Language.GetText("Add link")
        Me.CerrarToolStripMenuItem.Text = Language.GetText("Close")
        Me.ToolTipBotones.SetToolTip(Me.btnConfig, Language.GetText("Configuration"))
        Me.ToolTipBotones.SetToolTip(Me.btnPlay, Language.GetText("Start downloads"))
        Me.ToolTipBotones.SetToolTip(Me.btnCollaborate, Language.GetText("Collaborate"))
        Me.ToolTipBotones.SetToolTip(Me.btnPause, Language.GetText("Pause downloads"))
        Me.ToolTipBotones.SetToolTip(Me.btnStop, Language.GetText("Stop downloads"))
        Me.ToolTipBotones.SetToolTip(Me.btnAddLink, Language.GetText("Add links"))
        Me.ToolTipBotones.SetToolTip(Me.btnUpdate, Language.GetText("New version do you want to download it?"))
        ' P0-2 UI:工具栏文字化,短键缺失时回退显示英文原文(Language.GetText 三级回退)
        Me.btnPlay.Text = Language.GetText("Start")
        Me.btnPause.Text = Language.GetText("Pause")
        Me.btnStop.Text = Language.GetText("Stop")
        Me.btnAddLink.Text = Language.GetText("Add")
        Me.btnUpdate.Text = Language.GetText("Update")
        Me.StatusToolStripStatusLabel.Text = Language.GetText("Status: -")
        Me.RAMProcToolStripStatusLabel.Text = Language.GetText("RAM Proc Empty")
        UpdateBatchMenuTexts()
        UpdateQuotaBannerTexts()
        ApplyQuotaBannerTheme()
        UpdateWorkbenchTexts()
    End Sub



    ''' <summary>
    ''' P2-7:顶部菜单条由经典 MainMenu 换成 MenuStrip。
    ''' 经典 MainMenu 的条带由操作系统按系统菜单色绘制(实测:即便把每个 MenuItem 的
    ''' OwnerDraw 置 True,条带仍是 F0F0F0 的系统亮色),它既不是 ToolStrip、也不在
    ''' Controls 树里,ThemeManager 的四类覆盖(ToolStrip 渲染器 / Controls 递归 /
    ''' ContextMenuStrip / ToolTip)全都够不着它 → 深色主题下顶部是一条明显亮带。
    ''' MenuStrip 走 ToolStripManager.Renderer + ThemeColorTable,随主题自动换肤。
    ''' </summary>
    Private Sub CrearMenus()
        If MainMenuStrip IsNot Nothing Then
            Dim previous = MainMenuStrip
            MainMenuStrip = Nothing
            Controls.Remove(previous)
            previous.Dispose()
        End If
        Dim menuPrincipal As New MenuStrip With {.AutoSize = False, .CanOverflow = False, .Font = Me.Font}
        Me.MainMenuStrip = menuPrincipal
        menuPrincipal.Name = "MenuPrincipal"
        menuPrincipal.Dock = DockStyle.Top

        Dim Archivo As New ToolStripMenuItem(Language.GetText("&File"))

        Dim OpenELC As New ToolStripMenuItem(Language.GetText("Open &ELC"))
        AddHandler (OpenELC.Click), AddressOf OpenDLC_Click

        Dim Salir As New ToolStripMenuItem(Language.GetText("E&xit"))
        AddHandler (Salir.Click), AddressOf CerrarToolStripMenuItem_Click

        Archivo.DropDownItems.Add(OpenELC)
        Archivo.DropDownItems.Add(New ToolStripSeparator())
        Archivo.DropDownItems.Add(Salir)
        menuPrincipal.Items.Add(Archivo)

        ''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''

        Dim ColaExtraccion As New ToolStripMenuItem(Language.GetText("See extraction &queue"))
        AddHandler (ColaExtraccion.Click), AddressOf VerDescompresor_Click

        Dim Configuracion As New ToolStripMenuItem(Language.GetText("&Configuration"))
        AddHandler (Configuracion.Click), AddressOf btnConfig_Click

        Dim VerLogs As New ToolStripMenuItem(Language.GetText("See lo&gs"))
        AddHandler (VerLogs.Click), AddressOf VerLogs_Click

        Dim CodificarEnlaces As New ToolStripMenuItem(Language.GetText("Encode lin&ks"))
        AddHandler (CodificarEnlaces.Click), AddressOf CodificarEnlaces_Click

        Dim GenerateELC As New ToolStripMenuItem(Language.GetText("Generat&e ELC"))
        AddHandler (GenerateELC.Click), AddressOf GenerateELC_Click

        Dim Stegano As New ToolStripMenuItem(Language.GetText("Steganograph&y"))

        Dim Opciones As New ToolStripMenuItem(Language.GetText("&Options"))

        Opciones.DropDownItems.Add(CodificarEnlaces)
        Opciones.DropDownItems.Add(GenerateELC)
        Opciones.DropDownItems.Add(Stegano)
        Opciones.DropDownItems.Add(New ToolStripSeparator())
        Opciones.DropDownItems.Add(ColaExtraccion)
        Opciones.DropDownItems.Add(VerLogs)
        scheduleMenuItem = New ToolStripMenuItem(Language.GetText("Schedule_Title"))
        AddHandler scheduleMenuItem.Click, AddressOf OpenDownloadSchedule
        Opciones.DropDownItems.Add(scheduleMenuItem)
        Opciones.DropDownItems.Add(New ToolStripSeparator())
        Opciones.DropDownItems.Add(Configuracion)
        menuPrincipal.Items.Add(Opciones)

        ''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''

        Dim CreateStegano As New ToolStripMenuItem(Language.GetText("&Hide links inside an image"))
        AddHandler (CreateStegano.Click), AddressOf CreateStegano_Click
        Dim UseStegano As New ToolStripMenuItem(Language.GetText("&Retrieve links from an image"))
        AddHandler (UseStegano.Click), AddressOf UseStegano_Click

        Stegano.DropDownItems.Add(CreateStegano)
        Stegano.DropDownItems.Add(UseStegano)

        ''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''

        Dim VerStreaming As New ToolStripMenuItem(Language.GetText("Watch &Online"))
        AddHandler (VerStreaming.Click), AddressOf VerStreaming_Click

        Dim LibraryManager As New ToolStripMenuItem(Language.GetText("Manage Streaming &Library"))
        AddHandler (LibraryManager.Click), AddressOf LibraryManager_Click

        Dim SeeLibraryManager As New ToolStripMenuItem(Language.GetText("See Streaming &Library"))
        AddHandler (SeeLibraryManager.Click), AddressOf SeeLibraryManager_Click

        Dim Streaming As New ToolStripMenuItem(Language.GetText("&Streaming"))
        Streaming.DropDownItems.Add(VerStreaming)
        Streaming.DropDownItems.Add(New ToolStripSeparator())
        Streaming.DropDownItems.Add(SeeLibraryManager)
        Streaming.DropDownItems.Add(LibraryManager)
        menuPrincipal.Items.Add(Streaming)


        ''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''''

        Dim FAQ As New ToolStripMenuItem(Language.GetText("FA&Q"))
        AddHandler (FAQ.Click), AddressOf FAQ_Click

        Dim About As New ToolStripMenuItem(Language.GetText("&About"))
        AddHandler (About.Click), AddressOf About_Click

        Dim CheckUpdates As New ToolStripMenuItem(Language.GetText("Chec&k for updates"))
        AddHandler (CheckUpdates.Click), AddressOf CheckUpdates_Click

        Dim Ayuda As New ToolStripMenuItem(Language.GetText("&Help"))
        Ayuda.DropDownItems.Add(CheckUpdates)
        Ayuda.DropDownItems.Add(New ToolStripSeparator())
        Ayuda.DropDownItems.Add(FAQ)
        Ayuda.DropDownItems.Add(New ToolStripSeparator())
        Ayuda.DropDownItems.Add(About)
        menuPrincipal.Items.Add(Ayuda)

        ' 挂到窗体上:两条都不用 Dock,改为显式坐标。
        ' 此前菜单条与工具栏都靠 Dock=Top,上下关系由"Controls 索引越大越先停靠"这条
        ' 未文档化的规则决定 —— 顺序一反,菜单条就停到工具栏下面,压住下载区顶部
        ' (用户实测到的"顶栏挡住下面主窗口 UI")。现在几何一次写死,与停靠顺序无关。
        menuPrincipal.Dock = DockStyle.None
        Me.Controls.Add(menuPrincipal)
        menuPrincipal.Anchor = AnchorStyles.Top Or AnchorStyles.Left Or AnchorStyles.Right
        LayoutMainMenu()

        ' 工具栏紧接菜单条之下;宽度靠 Anchor 跟随,高度沿用设计器里的 40。
        ' 下载区 LayoutDownloadArea() 用 TableLayoutPanel1.Bottom 起算,无需手工偏移。
        If Not workbenchReady AndAlso TableLayoutPanel1 IsNot Nothing Then
            TableLayoutPanel1.Dock = DockStyle.None
            TableLayoutPanel1.Location = New Point(0, menuPrincipal.Height)
            TableLayoutPanel1.Width = Me.ClientSize.Width
            TableLayoutPanel1.Anchor = AnchorStyles.Top Or AnchorStyles.Left Or AnchorStyles.Right
        End If

        Me.PerformLayout()
        If workbenchReady Then LayoutDownloadArea()
    End Sub

    Private Sub LayoutMainMenu()
        Dim menu = MainMenuStrip
        If menu Is Nothing OrElse menu.IsDisposed Then Return
        Dim scale As Single = GetUiScale()
        Dim height As Integer = Math.Max(CInt(30 * scale), Font.Height + CInt(8 * scale))
        menu.AutoSize = False
        menu.Padding = New Padding(CInt(8 * scale), CInt(2 * scale), CInt(8 * scale), CInt(2 * scale))
        menu.SetBounds(0, 0, ClientSize.Width, height)
        menu.PerformLayout()
    End Sub

    Private Function IsSilent() As Boolean
        Dim args As String() = Environment.GetCommandLineArgs()
        If args IsNot Nothing Then
            For Each arg As String In args
                If arg = "-silent" Then
                    Return True
                End If
            Next
        End If
        Return False
    End Function

    Private Sub CheckVersionStatistics()
        ' P3-14: 此前用 Double.TryParse 解析 "2.5.7" —— 带两个小数点的版本号必然解析失败,
        ' VersionActual 保持 0;而 Config.VersionConfig 缺省也是 "0",
        ' 于是 0 > 0 恒假,PingNewVersion() 永远到不了(版本统计上报形同虚设)。
        ' 2.5.0 时代 VERSION_UPDATE 写的是 "2.5"(恰好能被 Double 解析),2.5.7 改成
        ' "2.5.7" 之后这条链就断了;更新检查本身用 System.Version,不受影响。
        ' 改为与 Updater 同一套 System.Version 比较:先规整成四段再逐段比。
        ' 旧配置里存的 "0" 视为"从未记录过",任何真实版本号都应触发一次上报。
        Dim versionActual As System.Version = Nothing
        If Not System.Version.TryParse( _
                Updater.NormalizeVersionString(InternalConfiguration.ObtenerValueFromInternalConfig("VERSION_UPDATE")), _
                versionActual) Then
            Log.WriteWarning("Could not parse VERSION_UPDATE; version statistics ping skipped.")
            Return
        End If

        Dim ultimaVersion As System.Version = Nothing
        If Not System.Version.TryParse(Updater.NormalizeVersionString(Config.VersionConfig), ultimaVersion) Then
            ultimaVersion = New System.Version(0, 0, 0, 0)
        End If

        If versionActual > ultimaVersion Then
            Config.VersionConfig = versionActual.ToString()

            ' Hitcount new user of this version
            Conexion.PingNewVersion()
        End If
    End Sub

    Private Function CheckMEGAConditions() As Boolean
        ' Final fix: on a transient lock the on-disk terms state is simply unknown.
        ' Asking again (and forcing a close on "No") would replace a perfectly good
        ' config with defaults; the recovery timer reloads the persisted value.
        If Not Config.CondicionesAceptadas AndAlso Not Config.LoadTransientError AndAlso Not Config.LoadForbiddenError Then
            If MessageBox.Show(
                Language.GetText("Accept terms of use"),
                Language.GetText("Terms of use"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information,
                MessageBoxDefaultButton.Button3,
                0,
                InternalConfiguration.ObtenerValueFromInternalConfig("MEGA_TERMS"),
                "") <> Windows.Forms.DialogResult.Yes Then
                _ForzarCierre = True
                Me.Close()

                Return False
            Else
                ' Hitcount new user app
                Conexion.PingNewUser()
            End If
        End If
        Config.CondicionesAceptadas = True
        Return True
    End Function

#End Region

#Region "Cierre del formulario"
    Private Cerrando As Boolean = False
    Private Sub Main_FormClosed(sender As Object, e As System.Windows.Forms.FormClosedEventArgs) Handles Me.FormClosed
        ' 第19项:置位必须在 DoEvents 之前,否则泵出的托盘点击会复活窗口
        Cerrando = True
        If _settingsForm IsNot Nothing AndAlso Not _settingsForm.IsDisposed Then
            _settingsForm.Dispose()
            _settingsForm = Nothing
        End If
        CancelStartupQueueLoad()
        Application.DoEvents()

        Dim Crono As Date = Now

        Log.WriteInfo("Closing, cancelling workers")

        ' 1) Stop accepting new work via Web/Streaming
        Log.WriteInfo("Stopping web server")
        ServidorWebController.StopWebServer()

        ' 2) Cancel background workers and extraction
        If _startupReady Then
            bgwActualizadorListaDescargas.CancelAsync()
            bgwComprobarMaxConexiones.CancelAsync()
            bgwActualizadorDatosDisco.CancelAsync()
            bgwDescompresor.CancelAsync()
        End If
        Try
            DescompresorController.GetController.RequestCancel()
        Catch ex As Exception
            Log.WriteError("Shutdown: DescompresorController.RequestCancel failed: " & ex.ToString)
        End Try

        ' 3) Stop downloads and wait
        Log.WriteInfo("Cancelling downloads")
        PararDescargaFicheros()
        If _startupReady Then EsperarParadaDescargasYWorkers()

        ' 4) Atomic-ish persistence before releasing UI lists
        Log.WriteInfo("Saving download list")
        If _startupReady Then GuardarFicheroDescargas()

        If Me.WindowState <> FormWindowState.Minimized Then
            Me.Config.ConfigUI.AnchoVentanaPrincipal = Me.Width
            Me.Config.ConfigUI.AltoVentanaPrincipal = Me.Height
        End If
        If _startupReady Then
            Me.Config.ConfigUI.EstadoLista = Me.ListaDescargas.SaveState
            Me.Config.GuardarXML(False)
        End If

        ' 5) Release list/UI resources
        ListaDescargas.ClearObjects()
        ListaDescargas.Dispose()

        ' Esto es solo para mostrar la imagen y que no parpadee xD
        If Now.Subtract(Crono).TotalMilliseconds < 500 Then
            System.Threading.Thread.Sleep(500)
        End If

        Log.WriteError("Closing MegaDownloader, bye bye!" & vbNewLine)

        Log.Flush(True)

        ' Liberamos resto de recursos
        IconoMinimizado.Dispose()
        ' 先 Uninstall 取消剪贴板监听,再 DestroyHandle 释放窗口句柄。
        ' 原顺序反了会导致监听器在句柄已销毁后仍触发一次回调引发异常。
        clipChange.Uninstall()
        clipChange.DestroyHandle()

        System.Windows.Forms.Application.Exit()

    End Sub

    Private _ForzarCierre As Boolean = False
    Private Sub Main_FormClosing(sender As Object, e As System.Windows.Forms.FormClosingEventArgs) Handles Me.FormClosing

        Dim msjCerrar As String = Language.GetText("Do you want to exit?")
        Dim comp As DescompresorController = DescompresorController.GetController
        If comp.Ocupado Then
            msjCerrar = Language.GetText("Files extracting, corruption danger") & vbNewLine & _
                        msjCerrar
        End If

        If e.CloseReason = CloseReason.UserClosing And Not _ForzarCierre AndAlso MessageBox.Show(msjCerrar, Language.GetText("Close"), MessageBoxButtons.YesNo) = DialogResult.No Then
            e.Cancel = True
        Else
            ' 第19项:进入关闭流程即置 Cerrando(此前要到 FormClosed 才置)。
            ' 关闭等待循环里的 DoEvents 会派发托盘点击/Resize,把窗口重新显示出来;
            ' 先置位后,RestaurarVentana/Resize 的守卫就能拦住"关机期复活"。
            Cerrando = True
            CancelStartupQueueLoad()
            Me.Visible = False
            Dim ventanaCerrando As New Cerrando
            ventanaCerrando.lblMensaje.Text = Language.GetText("Closing please wait")
            ventanaCerrando.Show()
        End If
    End Sub
    Private Sub CerrarToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles CerrarToolStripMenuItem.Click
        Me.Close()
    End Sub

    Private Sub VerDescompresor_Click(sender As System.Object, e As System.EventArgs)
        If Main.IsFormAlreadyOpen(GetType(Descompresor)) Is Nothing Then
            Dim frmName As New Descompresor
            frmName.Show()
        End If
    End Sub


    Private Sub OpenDLC_Click(sender As System.Object, e As System.EventArgs)

        If DLCProcessing Then
            MessageBox.Show(Language.GetText("There is a DLC being processed, please wait"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If

        Dim Examinar As New OpenFileDialog
        Examinar.CheckFileExists = True
        Examinar.Filter = Language.GetText("ELC") & " (*.elc)|*.elc|" & Language.GetText("DLC") & " (discontinued) (*.dlc)|*.dlc"
        Examinar.Multiselect = False

        Dim DLCPath As String = String.Empty
        If Examinar.ShowDialog = Windows.Forms.DialogResult.OK Then
            DLCPath = Examinar.FileName
        End If
        Examinar.Dispose()

        AddDLC(DLCPath)

    End Sub

#End Region

#Region "Pintado del formulario"



    Private Sub Main_Resize(sender As Object, e As System.EventArgs) Handles Me.Resize

        ' Minimizamos
        If Me.WindowState = FormWindowState.Minimized Then
            Me.IconoMinimizado.Visible = True
            Me.Visible = False
            Me.IconoMinimizado.ShowBalloonTip(5000, Me.Text, Me.IconoMinimizado.Text, Nothing)
        Else
            ' 第19项:关机期 DoEvents 泵出的 Resize 不得把已隐藏的窗口重新显示
            If Not Cerrando Then
                Me.IconoMinimizado.Visible = False
                ' Resizing is also raised during construction and DPI layout.
                ' Startup and tray restoration own visibility explicitly; showing
                ' here can re-enter Load and rebuild the entire workbench.
            End If
        End If
        LayoutDownloadArea()
    End Sub

    Private Sub RestaurarVentana()
        ' 第19项:关机期 DoEvents 会把托盘点击派发进来,复活已隐藏的窗口。
        ' 守卫范式同 SetStatusBar/后台 worker(:3228 一带)。
        If Cerrando OrElse _ForzarCierre OrElse Me.IsDisposed OrElse Me.Disposing Then Exit Sub
        If Me.WindowState = FormWindowState.Minimized Then
            Me.Visible = True
            Me.IconoMinimizado.Visible = False
            Me.WindowState = FormWindowState.Normal
        End If
        If _startupNeedsAttention Then CompleteStartup()
    End Sub

    Friend Sub ActivateExistingInstance()
        If _startupNeedsAttention Then RestaurarVentana()
        If Cerrando OrElse _ForzarCierre OrElse IsDisposed OrElse Disposing Then Return
        ' 最小化到托盘时窗口是 Visible=False：单靠 Activate() 不会让它重新出现，
        ' 再次双击程序/快捷方式看起来就像"启动没反应"。
        If Not Visible OrElse WindowState = FormWindowState.Minimized Then RestaurarVentana()
        If Visible Then Activate()
    End Sub


    Private Sub AbrirToolStripMenuItem1_Click(sender As System.Object, e As System.EventArgs) Handles AbrirToolStripMenuItem1.Click
        RestaurarVentana()
    End Sub


    Private Sub IconoMinimizado_DoubleClick(sender As Object, e As System.EventArgs) Handles IconoMinimizado.DoubleClick
        RestaurarVentana()
    End Sub
    Private Sub IconoMinimizado_Click(sender As Object, e As System.EventArgs) Handles IconoMinimizado.Click
        If TypeOf (e) Is System.Windows.Forms.MouseEventArgs Then
            If CType(e, System.Windows.Forms.MouseEventArgs).Button = Windows.Forms.MouseButtons.Left Then
                RestaurarVentana()
            End If
        End If
    End Sub


#End Region

#Region "Columnas del ListView"

    Private ReadOnly queueIdentityColumn As New BrightIdeasSoftware.OLVColumn With {.Name = "QueueDownloadIdentity", .Width = 124}
    Private ReadOnly queueIdentityMenu As New ToolStripMenuItem With {.Name = "ChangeDownloadIdentity"}

    Private Sub PlaceQueueIdentityColumn()
        Dim position = OlvColumnEstado.DisplayIndex + 1
        For Each column In ListaDescargas.AllColumns
            If column IsNot queueIdentityColumn AndAlso column.IsVisible AndAlso column.DisplayIndex >= position Then
                column.LastDisplayIndex = column.DisplayIndex + 1
            End If
        Next
        queueIdentityColumn.LastDisplayIndex = position
    End Sub

    Private Shared Function QueueDownloadIdentityText(email As String) As String
        If String.IsNullOrEmpty(email) Then Return Language.GetText("MegaAccount_Anonymous")
        Dim status = MegaAccountService.Current.GetStatus(email)
        Dim caption = "MEGA · " & If(String.IsNullOrEmpty(status.DisplayName), email, status.DisplayName)
        Dim availability = QueueAccountAvailability(status)
        If availability <> "" Then caption = availability & " · " & caption
        If status.Remember Then caption &= " · " & Language.GetText("MegaAccount_Remembered")
        Return caption
    End Function

    Private Shared Function QueueAccountAvailability(status As MegaAccountService.Status) As String
        If status.Connecting Then Return Language.GetText("MegaAccount_Connecting")
        If String.IsNullOrEmpty(status.Email) Then Return Language.GetText("MegaAccount_Removed")
        Return If(status.SignedIn, "", MegaAccountForm.Summary(status))
    End Function

    Private Function QueueDownloadIdentity(ele As IDescarga) As String
        Dim file = TryCast(ele, Fichero)
        If file IsNot Nothing Then Return QueueDownloadIdentityText(file.EffectiveMegaAccountEmail)
        Dim package = TryCast(ele, Paquete)
        If package Is Nothing Then Return ""
        Dim files As Fichero() = GetQueueViewFiles(package)
        If files.Length = 0 Then Return ""
        Dim email = files(0).EffectiveMegaAccountEmail
        For Each child In files
            If Not String.Equals(child.EffectiveMegaAccountEmail, email, StringComparison.OrdinalIgnoreCase) Then Return Language.GetText("MegaAccount_MixedIdentities")
        Next
        Return QueueDownloadIdentityText(email)
    End Function

    ''' <summary>
    ''' Define el comportamiento de las columnas del listview
    ''' </summary>
    ''' <remarks></remarks>
    Private Sub DefinirColumnas()
        ListaDescargas.TreeColumnRenderer = New QueueTreeRenderer()
        Dim IndiceColumnaPrioridad As Integer = 1
        Dim IndiceColumnaNombre As Integer = 0
        Dim IndiceColumnaDescargado As Integer = 2
        Dim IndiceColumnaTamano As Integer = 3
        Dim IndiceColumnaEstado As Integer = 4
        Dim IndiceColumnaPorcentajeTexto As Integer = 5
        Dim IndiceColumnaPorcentaje As Integer = 6
        Dim IndiceColumnaVelocidad As Integer = 7
        Dim IndiceColumnaEDT As Integer = 8
        Dim IndiceColumnaRestante As Integer = 9



        ListaDescargas.PrimarySortColumn = ListaDescargas.AllColumns(IndiceColumnaPrioridad)

        ListaDescargas.SortGroupItemsByPrimaryColumn = True


        Dim ColPrioridad As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaPrioridad))
        ColPrioridad.AspectGetter = Function(ele As IDescarga)
                                        Return ele.DescargaPrioridad
                                    End Function

        Dim ColNombre As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaNombre))
        ColNombre.AspectGetter = Function(ele As IDescarga)
                                     If TypeOf ele Is Fichero Then
                                         Dim ficN As Fichero = CType(ele, Fichero)
                                         Dim relN As String = If(ficN.RutaRelativa, String.Empty)
                                         If Not ficN.DescargaProcesada Then
                                             ' 验名前 NombreFichero 是整串 URL,先显示短 FileID,验完自动刷出真名
                                             Dim fidN As String = ""
                                             Try
                                                 fidN = ficN.FileID
                                             Catch
                                                 fidN = ""
                                             End Try
                                             If Not String.IsNullOrEmpty(fidN) Then Return System.IO.Path.Combine(relN, fidN)
                                         End If
                                         Dim nmN As String = ""
                                         Try
                                             nmN = ele.DescargaNombre
                                         Catch
                                             nmN = ""
                                         End Try
                                         If String.IsNullOrEmpty(nmN) Then Return relN
                                         Return System.IO.Path.Combine(relN, nmN)
                                     Else
                                         Return ele.DescargaNombre
                                     End If

                                 End Function

        Dim ColDescargado As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaDescargado))
        ColDescargado.AspectGetter = Function(ele As IDescarga)
                                         Dim tamano As Decimal = ele.DescargaTamanoBytes
                                         If tamano = 0 Then Return CDec(-1)
                                         Return Math.Ceiling(ele.DescargaPorcentaje * tamano / 100)
                                     End Function
        ListaDescargas.AllColumns(IndiceColumnaDescargado).AspectToStringConverter = Function(value As Object)
                                                                                          If value Is Nothing OrElse CDec(value) < 0 Then Return "-"
                                                                                          Return PintarTamano(CDec(value))
                                                                                      End Function
        ListaDescargas.AllColumns(IndiceColumnaDescargado).TextAlign = HorizontalAlignment.Right


        Dim ColRestante As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaRestante))
        ColRestante.AspectGetter = Function(ele As IDescarga)
                                       Dim tamano As Decimal = ele.DescargaTamanoBytes
                                       If tamano = 0 Then Return CDec(-1)
                                       Dim descargado As Decimal = Math.Ceiling(ele.DescargaPorcentaje * tamano / 100)
                                       Return tamano - descargado
                                   End Function
        ListaDescargas.AllColumns(IndiceColumnaRestante).AspectToStringConverter = Function(value As Object)
                                                                                          If value Is Nothing OrElse CDec(value) < 0 Then Return "-"
                                                                                          Return PintarTamano(CDec(value))
                                                                                      End Function
        ListaDescargas.AllColumns(IndiceColumnaRestante).TextAlign = HorizontalAlignment.Right


        Dim ColTamano As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaTamano))
        ColTamano.AspectGetter = Function(ele As IDescarga)
                                     Dim tamano As Decimal = ele.DescargaTamanoBytes
                                     If tamano = 0 Then Return CDec(-1)
                                     Return tamano
                                 End Function
        ListaDescargas.AllColumns(IndiceColumnaTamano).AspectToStringConverter = Function(value As Object)
                                                                                      If value Is Nothing OrElse CDec(value) < 0 Then Return "-"
                                                                                      Return PintarTamano(CDec(value))
                                                                                  End Function
        ListaDescargas.AllColumns(IndiceColumnaTamano).TextAlign = HorizontalAlignment.Right

        Dim ColEstado As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaEstado))
        ColEstado.AspectGetter = Function(ele As IDescarga)
                                     Try
                                         Dim cloudState = CloudQueueStatus(ele)
                                         If cloudState IsNot Nothing Then Return cloudState
                                         Dim Estado As Estado = ele.DescargaEstado()
                                         Select Case Estado
                                             Case MegaDownloader.Estado.EnCola
                                                 Return Language.GetText("In queue")
                                             Case MegaDownloader.Estado.CreandoLocal
                                                 Return Language.GetText("Creating files")
                                             Case MegaDownloader.Estado.Verificando
                                                 Return Language.GetText("Verifying")
                                              Case MegaDownloader.Estado.Erroneo
                                                  Dim errBase As String = Language.GetText("Error capital leters")
                                                  Dim errReason As String = ShortErrorReason(ele)
                                                  If String.IsNullOrEmpty(errReason) Then Return errBase
                                                  Return errBase & ": " & errReason
                                             Case MegaDownloader.Estado.Pausado
                                                 Return Language.GetText("Paused")
                                             Case MegaDownloader.Estado.Descomprimiendo
                                                 Return Language.GetText("Extracting")
                                             Case MegaDownloader.Estado.Descargando
                                                 Return Language.GetText("Downloading")
                                             Case MegaDownloader.Estado.ComprobandoMD5
                                                 Return Language.GetText("Hashing MD5")
                                             Case MegaDownloader.Estado.Completado
                                                 Return Language.GetText("Completed")
                                             Case Else
                                                 Return "---"
                                         End Select
                                     Catch ex As Exception
                                         ' AspectGetter 在列表每次重绘时高频执行:只记日志并返回安全占位值。
                                         ' 此处弹窗/重新抛出会让每一行重绘都弹一次错误框并最终闪退。
                                         Log.WriteError("Error displaying download status: " & ex.ToString)
                                         Return "---"
                                     End Try
                                 End Function

        Dim ColPorcentaje As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaPorcentaje))
        ColPorcentaje.AspectGetter = Function(ele As IDescarga)
                                         Try
                                             Return ele.DescargaPorcentaje
                                         Catch ex As Exception
                                             Log.WriteError("Error displaying download %: " & ex.ToString)
                                             Return 0
                                         End Try
                                     End Function
        progressBarRenderer = New ThemeBarRenderer
        progressBarRenderer.UseStandardBar = False
        progressBarRenderer.MaximumWidth = 9999
        progressBarRenderer.MinimumValue = 0
        progressBarRenderer.MaximumValue = 100
        ApplyProgressBarThemeColors()
        ListaDescargas.AllColumns(IndiceColumnaPorcentaje).Renderer = progressBarRenderer

        Dim ColVelocidad As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaVelocidad))
        ColVelocidad.AspectGetter = Function(ele As IDescarga)
                                        If ele.DescargaEstado = Estado.Descargando Then Return ele.DescargaVelocidadKBs
                                        Return CDec(-1)
                                    End Function
        ListaDescargas.AllColumns(IndiceColumnaVelocidad).AspectToStringConverter = Function(value As Object)
                                                                                           If value Is Nothing OrElse CDec(value) < 0 Then Return ""
                                                                                           Return PintarVelocidadDescarga(CDec(value))
                                                                                       End Function
        ListaDescargas.AllColumns(IndiceColumnaVelocidad).TextAlign = HorizontalAlignment.Right


        Dim ColEDT As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaEDT))
        ColEDT.AspectGetter = Function(ele As IDescarga)
                                  Try
                                      Return ele.DescargaTiempoEstimadoDescarga
                                  Catch ex As Exception
                                      Log.WriteError("Error displaying download time: " & ex.ToString)
                                      Return "---"
                                  End Try
                              End Function
        ListaDescargas.AllColumns(IndiceColumnaEDT).TextAlign = HorizontalAlignment.Right

        Dim ColPorcentajeTexto As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(ListaDescargas.AllColumns(IndiceColumnaPorcentajeTexto))
        ColPorcentajeTexto.AspectGetter = Function(ele As IDescarga)
                                              Try
                                                  Return ele.DescargaPorcentaje.ToString("F2") & "%"
                                              Catch ex As Exception
                                                  Log.WriteError("Error displaying download % (text): " & ex.ToString)
                                                  Return ""
                                              End Try
                                          End Function
        ListaDescargas.AllColumns(IndiceColumnaPorcentajeTexto).TextAlign = HorizontalAlignment.Right
        ' The separate numeric column remains optional; the default progress
        ' renderer already includes a percentage beside its bar.



        queueIdentityColumn.Text = Language.GetText("DownloadIdentity")
        ListaDescargas.AllColumns.Add(queueIdentityColumn)
        Dim identity As New BrightIdeasSoftware.TypedColumn(Of IDescarga)(queueIdentityColumn)
        identity.AspectGetter = AddressOf QueueDownloadIdentity
        ListaDescargas.CellToolTipGetter = Function(column, model)
                                              Dim file = TryCast(model, Fichero)
                                              If column IsNot queueIdentityColumn Then Return Nothing
                                              If file Is Nothing Then Return QueueDownloadIdentity(TryCast(model, IDescarga))
                                              If Not file.UsesMegaAccount Then Return Nothing
                                              Dim caption = QueueDownloadIdentityText(file.EffectiveMegaAccountEmail)
                                              If file.MegaAccountTransferEmail = "" Then
                                                  Return If(caption.Contains(file.MegaAccountEmail), caption, caption & " (" & file.MegaAccountEmail & ")")
                                              End If
                                              Return file.MegaAccountEmail & " → " & file.EffectiveMegaAccountEmail & vbNewLine & caption
                                          End Function
        PlaceQueueIdentityColumn()
        ListaDescargas.RebuildColumns()
        ListaDescargas.AllowColumnReorder = True

        ListaDescargas.CanExpandGetter = Function(ele As Object)
                                             Dim package = TryCast(ele, Paquete)
                                             Return package IsNot Nothing AndAlso GetQueueViewFiles(package).Length > 0
                                         End Function

        ListaDescargas.ChildrenGetter = Function(ele As Object)
                                            Dim package = TryCast(ele, Paquete)
                                            If package Is Nothing Then Return Nothing
                                            Dim files As Fichero() = GetQueueViewFiles(package)
                                            If _navScope = DownloadEstadoFilter.NavScope.All AndAlso queueQuery.Length = 0 Then Return files
                                            Return Array.FindAll(files, Function(file) MatchesQueueFile(file, package))
                                        End Function


        ListaDescargas.SelectColumnsOnRightClickBehaviour = ObjectListView.ColumnSelectBehaviour.InlineMenu

        ListaDescargas.FullRowSelect = True

        ListaDescargas.DragSource = New SimpleDragSource
        dropSink = New SimpleDropSink
        ListaDescargas.DropSink = dropSink
        dropSink.CanDropBetween = True
        dropSink.CanDropOnBackground = False
        dropSink.CanDropOnItem = False
        dropSink.CanDropOnSubItem = False


        ' 列宽上下限:WinForms 表头分栏线无最大宽度,OLV Minimum/MaximumWidth 只在代码赋值时生效,
        ' 拖动时靠 ColumnWidthChanging 事件手动夹取(见下方 handler)。
        ApplyColumnWidthLimits()

        ' 行高随当前 DPI / 字体留出间距；空态复用语言包。
        ListaDescargas.RowHeight = Math.Max(CInt(40 * GetUiScale()), Font.Height + 16)
        ListaDescargas.EmptyListMsg = Language.GetText("OLV_EmptyList")
        ' P2-11b:导航初始化(计数+分组;过滤走 Roots 子集,禁用 OLV UseFiltering/ModelFilter)
        InitNavList()
    End Sub
    Private Sub ListaDescargas_FormatRow(sender As Object, e As BrightIdeasSoftware.FormatRowEventArgs) Handles ListaDescargas.FormatRow
        If e.DisplayIndex Mod 2 = 0 Then
            e.Item.BackColor = ThemeManager.GetColor("Back")
        Else
            e.Item.BackColor = ThemeManager.GetColor("AltBack")
        End If
        e.Item.ForeColor = ThemeManager.GetColor("Fore")
        e.UseCellFormatEvents = True
    End Sub

    Private Sub ListaDescargas_FormatCell(sender As Object, e As BrightIdeasSoftware.FormatCellEventArgs) Handles ListaDescargas.FormatCell
        If e.ColumnIndex <> OlvColumnEstado.Index Then Return
        Dim desc = TryCast(e.Model, IDescarga)
        If desc Is Nothing Then Return
        If desc.DescargaEstado = Estado.Erroneo Then
            e.SubItem.ForeColor = ThemeManager.GetColor("ErrorFore")
        ElseIf desc.DescargaEstado = Estado.Completado Then
            e.SubItem.ForeColor = ThemeManager.GetColor("SuccessFore")
        ElseIf desc.DescargaEstado = Estado.Descargando Then
            e.SubItem.ForeColor = ThemeManager.GetColor("Link")
        Else
            e.SubItem.ForeColor = ThemeManager.GetColor("Muted")
        End If
    End Sub

    ''' <summary>
    ''' 应用当前配置主题到主窗体,并同步列表进度条等非递归控件颜色。
    ''' </summary>
    Public Sub ApplyCurrentTheme()
        If Config Is Nothing OrElse Config.ConfigUI Is Nothing Then
            ThemeManager.ApplyTheme(Me)
        Else
            ThemeManager.ApplyTheme(Me, Config.ConfigUI.Tema)
        End If
        ApplyProgressBarThemeColors()
        ApplyQuotaBannerTheme()
        ApplyToolbarIconTheme()
        ApplyNavListColors()
        ApplyNavRailTheme()
        ApplyDetailContentTheme()
        If workbenchReady Then
            UiStyles.Apply(Me)
            UiStyles.Apply(btnAddLink)
            RAMProcToolStripStatusLabel.ForeColor = ThemeManager.GetColor("Muted")
            navListBox.Invalidate()
        End If
        If ListaDescargas IsNot Nothing Then
            ListaDescargas.Invalidate()
        End If
    End Sub

    Private Sub ApplyProgressBarThemeColors()
        If progressBarRenderer Is Nothing Then Return
        ' RC:背景透明露出行底色(解决浅色整条发灰,0%行纯灰);边框随主题不再纯黑;
        ' 清空渐变走 FillColor 实色(解决 FillColor 死赋值);条高跟随行高。
        progressBarRenderer.BackgroundColor = Drawing.Color.Transparent
        progressBarRenderer.FillColor = ThemeManager.GetColor("ProgressFill")
        progressBarRenderer.GradientStartColor = Drawing.Color.Empty
        progressBarRenderer.GradientEndColor = Drawing.Color.Empty
        progressBarRenderer.FrameColor = ThemeManager.GetColor("Border")
        progressBarRenderer.FrameWidth = 1.0F
        progressBarRenderer.MaximumHeight = 5
    End Sub

    ' Line icons are drawn once for each theme / DPI change.
    Private Sub ApplyToolbarIconTheme()
        If workbenchReady Then ApplyWorkbenchIcons()
    End Sub

#Region "v2.5 beta: 配额横幅 + 批量失败操作"

    Private quotaBannerPanel As Panel = Nothing
    Private quotaBannerLabel As Label = Nothing
    Private quotaRetryNowButton As Button = Nothing
    Private quotaNotified As Boolean = False
    Private WithEvents RetryAllFailedMenuItem As New ToolStripMenuItem()
    Private WithEvents RemoveAllFailedMenuItem As New ToolStripMenuItem()
    Private WithEvents ResetColumnsMenuItem As New ToolStripMenuItem()
    Private ReadOnly sepBatchMenuItem As New ToolStripSeparator()
    Private ReadOnly sepColumnsMenuItem As New ToolStripSeparator()

#End Region

#Region "v2.5: 左侧栏任务总览 + 快捷入口"

    ' 左栏纵向扩展后的分段控件。navListBox 仍是过滤器本体(0..4),下方依次是
    ' 任务总览(只读)与快捷入口(复用既有菜单命令)。
    Private navOverviewHeader As Label = Nothing
    Private navOverviewSpeedValue As Label = Nothing
    Private navOverviewCountsValue As Label = Nothing
    Private navOverviewProgressBar As ProgressBar = Nothing
    Private navOverviewProgressText As Label = Nothing
    Private navOverviewRemainingValue As Label = Nothing
    Private navQuickHeader As Label = Nothing
    Private WithEvents navQuickExtractButton As Button = Nothing
    Private WithEvents navQuickLibraryButton As Button = Nothing
    Private WithEvents navQuickLogsButton As Button = Nothing
    Private navRailInitialized As Boolean = False

    ' 左栏宽度:130 太窄放不下"总速度 12.4 MB/s"这类文案,加宽到 168。
    ' 中部列表 FillsFreeSpace 列会自动吸收差额,1024 宽下仍有约 640px。
    ' 注意:做成字段而非常量——过滤器文本超宽(大计数/长译文)时 FitNavListBoxNoScroll
    ' 会按实测加宽到 220,免横滚;Const 写死就加不动了。
    Private NavRailWidth As Integer = 168

#End Region

#Region "v2.5: 左栏任务总览 + 快捷入口 —— 实现"

    ''' <summary>
    ''' 左栏下半部分此前 70% 留白(5 项过滤器约 130px,面板 429px)。此处补两段:
    ''' B 任务总览——速度/计数/队列进度/剩余时间,数据全部复用既有字段与 430ms 刷新循环,
    ''' 不新增计时器;C 快捷入口——把埋在二级菜单里的解压队列/流媒体库/日志提到首屏。
    ''' 所有控件挂到 navPanel 内并置于 navListBox 之下,由 LayoutNavRail 统一定位,
    ''' 主题走 ThemeManager 递归(navListBox 除外,仍需 ApplyNavListColors 手动同步)。
    ''' </summary>
    Private Sub InitNavRail()
        Try
            If navPanel Is Nothing Then Return

            Dim sc As Single = GetUiScale()
            Dim pad As Integer = CInt(6 * sc)
            Dim innerW As Integer = Math.Max(40, navPanel.ClientSize.Width - pad * 2)
            Dim rowH As Integer = CInt(20 * sc)
            ' ---- B 段:任务总览 ----
            navOverviewHeader = CreateNavSectionHeader(Language.GetText("Overview_Title"), sc)

            Dim speedLabel As New Label()
            speedLabel.Name = "navOverviewSpeedLabel"
            speedLabel.AutoSize = False
            speedLabel.TextAlign = Drawing.ContentAlignment.MiddleLeft
            speedLabel.Text = Language.GetText("Overview_Speed")
            speedLabel.Height = rowH

            navOverviewSpeedValue = New Label()
            navOverviewSpeedValue.Name = "navOverviewSpeedValue"
            navOverviewSpeedValue.AutoSize = False
            navOverviewSpeedValue.TextAlign = Drawing.ContentAlignment.MiddleLeft
            UiStyles.SetFont(navOverviewSpeedValue, 7, False, Me.Font)
            navOverviewSpeedValue.Height = rowH
            navOverviewSpeedValue.Text = "-"

            navOverviewCountsValue = New Label()
            navOverviewCountsValue.Name = "navOverviewCountsValue"
            navOverviewCountsValue.AutoSize = False
            navOverviewCountsValue.TextAlign = Drawing.ContentAlignment.MiddleLeft
            navOverviewCountsValue.Height = CInt(34 * sc)
            navOverviewCountsValue.Text = "-"

            Dim progressCaption As New Label()
            progressCaption.Name = "navOverviewProgressCaption"
            progressCaption.AutoSize = False
            progressCaption.TextAlign = Drawing.ContentAlignment.MiddleLeft
            progressCaption.Text = Language.GetText("Overview_Progress")
            progressCaption.Height = rowH

            navOverviewProgressText = New Label()
            navOverviewProgressText.Name = "navOverviewProgressText"
            navOverviewProgressText.AutoSize = False
            navOverviewProgressText.TextAlign = Drawing.ContentAlignment.MiddleRight
            navOverviewProgressText.Height = rowH
            navOverviewProgressText.Text = "0%"

            navOverviewProgressBar = New SlimProgressBar()
            navOverviewProgressBar.Name = "navOverviewProgressBar"
            navOverviewProgressBar.Minimum = 0
            navOverviewProgressBar.Maximum = 100
            navOverviewProgressBar.Value = 0
            navOverviewProgressBar.Height = CInt(10 * sc)

            Dim remainingCaption As New Label()
            remainingCaption.Name = "navOverviewRemainingCaption"
            remainingCaption.AutoSize = False
            remainingCaption.TextAlign = Drawing.ContentAlignment.MiddleLeft
            remainingCaption.Text = Language.GetText("Overview_Remaining")
            remainingCaption.Height = rowH

            navOverviewRemainingValue = New Label()
            navOverviewRemainingValue.Name = "navOverviewRemainingValue"
            navOverviewRemainingValue.AutoSize = False
            navOverviewRemainingValue.TextAlign = Drawing.ContentAlignment.MiddleRight
            navOverviewRemainingValue.Height = rowH
            navOverviewRemainingValue.Text = "-"

            ' 控件登记到 navPanel,Text 属性留待 UpdateNavRailTexts 统一本地化(切换语言时重建)。
            navPanel.Controls.Add(navOverviewHeader)
            navPanel.Controls.Add(speedLabel)
            navPanel.Controls.Add(navOverviewSpeedValue)
            navPanel.Controls.Add(navOverviewCountsValue)
            navPanel.Controls.Add(progressCaption)
            navPanel.Controls.Add(navOverviewProgressText)
            navPanel.Controls.Add(navOverviewProgressBar)
            navPanel.Controls.Add(remainingCaption)
            navPanel.Controls.Add(navOverviewRemainingValue)

            ' 说明性 Label 用 Tag 登记,供 FindNavLabel 在换语言/换肤时按语义定位(它们不是交互控件)。
            speedLabel.Tag = "overviewSpeedLabel"
            progressCaption.Tag = "overviewProgressCaption"
            remainingCaption.Tag = "overviewRemainingCaption"

            ' ---- C 段:快捷入口 ----
            navQuickHeader = CreateNavSectionHeader(Language.GetText("Quick_Title"), sc)

            navQuickExtractButton = CreateNavQuickButton("navQuickExtractButton",
                Language.GetText("Quick_ExtractQueue"), innerW, sc)
            navQuickLibraryButton = CreateNavQuickButton("navQuickLibraryButton",
                Language.GetText("Quick_StreamingLibrary"), innerW, sc)
            navQuickLogsButton = CreateNavQuickButton("navQuickLogsButton",
                Language.GetText("Quick_Logs"), innerW, sc)

            navPanel.Controls.Add(navQuickHeader)
            navPanel.Controls.Add(navQuickExtractButton)
            navPanel.Controls.Add(navQuickLibraryButton)
            navPanel.Controls.Add(navQuickLogsButton)

            ' 复用的既有命令,通过 ToolTip 说明书与菜单入口一致
            ToolTipBotones.SetToolTip(navQuickExtractButton, Language.GetText("See extraction queue"))
            ToolTipBotones.SetToolTip(navQuickLibraryButton, Language.GetText("Manage Streaming Library"))
            ToolTipBotones.SetToolTip(navQuickLogsButton, Language.GetText("See logs"))

            ' 侧栏整体接受链接文本拖放(含递归到的 Label/按钮等子控件),转发到 Main_DragDrop。
            EnableLinkDrop(navPanel)
            If detailGroup IsNot Nothing AndAlso Not detailGroup.IsDisposed Then EnableLinkDrop(detailGroup)

            navRailInitialized = True
            LayoutNavRail()
            ApplyNavRailTheme()
            UpdateNavRailTexts()
        Catch ex As Exception
            Log.WriteError("InitNavRail failed: " & ex.ToString)
        End Try
    End Sub

    Private Function CreateNavSectionHeader(text As String, sc As Single) As Label
        Dim lbl As New Label()
        lbl.Name = "navSectionHeader"
        lbl.AutoSize = False
        lbl.TextAlign = Drawing.ContentAlignment.MiddleLeft
        lbl.Height = CInt(20 * sc)
        lbl.Text = text
        ' 分节标题用加粗主色(与说明性灰字区分)。Font 只在此处建一次,
        ' 换肤只改颜色——避免每次 ApplyTheme 都 New Font 造成 GDI 对象堆积。
        UiStyles.SetFont(lbl, -1, False, Me.Font)
        Return lbl
    End Function

    Private Function CreateNavQuickButton(name As String, text As String, width As Integer, sc As Single) As Button
        Dim btn As New CommandButton()
        btn.Name = name
        btn.Text = text
        btn.TextAlign = Drawing.ContentAlignment.MiddleLeft
        btn.Height = Math.Max(CInt(34 * sc), Font.Height + 12)
        btn.Width = width
        btn.UseVisualStyleBackColor = False
        btn.FlatStyle = FlatStyle.Flat
        UiStyles.SetRole(btn, UiStyles.Role.QuietButton)
        Return btn
    End Function

    ''' <summary>左栏两段的所有几何一次算死,不依赖 Anchor 累加,避免 resize/DPI 变化漂移。
    ''' 总览与快捷入口占据列表区下方,过滤器本体高度保持不变。</summary>
    Private Sub LayoutNavRail()
        Dim previousScroll As Drawing.Point = Drawing.Point.Empty
        Try
            If Not navRailInitialized OrElse navPanel Is Nothing Then Return
            ' Lay out in unscrolled coordinates and then restore the reading position.
            previousScroll = navPanel.AutoScrollPosition
            navPanel.AutoScrollPosition = Drawing.Point.Empty
            Dim sc As Single = GetUiScale()
            Dim pad As Integer = CInt(6 * sc)
            Dim innerW As Integer = Math.Max(40, navPanel.ClientSize.Width - pad * 2)
            Dim rowH As Integer = CInt(20 * sc)
            navListBox.Location = New Drawing.Point(CInt(8 * sc), CInt(8 * sc))

            ' 过滤器本体高度 = 5 项 × 真实行高(见 GetNavActualItemHeight);它不再 Dock=Fill,必须显式给定,
            ' 否则默认 130 在字体/DPI 变化时会截断第 5 项。Normal 模式 ItemHeight 无效,不可直接用它。
            If navListBox IsNot Nothing AndAlso Not navListBox.IsDisposed AndAlso navListBox.Items.Count > 0 Then
                FitNavListBoxNoScroll()
            End If

            Dim y As Integer = navListBox.Bottom + CInt(24 * sc)
            SetNavRailSectionVisible(False, True)
            navOverviewHeader.Visible = False
            navOverviewCountsValue.Visible = False
            navOverviewRemainingValue.Visible = False
            Dim remCap As Label = FindNavLabel("overviewRemainingCaption")
            If remCap IsNot Nothing Then remCap.Visible = False
            navQuickHeader.SetBounds(pad + CInt(6 * sc), y, innerW, CInt(22 * sc))
            y = navQuickHeader.Bottom + CInt(6 * sc)
            For Each button As Button In New Button() {navQuickExtractButton, navQuickLibraryButton, navQuickLogsButton}
                button.SetBounds(pad, y, innerW, CInt(34 * sc))
                y = button.Bottom + CInt(4 * sc)
            Next
            y = Math.Max(y + CInt(24 * sc), navPanel.ClientSize.Height - CInt(180 * sc))
            Dim speedLabel As Label = FindNavLabel("overviewSpeedLabel")
            If speedLabel IsNot Nothing Then
                speedLabel.Visible = True
                speedLabel.SetBounds(pad + CInt(6 * sc), y, innerW, rowH)
            End If
            y += rowH
            navOverviewSpeedValue.Visible = True
            navOverviewSpeedValue.SetBounds(pad + CInt(6 * sc), y, innerW, CInt(38 * sc))
            y += CInt(42 * sc)
            Dim progressLabel As Label = FindNavLabel("overviewProgressCaption")
            If progressLabel IsNot Nothing Then
                progressLabel.Visible = True
                progressLabel.SetBounds(pad + CInt(6 * sc), y, innerW - CInt(44 * sc), rowH)
            End If
            navOverviewProgressText.Visible = True
            navOverviewProgressText.SetBounds(pad + innerW - CInt(44 * sc), y, CInt(44 * sc), rowH)
            y += rowH + CInt(4 * sc)
            navOverviewProgressBar.Visible = True
            navOverviewProgressBar.SetBounds(pad + CInt(6 * sc), y, innerW - CInt(12 * sc), CInt(5 * sc))
            y += CInt(24 * sc)
            btnConfig.SetBounds(pad, y, innerW, CInt(36 * sc))
            y = btnConfig.Bottom
            navPanel.AutoScrollMinSize = New Drawing.Size(0, y + CInt(12 * sc))

        Catch ex As Exception
            Log.WriteDebug("LayoutNavRail failed: " & Log.SafeException(ex))
        Finally
            If navPanel IsNot Nothing AndAlso Not navPanel.IsDisposed Then
                navPanel.AutoScrollPosition = New Drawing.Point(-previousScroll.X, -previousScroll.Y)
            End If
        End Try
    End Sub

    ''' <summary>按 Tag 找 navPanel 内的说明性 Label(它们不参与交互,无需字段)。</summary>
    Private Function FindNavLabel(tag As String) As Label
        If navPanel Is Nothing Then Return Nothing
        For Each c As Control In navPanel.Controls
            If TypeOf c Is Label AndAlso String.Equals(TryCast(c.Tag, String), tag) Then Return CType(c, Label)
        Next
        Return Nothing
    End Function

    ''' <summary>整体显隐左栏两段。overview 与 quick 分开控制,便于未来只保留总览。</summary>
    Private Sub SetNavRailSectionVisible(overviewVisible As Boolean, quickVisible As Boolean)
        Try
            If navOverviewHeader IsNot Nothing Then navOverviewHeader.Visible = overviewVisible
            If navOverviewSpeedValue IsNot Nothing Then navOverviewSpeedValue.Visible = overviewVisible
            If navOverviewCountsValue IsNot Nothing Then navOverviewCountsValue.Visible = overviewVisible
            If navOverviewProgressBar IsNot Nothing Then navOverviewProgressBar.Visible = overviewVisible
            If navOverviewProgressText IsNot Nothing Then navOverviewProgressText.Visible = overviewVisible
            If navOverviewRemainingValue IsNot Nothing Then navOverviewRemainingValue.Visible = overviewVisible
            For Each tag As String In New String() {"overviewSpeedLabel", "overviewProgressCaption", "overviewRemainingCaption"}
                Dim l As Label = FindNavLabel(tag)
                If l IsNot Nothing Then l.Visible = overviewVisible
            Next

            If navQuickHeader IsNot Nothing Then navQuickHeader.Visible = quickVisible
            If navQuickExtractButton IsNot Nothing Then navQuickExtractButton.Visible = quickVisible
            If navQuickLibraryButton IsNot Nothing Then navQuickLibraryButton.Visible = quickVisible
            If navQuickLogsButton IsNot Nothing Then navQuickLogsButton.Visible = quickVisible
        Catch ex As Exception
            Log.WriteDebug("SetNavRailSectionVisible failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Function GetUiScale() As Single
        Return Math.Max(1.0F, CSng(Me.DeviceDpi) / 96.0F)
    End Function

    ''' <summary>切换语言后重建左栏所有文案。计数/速度等动态值由 UpdateNavRailOverview 刷新。</summary>
    Private Sub UpdateNavRailTexts()
        Try
            If Not navRailInitialized Then Return
            navOverviewHeader.Text = Language.GetText("Overview_Title")
            navQuickHeader.Text = Language.GetText("Quick_Title")
            Dim speedLbl As Label = FindNavLabel("overviewSpeedLabel")
            If speedLbl IsNot Nothing Then speedLbl.Text = Language.GetText("Overview_Speed")
            Dim progCap As Label = FindNavLabel("overviewProgressCaption")
            If progCap IsNot Nothing Then progCap.Text = Language.GetText("Overview_Progress")
            Dim remCap As Label = FindNavLabel("overviewRemainingCaption")
            If remCap IsNot Nothing Then remCap.Text = Language.GetText("Overview_Remaining")
            If navQuickExtractButton IsNot Nothing Then navQuickExtractButton.Text = Language.GetText("Quick_ExtractQueue")
            If navQuickLibraryButton IsNot Nothing Then navQuickLibraryButton.Text = Language.GetText("Quick_StreamingLibrary")
            If navQuickLogsButton IsNot Nothing Then navQuickLogsButton.Text = Language.GetText("Quick_Logs")
        Catch ex As Exception
            Log.WriteDebug("UpdateNavRailTexts failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>
    ''' 任务总览数值刷新。在 430ms 刷新循环里调用(UI 线程),速度直接取该循环算好的
    ''' VelocidadGlobalDescarga;计数复用 UpdateNavCounts 的同一判定 MatchesScope,
    ''' 保证与过滤器后缀括号里的数字完全一致;进度与剩余时间按字节加权。
    ''' </summary>
    Private Sub UpdateNavRailOverview()
        ' P1(审查):本函数在 430ms 后台循环里被直接调用,此前直接写控件属性=
        ' 跨线程违规(与 UpdateQuotaUI/SetStatusBar 的编组惯例相悖),且无锁遍历
        ' ListaPaquetes(他处持 Mutex.ListaDescargas 增删,foreach 可抛)。
        ' 修法:先编组回 UI(同 UpdateQuotaUI 的 BeginInvoke 模式),计数快照持锁。
        Try
            If Me.IsDisposed OrElse Not Me.IsHandleCreated Then Return
            If Me.InvokeRequired Then
                Try
                    Me.BeginInvoke(New Action(AddressOf UpdateNavRailOverview))
                Catch
                End Try
                Return
            End If
            UpdateNavRailOverviewCore()
        Catch ex As Exception
            Log.WriteDebug("UpdateNavRailOverview failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub UpdateNavRailOverviewCore()
        Try
            If Not navRailInitialized Then Return
            If navPanel Is Nothing OrElse navPanel.IsDisposed Then Return

            ' 速度(与状态栏同源,单位换算复用 PintarVelocidadDescarga)
            Dim speedTxt As String = "-"
            If VelocidadGlobalDescarga.HasValue AndAlso VelocidadGlobalDescarga.Value > 0 Then
                speedTxt = PintarVelocidadDescarga(VelocidadGlobalDescarga.Value)
            End If
            UiStyles.SetText(navOverviewSpeedValue, speedTxt)
            Try
                TintNavSpeedValue()
            Catch
            End Try

            ' 导航和总览读取同一份后台快照，不在界面线程重复遍历队列。
            Dim snapshot As QueueOverview = System.Threading.Volatile.Read(queueOverviewSnapshot)
            If snapshot Is Nothing Then Return
            Dim totalBytes As Decimal = snapshot.TotalBytes
            Dim doneBytes As Decimal = snapshot.DoneBytes
            UiStyles.SetText(navOverviewCountsValue, Language.GetText("Overview_Active") & " " & snapshot.Totals(1).ToString() &
                "   " & Language.GetText("Overview_Queued") & " " & snapshot.Totals(2).ToString() &
                "   " & Language.GetText("Overview_Failed") & " " & snapshot.Totals(3).ToString())

            Dim pctOverall As Integer = 0
            If totalBytes > 0 Then pctOverall = CInt(Math.Floor(doneBytes * 100D / totalBytes))
            If pctOverall < 0 Then pctOverall = 0
            If pctOverall > 100 Then pctOverall = 100

            ' ProgressBar.Value 越界会抛异常(高 DPI/极小文件时 pct 计算可能溢出)
            Try
                If navOverviewProgressBar.Value <> pctOverall Then navOverviewProgressBar.Value = pctOverall
            Catch
            End Try
            UiStyles.SetText(navOverviewProgressText, pctOverall.ToString() & "%")

            ' 剩余:总剩余字节 / 当前总速度(KB/s)。速度缺失或无剩余时不显示估算,避免编造数字。
            Dim remainTxt As String = "-"
            If totalBytes > 0 AndAlso doneBytes < totalBytes AndAlso
               VelocidadGlobalDescarga.HasValue AndAlso VelocidadGlobalDescarga.Value > 0 Then
                Dim remainKB As Decimal = (totalBytes - doneBytes) / 1024D
                Dim secs As Decimal = remainKB / VelocidadGlobalDescarga.Value
                If secs > 0 AndAlso secs < 86400 * 7 Then
                    remainTxt = FormatNavRemaining(CInt(Math.Ceiling(secs)))
                End If
            End If
            UiStyles.SetText(navOverviewRemainingValue, remainTxt)
        Catch ex As Exception
            Log.WriteDebug("UpdateNavRailOverview failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>剩余时间简写:&lt;1min 读秒,否则分/时。与配额倒计时风格保持一致。</summary>
    Private Shared Function FormatNavRemaining(totalSec As Integer) As String
        If totalSec < 60 Then Return totalSec.ToString() & " s"
        Dim totalMin As Integer = totalSec \ 60
        If totalMin < 60 Then Return totalMin.ToString() & " min"
        Dim h As Integer = totalMin \ 60
        Dim m As Integer = totalMin Mod 60
        If h >= 24 Then
            Dim d As Integer = h \ 24
            Return d.ToString() & " d " & (h Mod 24).ToString() & " h"
        End If
        Return h.ToString() & " h " & m.ToString() & " min"
    End Function

    ''' <summary>左栏总览/快捷入口换肤。分节标题用主题强调色(深浅主题下分别是深蓝/浅蓝),
    ''' 说明文字用次要灰,数值用主色/语义色区分——避免之前全取 Border 一片灰、换肤也看不出变化。</summary>
    Private Sub ApplyNavRailTheme()
        Try
            If Not navRailInitialized Then Return
            ' P2-8: 说明文字此前取 "Border"(边框色)当前景。三个 Label 自身透明,
            ' 挂在 navPanel(Panel → ControlBack)上,对比度浅色只有 1.38:1、深色 1.82:1,
            ' 远低于正文 4.5:1 的下限 → 左栏总览说明几乎读不出来。
            ' 改用主题 Muted 专用色(对 ControlBack:浅 5.16:1 / 深 4.97:1)。
            Dim subtle As Drawing.Color = ThemeManager.GetColor("Muted")
            Dim fore As Drawing.Color = ThemeManager.GetColor("Fore")
            Dim accent As Drawing.Color = ThemeManager.GetColor("Muted")

            ' 分节标题:强调色+加粗(换肤可见),不再用灰。
            For Each hdr As Label In New Label() {navOverviewHeader, navQuickHeader}
                If hdr IsNot Nothing Then
                    hdr.ForeColor = accent
                End If
            Next

            ' 计数行:主色保证可读(之前全灰,数字看不清)。
            If navOverviewCountsValue IsNot Nothing Then navOverviewCountsValue.ForeColor = fore

            ' 左列说明(label)次要灰,右列数值主色/语义色,两列一眼区分。
            Dim speedLbl As Label = FindNavLabel("overviewSpeedLabel")
            If speedLbl IsNot Nothing Then speedLbl.ForeColor = subtle
            Dim progCap As Label = FindNavLabel("overviewProgressCaption")
            If progCap IsNot Nothing Then progCap.ForeColor = subtle
            Dim remCap As Label = FindNavLabel("overviewRemainingCaption")
            If remCap IsNot Nothing Then remCap.ForeColor = subtle

            ' 总速度:有速度时语义绿,无速度(-)时主色(由 UpdateNavRailOverview 每次刷新后重调)。
            If navOverviewSpeedValue IsNot Nothing Then navOverviewSpeedValue.ForeColor = fore
            If navOverviewProgressText IsNot Nothing Then navOverviewProgressText.ForeColor = fore
            If navOverviewRemainingValue IsNot Nothing Then navOverviewRemainingValue.ForeColor = fore
            Try
                TintNavSpeedValue()
            Catch
            End Try

            ' 快捷入口按钮:沿用主题按钮配色(与工具栏一致的 Flat + 边框)
            For Each btn As Button In New Button() {navQuickExtractButton, navQuickLibraryButton, navQuickLogsButton}
                If btn IsNot Nothing Then
                    UiStyles.SetRole(btn, UiStyles.Role.QuietButton)
                End If
            Next

            ' 进度条走主题 token(与列表内进度条同色系)
            ' 注意:系统 VisualStyles 下 ProgressBar 会忽略 Back/Fore,此处尽力而为。
            If navOverviewProgressBar IsNot Nothing Then
                navOverviewProgressBar.BackColor = ThemeManager.GetColor("ControlBack")
                navOverviewProgressBar.ForeColor = ThemeManager.GetColor("Selection")
            End If
        Catch ex As Exception
            Log.WriteDebug("ApplyNavRailTheme failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>总速度数值语义色:下载中绿色强调, idle 显示 - 时回主色,换肤/每次刷新都重调。</summary>
    Private Sub TintNavSpeedValue()
        If navOverviewSpeedValue Is Nothing OrElse navOverviewSpeedValue.IsDisposed Then Return
        navOverviewSpeedValue.ForeColor = ThemeManager.GetColor("Fore")
    End Sub

#End Region

#Region "v2.5: 右侧栏结构化详情（已迁移至 Forms/Main.DetailPanel.vb）"

    ' 实现已移至 Forms/Main.DetailPanel.vb（Partial 同类纯平移，无逻辑改动）。
    ' 本 Region 仅留索引；Designer 不受影响（运行时控件，无 Handles 绑定）。

#End Region

    ''' <summary>配额横幅：在工作区上方占位，高度按 DPI 缩放。</summary>
    Private Sub InitQuotaBanner()
        Dim sc As Single = 1.0F
        Try
            Using g As Drawing.Graphics = Me.CreateGraphics()
                sc = g.DpiY / 96.0F
            End Using
        Catch
        End Try
        If sc < 1.0F Then sc = 1.0F
        Dim bannerH As Integer = CInt(30 * sc)
        quotaBannerPanel = New Panel()
        quotaBannerPanel.Name = "quotaBannerPanel"
        quotaBannerPanel.Height = bannerH
        quotaBannerPanel.Left = 0
        quotaBannerPanel.Width = Me.ClientSize.Width
        quotaBannerPanel.Anchor = AnchorStyles.Top Or AnchorStyles.Left Or AnchorStyles.Right
        quotaBannerPanel.Visible = False

        quotaBannerLabel = New Label()
        quotaBannerLabel.Name = "quotaBannerLabel"
        quotaBannerLabel.AutoSize = False
        quotaBannerLabel.Left = 12
        quotaBannerLabel.Top = 0
        quotaBannerLabel.Height = bannerH
        quotaBannerLabel.Anchor = AnchorStyles.Top Or AnchorStyles.Left Or AnchorStyles.Right
        quotaBannerLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft

        quotaRetryNowButton = New CommandButton()
        quotaRetryNowButton.Name = "quotaRetryNowButton"
        quotaRetryNowButton.Height = CInt(23 * sc)
        quotaRetryNowButton.Width = CInt(110 * sc)
        quotaRetryNowButton.Top = (bannerH - quotaRetryNowButton.Height) \ 2
        quotaRetryNowButton.Anchor = AnchorStyles.Top Or AnchorStyles.Right
        AddHandler quotaRetryNowButton.Click, AddressOf QuotaRetryNow_Click

        quotaBannerPanel.Controls.Add(quotaBannerLabel)
        quotaBannerPanel.Controls.Add(quotaRetryNowButton)
        Me.Controls.Add(quotaBannerPanel)
        quotaBannerPanel.BringToFront()
        ApplyQuotaBannerTheme()
        UpdateQuotaBannerTexts()
    End Sub

    ' All positions here are in the main form's client coordinates.
    Private Function LayoutDownloadBanners(top As Integer) As Integer
        If quotaBannerPanel IsNot Nothing Then
            quotaBannerPanel.Top = top
            quotaBannerPanel.Width = ClientSize.Width
            quotaRetryNowButton.Left = quotaBannerPanel.Width - quotaRetryNowButton.Width - 12
            quotaBannerLabel.Width = Math.Max(50, quotaRetryNowButton.Left - 18)
            If quotaBannerPanel.Visible Then top = quotaBannerPanel.Bottom
        End If
        If failureBannerPanel IsNot Nothing Then
            LayoutFailureBanner(top)
            If failureBannerPanel.Visible Then top = failureBannerPanel.Bottom
        End If
        Return top
    End Function

    Private Sub ApplyQuotaBannerTheme()
        If quotaBannerPanel Is Nothing OrElse quotaBannerLabel Is Nothing Then Return
        quotaBannerPanel.BackColor = ThemeManager.GetColor("QuotaBack")
        quotaBannerLabel.ForeColor = ThemeManager.GetColor("QuotaFore")
        Try
            quotaRetryNowButton.BackColor = ThemeManager.GetColor("QuotaBack")
            quotaRetryNowButton.ForeColor = ThemeManager.GetColor("QuotaFore")
            quotaRetryNowButton.FlatStyle = FlatStyle.Flat
            quotaRetryNowButton.FlatAppearance.BorderColor = ThemeManager.GetColor("QuotaFore")
        Catch
        End Try
    End Sub

    Private Sub UpdateQuotaBannerTexts()
        If quotaBannerLabel Is Nothing OrElse quotaRetryNowButton Is Nothing Then Return
        quotaRetryNowButton.Text = Language.GetText("Quota_RetryNow")
        If String.IsNullOrEmpty(quotaRetryNowButton.Text) Then quotaRetryNowButton.Text = "Retry now"
    End Sub

    ''' <summary>配额倒计时文案。Ceiling 分钟在最后 60 秒会卡住"1 min"不动,
    ''' 且 1h59m30s 会进位成"2 h 0 min":120 秒内直接读秒,以上向下取整。</summary>
    Private Shared Function FormatQuotaRemaining(span As TimeSpan) As String
        Dim totalSec As Integer = Math.Max(1, CInt(Math.Ceiling(span.TotalSeconds)))
        If totalSec < 120 Then
            If totalSec < 60 Then Return totalSec.ToString() & " s"
            Return "1 min " & (totalSec - 60).ToString() & " s"
        End If
        Dim totalMin As Integer = totalSec \ 60
        Dim h As Integer = totalMin \ 60
        Dim m As Integer = totalMin Mod 60
        If h > 0 Then Return h.ToString() & " h " & m.ToString() & " min"
        Return m.ToString() & " min"
    End Function

    ''' <summary>后台线程每 430ms 调用,内部编组回 UI。配额进入/解除时各弹一次气泡。</summary>
    Private Sub UpdateQuotaUI()
        Try
            If Me.IsDisposed OrElse Not Me.IsHandleCreated Then Return
            If Me.InvokeRequired Then
                Me.BeginInvoke(New Action(AddressOf UpdateQuotaUI))
                Return
            End If
            UpdateQuotaUICore()
        Catch
        End Try
    End Sub

    Private Sub UpdateQuotaUICore()
        Try
            If quotaBannerPanel Is Nothing Then Return
            Dim quotaRem As TimeSpan? = MegaQuotaManager.GetRemaining()
            If quotaRem.HasValue Then
                ' 闪烁修复:仅在横幅由隐到显的翻转时重排工作区。此前每个 430ms tick 都
                ' 无条件 LayoutDownloadArea,配额熔断期间(可达数小时)侧栏持续被全量重排。
                ' 倒计时文本仍每 tick 更新(Label.Text 自带等值短路,开销极小)。
                If Not quotaBannerPanel.Visible Then
                    quotaBannerPanel.Visible = True
                    LayoutDownloadArea()
                End If
                quotaBannerLabel.Text = Language.GetText("Quota_Banner").Replace("%T%", FormatQuotaRemaining(quotaRem.Value))
                If Not quotaNotified Then
                    quotaNotified = True
                    Log.WriteWarning("Showing MEGA quota banner, remaining " & quotaRem.Value.ToString())
                    Try
                        IconoMinimizado.ShowBalloonTip(5000, "MegaDownloader", quotaBannerLabel.Text, ToolTipIcon.Warning)
                    Catch
                    End Try
                End If
            Else
                If quotaBannerPanel.Visible Then
                    quotaBannerPanel.Visible = False
                    LayoutDownloadArea()
                End If
                If quotaNotified Then
                    quotaNotified = False
                    Log.WriteWarning("MEGA quota cleared; queue auto-resumes.")
                    Try
                        IconoMinimizado.ShowBalloonTip(5000, "MegaDownloader", Language.GetText("Quota_Recovered"), ToolTipIcon.Info)
                    Catch
                    End Try
                End If
            End If
        Catch
        End Try
    End Sub

    Private Sub QuotaRetryNow_Click(sender As Object, e As EventArgs)
        Try
            MegaQuotaManager.ClearQuota()
            WakeQuotaFailedItems()
            UpdateQuotaUI()
            RefreshListaDescargas(True)
        Catch ex As Exception
            Log.WriteError("QuotaRetryNow failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>把配额失败项全部唤回 EnCola(手动出口与到期自动恢复共用)。
    ''' 收集用局部表:调用方横跨 UI 线程(立即重试)与调度线程(到期边沿),共享字段会竞态重复唤醒。</summary>
    Private Sub WakeQuotaFailedItems()
        Dim woken As Integer = 0
        Dim pend As New Generic.List(Of Fichero)
        SyncLock Mutex.ListaDescargas
            For Each paq As Paquete In Me.ListaPaquetes
                For Each fic As Fichero In paq.ListaFicheros
                    If Not fic.UsesMegaAccount AndAlso fic.DescargaEstado = Estado.Erroneo AndAlso fic.FailedByQuota Then
                        pend.Add(fic)
                    End If
                Next
            Next
        End SyncLock
        For Each fic As Fichero In pend
            ' P0-1:配额唤醒保留断点,不删 .part。
            fic.ResetearDescarga(True)
            fic.SetDescargaEstado = Estado.EnCola
            woken += 1
        Next
        If woken > 0 Then Log.WriteWarning("Woke " & woken & " quota-failed files back to queue.")
    End Sub

    Private Sub InitBatchMenu()
        RetryAllFailedMenuItem.Name = "RetryAllFailedMenuItem"
        RemoveAllFailedMenuItem.Name = "RemoveAllFailedMenuItem"
        ResetColumnsMenuItem.Name = "ResetColumnsMenuItem"
        sepBatchMenuItem.Name = "sepBatchMenuItem"
        sepColumnsMenuItem.Name = "sepColumnsMenuItem"
        MenuDescarga.Items.Add(queueIdentityMenu)
        InitCloudQuotaActions()
        MenuDescarga.Items.Add(queueWaitMenu)
        MenuDescarga.Items.Add(sepBatchMenuItem)
        MenuDescarga.Items.Add(RetryAllFailedMenuItem)
        MenuDescarga.Items.Add(RemoveAllFailedMenuItem)
        MenuDescarga.Items.Add(sepColumnsMenuItem)
        MenuDescarga.Items.Add(ResetColumnsMenuItem)
        UpdateBatchMenuTexts()
    End Sub

    Private Sub UpdateBatchMenuTexts()
        queueIdentityMenu.Text = Language.GetText("MegaAccount_UseForSelection")
        RetryAllFailedMenuItem.Text = Language.GetText("Retry all failed")
        If String.IsNullOrEmpty(RetryAllFailedMenuItem.Text) Then RetryAllFailedMenuItem.Text = "Retry all failed"
        RemoveAllFailedMenuItem.Text = Language.GetText("Remove all failed")
        If String.IsNullOrEmpty(RemoveAllFailedMenuItem.Text) Then RemoveAllFailedMenuItem.Text = "Remove all failed"
        ResetColumnsMenuItem.Text = Language.GetText("Reset column widths")
        If String.IsNullOrEmpty(ResetColumnsMenuItem.Text) Then ResetColumnsMenuItem.Text = "Reset column widths"
    End Sub

    Private Sub ResetColumnsMenuItem_Click(sender As Object, e As EventArgs) Handles ResetColumnsMenuItem.Click
        ' 程序内回到默认的入口:此前 # 列 Hideable=False + 迁移已跑过,坏状态只能手改配置。
        Try
            ApplyColumnDefaults()
            Try
                Config.ConfigUI.EstadoLista = ListaDescargas.SaveState
                Config.GuardarXML(False)
            Catch ex As Exception
                Log.WriteError("ResetColumns persist failed: " & ex.ToString)
            End Try
            RefreshListaDescargas(True)
            ToastForm.ShowToast(Me, ResetColumnsMenuItem.Text)
        Catch ex As Exception
            Log.WriteError("ResetColumns failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Function CollectErroneoFiles() As Generic.List(Of Fichero)
        Dim res As New Generic.List(Of Fichero)
        SyncLock Mutex.ListaDescargas
            For Each paq As Paquete In Me.ListaPaquetes
                For Each fic As Fichero In paq.ListaFicheros
                    If fic.DescargaEstado = Estado.Erroneo Then res.Add(fic)
                Next
            Next
        End SyncLock
        Return res
    End Function

    Private Sub RetryAllFailedMenuItem_Click(sender As Object, e As EventArgs) Handles RetryAllFailedMenuItem.Click
        Try
            Dim lista As Generic.List(Of Fichero) = CollectErroneoFiles()
            Dim retried As Integer = 0
            For Each fic As Fichero In lista
                ' Match the failure banner and self-healing: permanent failures are
                ' not retried, quota failures keep their resumable progress, and a
                ' manual individual pause must not keep the task out of the queue.
                If fic.EsErrorPermanente Then Continue For
                fic.ResetearDescarga(preserveProgress:=fic.FailedByQuota OrElse fic.MegaDriveNodeHandle.HasValue OrElse
                                     fic.HasDeliveredOutput)
                fic.PausaIndividual = False
                fic.SetDescargaEstado = Estado.EnCola
                retried += 1
            Next
            Log.WriteWarning("Retrying all failed files: " & retried & "/" & lista.Count)
            RefreshListaDescargas(True)
        Catch ex As Exception
            Log.WriteError("RetryAllFailed failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub RemoveAllFailedMenuItem_Click(sender As Object, e As EventArgs) Handles RemoveAllFailedMenuItem.Click
        Try
            Dim lista As Generic.List(Of Fichero) = CollectErroneoFiles()
            If lista.Count = 0 Then Return
            Dim confirm As String = Language.GetText("Remove all failed confirm").Replace("%N%", lista.Count.ToString())
            If MessageBox.Show(confirm, Language.GetText("Confirmation"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) <> DialogResult.OK Then Return
            Dim deletePart As Boolean = MessageBox.Show(Language.GetText("Remove all failed delete part"), Language.GetText("Confirmation"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes
            For Each fic As Fichero In lista
                ' 提示只承诺删除 .part;保留已交付的成品文件,避免"删 .part"顺手删掉成品。
                fic.MarcadoParaBorrarSoloParcial = deletePart
                Eliminar(fic, deletePart, False)
            Next
            RefreshListaDescargas(True)
        Catch ex As Exception
            Log.WriteError("RemoveAllFailed failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Function PintarVelocidadDescarga(ele As IDescarga) As String
        If ele.DescargaEstado = Estado.Descargando Then
            Return PintarVelocidadDescarga(ele.DescargaVelocidadKBs)
        Else
            Return ""
        End If
    End Function
    Private Function PintarVelocidadDescarga(vel As Decimal) As String
        Dim Dato As String = "KB/s"
        If vel > 1024 Then
            Dato = "MB/s"
            vel = vel / 1024
        End If
        Return vel.ToString("F2") & " " & Dato

    End Function

    Private Function PintarTamano(numBytes As Decimal) As String
        Dim Dato As String = "B"
        If numBytes > 1024 Then
            Dato = "KB"
            numBytes = numBytes / 1024
        End If
        If numBytes > 1024 Then
            Dato = "MB"
            numBytes = numBytes / 1024
        End If
        If numBytes > 1024 Then
            Dato = "GB"
            numBytes = numBytes / 1024
        End If
        If numBytes > 1024 Then
            Dato = "TB"
            numBytes = numBytes / 1024
        End If
        Return numBytes.ToString("F2") & " " & Dato

    End Function


    ''' <summary>列宽上下限(拖拽"无限长"的根因:此前所有列都无 Minimum/MaximumWidth)。</summary>
    Private Sub ApplyColumnWidthLimits()
        Try
            If ListaDescargas Is Nothing OrElse ListaDescargas.AllColumns Is Nothing Then Return
            If ListaDescargas.AllColumns.Count < 10 Then Return
            SetColumnWidthLimit(0, 180, 900)
            SetColumnWidthLimit(1, 40, 64)
            SetColumnWidthLimit(2, 60, 120)
            SetColumnWidthLimit(3, 60, 120)
            SetColumnWidthLimit(4, 90, 320)
            SetColumnWidthLimit(5, 45, 80)
            SetColumnWidthLimit(6, 120, 260)
            SetColumnWidthLimit(7, 55, 120)
            SetColumnWidthLimit(8, 55, 120)
            SetColumnWidthLimit(9, 55, 120)
            SetColumnWidthLimit(10, 96, 320)
            ' 文件名列保持自动吃剩余空间(窗口拉宽不留白);"反向"手感由上下限兜底:它永远不会被压成 0。
            ListaDescargas.AllColumns(0).FillsFreeSpace = True
        Catch ex As Exception
            Log.WriteError("ApplyColumnWidthLimits failed: " & ex.ToString)
        End Try
    End Sub

    Private Sub SetColumnWidthLimit(idx As Integer, minW As Integer, maxW As Integer)
        Try
            Dim col As BrightIdeasSoftware.OLVColumn = ListaDescargas.AllColumns(idx)
            If col Is Nothing Then Return
            col.MinimumWidth = CInt(minW * GetUiScale())
            col.MaximumWidth = CInt(maxW * GetUiScale())
        Catch ex As Exception
            Log.WriteError("SetColumnWidthLimit failed: " & ex.ToString)
        End Try
    End Sub

    ''' <summary>全量列默认:顺序/显隐/宽度。右键恢复与自愈共用,保持行为一致。</summary>
    Private Sub ApplyColumnDefaults()
        Try
            If ListaDescargas Is Nothing OrElse ListaDescargas.AllColumns Is Nothing Then Return
            If ListaDescargas.AllColumns.Count < 10 Then Return
            ApplyColumnWidthLimits()
            Dim widths() As Integer = {240, 44, 76, 84, 112, 55, 144, 92, 92, 68}
            For i As Integer = 0 To 9
                Dim col As BrightIdeasSoftware.OLVColumn = ListaDescargas.AllColumns(i)
                col.Width = CInt(widths(i) * GetUiScale())
                col.IsVisible = i <> 1 AndAlso i <> 2 AndAlso i <> 5 AndAlso i <> 9
                Try
                    col.DisplayIndex = i
                Catch
                End Try
            Next
            ' Name is the native tree column. Priority, downloaded, numeric-only
            ' percentage and remaining bytes stay available from the column menu.
            ListaDescargas.AllColumns(2).IsVisible = False
            ListaDescargas.AllColumns(9).IsVisible = False
            ListaDescargas.AllColumns(0).FillsFreeSpace = True
            For i As Integer = 0 To 9
                If i <> 0 Then
                    Try
                        ListaDescargas.AllColumns(i).FillsFreeSpace = False
                    Catch
                    End Try
                End If
            Next
            queueIdentityColumn.IsVisible = True
            queueIdentityColumn.Width = CInt(124 * GetUiScale())
            PlaceQueueIdentityColumn()
            ListaDescargas.RebuildColumns()
            ThemeManager.RefreshListTheme(ListaDescargas)
            Log.WriteWarning("Applied column defaults (widths/order/visibility).")
        Catch ex As Exception
            Log.WriteError("ApplyColumnDefaults failed: " & ex.ToString)
        End Try
    End Sub

    ''' <summary>
    ''' 坏列状态自愈:RestoreState 读回的持久化宽度若出现关键列被压 0 / 单列上千像素 /
    ''' 可见列总宽远超窗口,即判 corruption。返回 True 表示已重置,调用方负责落盘。
    ''' </summary>
    Private Function RepairColumnStateIfCorrupted() As Boolean
        Try
            If ListaDescargas Is Nothing OrElse ListaDescargas.AllColumns Is Nothing Then Return False
            If ListaDescargas.AllColumns.Count < 10 Then Return False
            Dim hashCol As BrightIdeasSoftware.OLVColumn = ListaDescargas.AllColumns(1)
            Dim nameCol As BrightIdeasSoftware.OLVColumn = ListaDescargas.AllColumns(0)
            If hashCol.Width < 20 OrElse nameCol.Width < 50 Then
                Log.WriteWarning("Column state corrupted (#=" & hashCol.Width & ", Nombre=" & nameCol.Width & "); resetting to defaults.")
                ApplyColumnDefaults()
                Return True
            End If
            Dim total As Integer = 0
            For Each c As BrightIdeasSoftware.OLVColumn In ListaDescargas.AllColumns
                If c.Width < 0 OrElse c.Width > 800 Then
                    Log.WriteWarning("Column state corrupted (col '" & c.Text & "' width=" & c.Width & "); resetting to defaults.")
                    ApplyColumnDefaults()
                    Return True
                End If
                Try
                    If c.IsVisible Then total += c.Width
                Catch
                    total += c.Width
                End Try
            Next
            ' 总宽阈值跟窗口走:上限夹取后合法最大约 2120,固定 2000 会误伤宽屏手动布局。
            Dim totalLimit As Integer = Math.Max(2000, Me.ClientSize.Width * 2)
            If total > totalLimit Then
                Log.WriteWarning("Column state corrupted (visible total=" & total & "); resetting to defaults.")
                ApplyColumnDefaults()
                Return True
            End If
            Return False
        Catch ex As Exception
            Log.WriteError("RepairColumnStateIfCorrupted failed: " & ex.ToString)
            Return False
        End Try
    End Function

    Private Sub ListaDescargas_ColumnWidthChanging(sender As Object, e As ColumnWidthChangingEventArgs) Handles ListaDescargas.ColumnWidthChanging
        ' OLV Minimum/MaximumWidth 不拦截表头拖拽,此处手动夹取,防止再次拖出 0 / 上千像素。
        Try
            Dim olv As BrightIdeasSoftware.ObjectListView = TryCast(sender, BrightIdeasSoftware.ObjectListView)
            If olv Is Nothing OrElse olv.Columns Is Nothing Then Return
            If e.ColumnIndex < 0 OrElse e.ColumnIndex >= olv.Columns.Count Then Return
            Dim col As BrightIdeasSoftware.OLVColumn = TryCast(olv.Columns(e.ColumnIndex), BrightIdeasSoftware.OLVColumn)
            If col Is Nothing Then Return
            If col.MinimumWidth > 0 AndAlso e.NewWidth < col.MinimumWidth Then e.NewWidth = col.MinimumWidth
            If col.MaximumWidth > 0 AndAlso e.NewWidth > col.MaximumWidth Then e.NewWidth = col.MaximumWidth
        Catch ex As Exception
            Log.WriteError("ColumnWidthChanging clamp failed: " & ex.ToString)
        End Try
    End Sub

    ''' <summary>
    ''' P1-10 UI:错误行内联原因首行(截断 40 字)。只读 Fichero.DescripcionError 字段,O(1),
    ''' 可安全跑在 2.3Hz 列表刷新热路径;包级别不扫子文件(展开看各文件原因),外层 Try 已兜底。
    ''' </summary>
    Private Shared Function ShortErrorReason(ele As IDescarga) As String
        Dim fic As Fichero = TryCast(ele, Fichero)
        If fic Is Nothing Then Return Nothing
        Dim msg As String = fic.DescripcionError
        If String.IsNullOrEmpty(msg) Then Return Nothing
        Dim cut As Integer = msg.IndexOf(vbLf)
        If cut >= 0 Then msg = msg.Substring(0, cut)
        msg = msg.Trim().Replace(vbCr, " ").Replace(vbTab, " ")
        If msg.Length > 40 Then msg = msg.Substring(0, 40) & "..."
        If msg.Length = 0 Then Return Nothing
        Return msg
    End Function

    ' P2-11b:左导航分组 + 计数。计数与过滤共用 DownloadEstadoFilter.MatchesScope,所见即所数。
    ' 计数单位是包(列表顶层行),不是文件:此前连包带文件各算一遍,一个 12 文件的完成包
    ' 就贡献 13,导航"已完成(25)"而列表只有 2 个包——口径与所见不一致,现只数包。
    Private _navScope As DownloadEstadoFilter.NavScope = DownloadEstadoFilter.NavScope.All
    Private _updatingNav As Boolean = False

    Private Sub InitNavList()
        ' RC:ItemHeight 跟随 DPI/字体(此前写死 20,大字体下截断)。
        ' 注意:DrawMode=Normal 时 ItemHeight 被忽略,真实行高由字体决定,
        ' 高度必须按 GetItemHeight 实测(见 GetNavActualItemHeight),否则 5 项放不下出竖滚。
        Try
            navListBox.IntegralHeight = False
            navListBox.HorizontalScrollbar = False
            navListBox.ScrollAlwaysVisible = False
        Catch
        End Try
        Try
            navListBox.ItemHeight = Math.Max(CInt(40 * GetUiScale()), navListBox.Font.Height + 14)
        Catch
        End Try
        UpdateNavCounts()
        If navListBox.SelectedIndex < 0 Then navListBox.SelectedIndex = 0
        ApplyNavListColors()
    End Sub

    ''' <summary>左导航真实行高。Normal 模式下 ItemHeight 属性无效,必须用 GetItemHeight 实测,
    ''' 否则按 ItemHeight×5 算出的高度偏小,第 5 项被截断需要手动滚动。</summary>
    Private Function GetNavActualItemHeight() As Integer
        Try
            If navListBox IsNot Nothing AndAlso Not navListBox.IsDisposed AndAlso navListBox.Items.Count > 0 Then
                Dim h As Integer = navListBox.GetItemHeight(0)
                If h > 0 Then Return h
            End If
        Catch
        End Try
        Try
            If navListBox IsNot Nothing AndAlso navListBox.Font IsNot Nothing Then
                Return Math.Max(20, navListBox.Font.Height + 6)
            End If
        Catch
        End Try
        Return 20
    End Function

    ''' <summary>左导航免滚动适配:高度按真实行高×项数一次给够(无竖滚),
    ''' 宽度占满 navPanel;文本超宽时优先加宽面板(≤220),平时无任何滚动条,
    ''' 窄窗口实在加不动才出横滚兜底(此时高度补上横滚条高度,横滚不再顶出竖滚)。</summary>
    Private Sub FitNavListBoxNoScroll()
        If navListBox Is Nothing OrElse navPanel Is Nothing Then Return
        Dim pad As Integer = CInt(8 * GetUiScale())
        navListBox.HorizontalScrollbar = False
        navListBox.Width = Math.Max(40, navPanel.ClientSize.Width - pad * 2)
        navListBox.Height = GetNavActualItemHeight() * navListBox.Items.Count
    End Sub

    Private Sub ApplyNavListColors()
        Try
            If navListBox Is Nothing OrElse navListBox.IsDisposed Then Return
            ' ListBox 不在 ThemeManager 递归覆盖范围,手动同步
            navListBox.BackColor = ThemeManager.GetColor("ControlBack")
            navListBox.ForeColor = ThemeManager.GetColor("Fore")
        Catch ex As Exception
            Log.WriteDebug("ApplyNavListColors failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub navListBox_SelectedIndexChanged(sender As Object, e As EventArgs) Handles navListBox.SelectedIndexChanged
        If _updatingNav Then Return
        Try
            Dim scope As DownloadEstadoFilter.NavScope = DownloadEstadoFilter.NavScope.All
            Select Case navListBox.SelectedIndex
                Case 1
                    scope = DownloadEstadoFilter.NavScope.Downloading
                Case 2
                    scope = DownloadEstadoFilter.NavScope.Waiting
                Case 3
                    scope = DownloadEstadoFilter.NavScope.Failed
                Case 4
                    scope = DownloadEstadoFilter.NavScope.Completed
            End Select
            If scope = _navScope Then Return
            _navScope = scope
            RebuildWorkbenchRoots()
        Catch ex As Exception
            Log.WriteError("navListBox_SelectedIndexChanged failed: " & ex.ToString)
        End Try
    End Sub

    Private Sub UpdateNavCounts()
        If navListBox Is Nothing OrElse navListBox.IsDisposed Then Return
        Dim snapshot As QueueOverview = System.Threading.Volatile.Read(queueOverviewSnapshot)
        Dim totals(4) As Integer
        If snapshot IsNot Nothing Then
            Array.Copy(snapshot.Totals, totals, totals.Length)
        ElseIf ListaPaquetes IsNot Nothing Then
            SyncLock Mutex.ListaDescargas
                For Each package As Paquete In ListaPaquetes
                    CountNavObject(package, totals)
                Next
            End SyncLock
        End If
        Dim changed As Boolean = navListBox.Items.Count <> 5
        Dim texts(4) As String
        Dim keys() As String = {"Nav_All", "Nav_Downloading", "Nav_Waiting", "Nav_Failed", "Nav_Completed"}
        For i As Integer = 0 To 4
            navTitles(i) = Language.GetText(keys(i))
            texts(i) = navTitles(i) & " (" & totals(i).ToString() & ")"
            If navListBox.Items.Count <= i OrElse Not Object.Equals(navListBox.Items(i), texts(i)) Then changed = True
        Next
        navTotals = totals
        If changed Then
            _updatingNav = True
            navListBox.BeginUpdate()
            Try
                While navListBox.Items.Count < 5
                    navListBox.Items.Add("")
                End While
                For i As Integer = 0 To 4
                    If Not Object.Equals(navListBox.Items(i), texts(i)) Then navListBox.Items(i) = texts(i)
                Next
                If navListBox.SelectedIndex < 0 Then navListBox.SelectedIndex = 0
            Finally
                navListBox.EndUpdate()
                _updatingNav = False
            End Try
            navListBox.Invalidate()
        End If
        UpdateWorkbenchHeading()
    End Sub

    ' Top-level package counts use the same scope rules as the task list.


    Private Shared Sub CountNavObject(obj As Object, totals() As Integer)
        totals(0) += 1
        For s As Integer = 1 To 4
            If DownloadEstadoFilter.MatchesScope(obj, CType(s, DownloadEstadoFilter.NavScope)) Then totals(s) += 1
        Next
    End Sub

    ' The tree keeps detached membership, but each row is still the original download model.
    Private queueViewRoots As Paquete() = Array.Empty(Of Paquete)()
    Private queueViewFiles As New Dictionary(Of Paquete, Fichero())()

    Private Sub CaptureQueueTree()
        Dim roots As Paquete()
        Dim children As New Dictionary(Of Paquete, Fichero())()
        SyncLock Mutex.ListaDescargas
            roots = ListaPaquetes.ToArray()
            For Each package As Paquete In roots
                children(package) = If(package.ListaFicheros?.ToArray(), Array.Empty(Of Fichero)())
            Next
        End SyncLock
        queueViewRoots = roots
        queueViewFiles = children
    End Sub

    Private Function GetQueueViewFiles(package As Paquete) As Fichero()
        Dim files As Fichero() = Nothing
        Return If(queueViewFiles.TryGetValue(package, files), files, Array.Empty(Of Fichero)())
    End Function

    Private Sub ApplyNavRoots(Optional replaceObjects As Boolean = False)
        Dim shown As Paquete() = queueViewRoots
        If _navScope <> DownloadEstadoFilter.NavScope.All OrElse queueQuery.Length > 0 Then
            shown = Array.FindAll(shown, AddressOf MatchesQueuePackage)
        End If
        queueVisibleCount = shown.Length
        If replaceObjects Then
            ListaDescargas.SetObjects(shown)
        Else
            ListaDescargas.Roots = shown
            ListaDescargas.BuildList()
        End If
    End Sub

    ' Explicit geometry prevents anchor drift during window resizing.


    Private Sub LayoutDownloadArea()
        Try
            If workbenchReady Then
                LayoutWorkbenchArea()
                Return
            End If
            If ListaDescargas Is Nothing OrElse ListaDescargas.IsDisposed Then Return
            If navPanel Is Nothing OrElse detailPanel Is Nothing Then Return
            If TableLayoutPanel1 Is Nothing OrElse StatusStrip1 Is Nothing Then Return
            Dim top As Integer = LayoutDownloadBanners(TableLayoutPanel1.Bottom) + 2
            Dim bottom As Integer = StatusStrip1.Top - 4
            Dim h As Integer = Math.Max(50, bottom - top)
            ListaDescargas.Top = top
            ListaDescargas.Height = h
            navPanel.Top = top
            navPanel.Height = h
            detailPanel.Top = top
            detailPanel.Height = h

            ' 左栏加宽:列表 Left/Width 同步跟随,否则列表会压到加宽后的侧栏上。
            ' 窄窗口(接近 MinimumSize 640)时按可用空间回退,保证中部列表不被挤没。
            ApplyNavRailWidth()

            ' 左栏纵向分段定位(总览/快捷入口贴在过滤器下方,不随窗口高度拉伸)
            LayoutNavRail()

            ' 右栏详情内部几何跟随宽度变化(标签/值两列按客户区宽度算)
            If detailContentPanel IsNot Nothing AndAlso Not detailContentPanel.IsDisposed AndAlso
               detailContentPanel.Visible Then
                LayoutDetailContent()
            End If
        Catch ex As Exception
            Log.WriteDebug("LayoutDownloadArea failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>左栏宽度单一来源。保证最小宽度下中部列表仍有可用空间(≥320px)。</summary>
    Private Sub ApplyNavRailWidth()
        Try
            If navPanel Is Nothing OrElse ListaDescargas Is Nothing Then Return
            Dim desired As Integer = NavRailWidth
            ' 右侧 detailPanel 与各边距固定占用约 210px(见 Designer 的 x 布局),留 320px 给列表。
            Dim maxAllowed As Integer = Me.ClientSize.Width - 210 - 320
            If maxAllowed < 130 Then maxAllowed = 130
            Dim finalWidth As Integer = Math.Min(desired, maxAllowed)

            If navPanel.Width <> finalWidth Then navPanel.Width = finalWidth
            Dim listLeft As Integer = navPanel.Left + finalWidth + 6
            If ListaDescargas.Left <> listLeft Then ListaDescargas.Left = listLeft
            ListaDescargas.Width = Math.Max(50, detailPanel.Left - 6 - listLeft)
        Catch ex As Exception
            Log.WriteDebug("ApplyNavRailWidth failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub InitDownloadAreaLayout()
        Try
            ' 去掉 Bottom 锚点:高度只由 LayoutDownloadArea 决定,Anchor 不再插手 Height,从根上杜绝漂移。
            ListaDescargas.Anchor = AnchorStyles.Top Or AnchorStyles.Left Or AnchorStyles.Right
            navPanel.Anchor = AnchorStyles.Top Or AnchorStyles.Left
            detailPanel.Anchor = AnchorStyles.Top Or AnchorStyles.Right
        Catch ex As Exception
            Log.WriteDebug("InitDownloadAreaLayout anchor failed: " & Log.SafeException(ex))
        End Try
        LayoutDownloadArea()
    End Sub

    ' 闪烁修复:虚拟模式 TreeListView.RefreshObjects 每个刷新 tick 都重设 SelectedObjects
    ' (先 Clear 再重选),即使选中项未变也会经 Application.Idle 抛 SelectionChanged。
    ' 详情面板显隐/列表让位只取决于"有无选中",故缓存上一次的有无选中,仅在翻转时全量重排。
    Private _lastHasSelection As Boolean = False

    Private Sub ListaDescargas_SelectionChanged(sender As Object, e As EventArgs) Handles ListaDescargas.SelectionChanged
        Dim hasSelection As Boolean = ListaDescargas IsNot Nothing AndAlso ListaDescargas.SelectedObject IsNot Nothing
        Dim presenceChanged As Boolean = hasSelection <> _lastHasSelection
        _lastHasSelection = hasSelection
        ' 同一选中项被周期性重选(有无选中未变)时不再 LayoutDownloadArea,
        ' 避免侧栏每 430ms 被全量重排而持续闪烁;详情数值仍由 UpdateDetailPanel 轻量更新。
        If workbenchReady AndAlso presenceChanged Then LayoutDownloadArea()
        UpdateDetailPanel()
    End Sub

    Private Sub UpdateDetailPanel()
        Try
            If workbenchReady AndAlso Not detailPanel.Visible Then Return
            Dim selected As Collections.IList = ListaDescargas.SelectedObjects
            Dim sel As IDescarga = If(selected.Count = 0, Nothing, TryCast(selected(0), IDescarga))
            If sel Is Nothing Then
                ShowDetailEmptyState()
            Else
                UpdateDetailContent(sel)
                UpdateQueueDetail(selected)
            End If
        Catch ex As Exception
            Log.WriteDebug("UpdateDetailPanel failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>状态本地化文本(ColEstado AspectGetter 的只读镜像,供详情面板复用;改键时两处同步,热路径本身不动)。</summary>
    Private Shared Function EstadoDisplayText(st As Estado) As String
        Select Case st
            Case Estado.EnCola
                Return Language.GetText("In queue")
            Case Estado.CreandoLocal
                Return Language.GetText("Creating files")
            Case Estado.Verificando
                Return Language.GetText("Verifying")
            Case Estado.Erroneo
                Return Language.GetText("Error capital leters")
            Case Estado.Pausado
                Return Language.GetText("Paused")
            Case Estado.Descomprimiendo
                Return Language.GetText("Extracting")
            Case Estado.EsperandoVolumenes
                Return Language.GetText("Waiting for volumes")
            Case Estado.Descargando
                Return Language.GetText("Downloading")
            Case Estado.ComprobandoMD5
                Return Language.GetText("Hashing MD5")
            Case Estado.Completado
                Return Language.GetText("Completed")
            Case Else
                Return "---"
        End Select
    End Function
#End Region

#Region "Gestion lista paquetes y descargas"


    ''' <summary>
    ''' Agregamos paquetes desde la pantalla "Addlinks" o desde la carga inicial
    ''' </summary>
    ''' <param name="Paquete"></param>
    ''' <remarks></remarks>
    Friend Sub AgregarPaquete(ByVal Paquete As Paquete, AgregadoDesdeServidorWeb As Boolean, Optional saveInBackground As Boolean = False)

        SyncLock Mutex.ListaDescargas
            Me.ListaPaquetes.Add(Paquete)
            If String.IsNullOrEmpty(Paquete.Nombre) Then
                Paquete.Nombre = Language.GetText("Package") & " #" & Me.ListaPaquetes.Count.ToString
            End If
        End SyncLock
        Log.WriteError("Package added: " & Paquete.Nombre)

        ReordenarPrioridadPaquetes(True)

        If saveInBackground Then
            SaveImportedQueueInBackground()
        Else
            GuardarFicheroDescargas()
        End If
        ' Small packages expand immediately. Large imports stay collapsed to avoid
        ' building thousands of visible tree rows on the confirmation path.
        If Paquete.ListaFicheros Is Nothing OrElse Paquete.ListaFicheros.Count <= 500 Then ExpandPaquete(Paquete)
        ' P0-4 UI:任务入库后给一次非打断确认(之前只有日志,用户不知道"加上没")。
        ' Web 推送且主窗最小化时不弹(用户不在跟前,状态栏/托盘已有其它反馈位)。
        If Not (AgregadoDesdeServidorWeb AndAlso Me.WindowState = FormWindowState.Minimized) Then
            ToastForm.ShowToast(Me, Language.GetText("Toast_PackageAdded").Replace("%N%", Paquete.Nombre))
        End If
        If Not AgregadoDesdeServidorWeb Then RestaurarVentana()
   
    End Sub

    Friend Function IsPackageQueued(package As Paquete) As Boolean
        SyncLock Mutex.ListaDescargas
            Return ListaPaquetes IsNot Nothing AndAlso ListaPaquetes.Contains(package)
        End SyncLock
    End Function

    ' P-13: batch imports used to fire one Task (and one full-queue serialization)
    ' per package. Coalesce bursts into a single background save; a request that
    ' arrives while a save is running schedules exactly one more pass.
    Private _importSavePending As Integer = 0
    Private _importSaveRunning As Integer = 0

    Friend Sub SaveImportedQueueInBackground()
        System.Threading.Interlocked.Exchange(_importSavePending, 1)
        If System.Threading.Interlocked.CompareExchange(_importSaveRunning, 1, 0) <> 0 Then Return
        System.Threading.Tasks.Task.Run(Sub()
            Try
                Do
                    System.Threading.Interlocked.Exchange(_importSavePending, 0)
                    Try
                        GuardarFicheroDescargas()
                    Catch ex As Exception
                        Log.WriteError("Saving imported package failed: " & Log.SafeException(ex))
                    End Try
                    ' Small coalescing window so consecutive imports share one pass.
                    System.Threading.Thread.Sleep(150)
                Loop While System.Threading.Interlocked.Exchange(_importSavePending, 0) = 1
            Finally
                ' Clear the running flag FIRST, then re-read pending without consuming
                ' it. A request arriving in the tiny window between the loop's last
                ' check and this point still sees running=0 and starts a new pass;
                ' re-entering through the public method keeps the invariant intact.
                ' Reading (CompareExchange with 0,0) instead of consuming the flag
                ' avoids losing a request that lands after the read.
                System.Threading.Interlocked.Exchange(_importSaveRunning, 0)
                If System.Threading.Interlocked.CompareExchange(_importSavePending, 0, 0) = 1 Then
                    Try
                        SaveImportedQueueInBackground()
                    Catch ex As Exception
                        Log.WriteError("Restarting coalesced import save failed: " & Log.SafeException(ex))
                    End Try
                End If
            End Try
        End Sub)
    End Sub

    ''' <summary>在 UI 线程展开指定包(Web 推送走后台线程,必须编组;关闭中直接跳过)。</summary>
    Private Sub ExpandPaquete(ByVal Paquete As Paquete)
        Try
            If Paquete Is Nothing OrElse Me.IsDisposed OrElse Not Me.IsHandleCreated Then Return
            If ListaDescargas.InvokeRequired Then
                Me.Invoke(New Action(Of Paquete)(AddressOf ExpandPaquete), Paquete)
                Return
            End If
            If Me.IsDisposed OrElse ListaDescargas.IsDisposed Then Return
            ListaDescargas.Expand(Paquete)
        Catch ex As Exception
            Log.WriteError("ExpandPaquete failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>
    ''' Guarda en disco el listado de paquetes y descargas.
    ''' P-01: only a shallow reference copy happens under the global queue
    ''' lock. All serialization, DPAPI/AES work and disk IO now run outside it, so a
    ''' 5000-file save no longer blocks the 430ms refresh loop and download workers.
    ''' A structure signature taken before/after the write detects additions or
    ''' removals during the write and schedules a corrective save, preventing a
    ''' stale queue from becoming the persisted state.</summary>
    Private Shared Function QueueStructureSignature(packages As Generic.List(Of Paquete)) As Long
        If packages Is Nothing Then Return 0L
        ' Final review: sig = sig * 31 + count overflows Long after ~13 packages
        ' under VB integer-overflow checks. That exception escaped into
        ' bgwActualizadorDatosDisco and permanently stopped the disk-save worker,
        ' so no queue or config change was ever persisted again. Use only Xor and
        ' shifts (bitwise ops are never overflow-checked) while keeping the
        ' position-sensitive change detection.
        Dim sig As Long = CLng(packages.Count)
        Dim shift As Integer = 0
        For Each p As Paquete In packages
            Dim count As Long = If(p.ListaFicheros Is Nothing, 0L, CLng(p.ListaFicheros.Count))
            sig = sig Xor (count << shift)
            shift = (shift + 7) Mod 32
        Next
        Return sig
    End Function

    Private Sub GuardarFicheroDescargas()
        If System.Threading.Volatile.Read(_startupQueueLoading) Then Return
        Dim snapshot As Generic.List(Of Paquete)
        SyncLock Mutex.ListaDescargas
            If Me.ListaPaquetes Is Nothing Then Return
            snapshot = New Generic.List(Of Paquete)(Me.ListaPaquetes)
        End SyncLock
        Dim before As Long = QueueStructureSignature(snapshot)

        Paquete.GuardarEnFichero(snapshot)
        UltimoGuardadoFichero = Now

        Dim after As Long
        SyncLock Mutex.ListaDescargas
            after = QueueStructureSignature(Me.ListaPaquetes)
        End SyncLock
        If after <> before Then PeticionGuardadoFichero = Now
    End Sub


#End Region

#Region "Background Workers"


    ''' <summary>
    ''' Marshals an error dialog to the UI thread. BackgroundWorker.DoWork handlers run on
    ''' thread-pool threads; calling MsgBox directly can throw InvalidOperationException
    ''' if the form is closing/closed, and produces a parentless dialog. This helper
    ''' checks IsDisposed/IsHandleCreated and uses Invoke; if marshalling is impossible
    ''' (form gone or InvokeRequired check itself fails) the error is logged only.
    ''' </summary>
    Private Sub SafeShowError(message As String)
        Try
            If Me.IsDisposed OrElse Not Me.IsHandleCreated Then
                Log.WriteError("SafeShowError: form not available; message was: " & message)
                Return
            End If
            If Me.InvokeRequired Then
                Me.Invoke(New Action(Of String)(AddressOf SafeShowError), message)
                Return
            End If
            MessageBox.Show(Me, message, Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
        Catch ex As InvalidOperationException
            Log.WriteError("SafeShowError: could not marshal to UI thread: " & ex.ToString & " (original message: " & message & ")")
        Catch ex As Exception
            Log.WriteError("SafeShowError: unexpected failure: " & ex.ToString & " (original message: " & message & ")")
        End Try
    End Sub

    Private Sub bgwComprobarMaxConexiones_DoWork(ByVal sender As Object, ByVal e As DoWorkEventArgs) Handles bgwComprobarMaxConexiones.DoWork
        Dim worker As BackgroundWorker = DirectCast(sender, BackgroundWorker)

        Try
            Log.WriteWarning("Starting worker bgwComprobarMaxConexiones")
            While Not worker.CancellationPending

                If Not Config.CheckUpdates OrElse Config.UpdateManualOnly Then
                    ' No automatic result is posted; check right away if re-enabled.
                    ProximaComprobacionMaxConexiones = Date.MinValue
                ElseIf Now >= ProximaComprobacionMaxConexiones Then
                    Dim intervalHours As Integer = Config.UpdateCheckIntervalHours
                    Dim intervalSeconds As Double = intervalHours * 3600.0
                    If intervalHours <= 0 Then
                        Dim fallbackSeconds As Integer
                        If Not Integer.TryParse(InternalConfiguration.ObtenerValueFromInternalConfig("VERSION_PERIODO_REFRESCO_SEG"), fallbackSeconds) Then
                            fallbackSeconds = 3600
                        End If
                        intervalSeconds = fallbackSeconds
                    End If
                    If intervalSeconds <= 0 Then
                        ProximaComprobacionMaxConexiones = Now.AddDays(1)
                    Else
                        ProximaComprobacionMaxConexiones = Now.AddSeconds(intervalSeconds)
                        Dim url As String = Nothing
                        Dim version As String = Nothing
                        Updater.ComprobarVersionMegadownloader(url, version)
                        Log.WriteWarning("Version checked; next check in " & intervalSeconds & " seconds")
                        If Not worker.CancellationPending AndAlso Not Cerrando AndAlso IsHandleCreated Then
                            BeginInvoke(New Action(Of String, String, Boolean)(AddressOf ApplyUpdateCheckResult), url, version, False)
                        End If
                    End If
                End If

                ' P0-1:不再周期强制 GC/清工作集。旧实现每 60 秒 GC.Collect +
                ' WaitForPendingFinalizers + SetProcessWorkingSetSize，会阻塞所有托管线程并
                ' 在随后访问时制造缺页；如确有泄漏应修泄漏，而不是周期 GC。

                ' Y de paso hacemos un flush de logs
                Log.Flush(False)

                System.Threading.Thread.Sleep(1000)
            End While

            Log.WriteWarning("Stopping worker bgwComprobarMaxConexiones")
        Catch ex As Exception
            Log.WriteError("Error in worker bgwComprobarMaxConexiones: " & ex.ToString)
            SafeShowError(ex.Message) ' 完整堆栈已写入上一行日志,给用户只看消息
        Finally
            bgwComprobarMaxConexionesCompleted = True
        End Try
    End Sub

    Private Sub bgwActualizadorDatosDisco_DoWork(ByVal sender As Object, ByVal e As DoWorkEventArgs) Handles bgwActualizadorDatosDisco.DoWork
        Dim worker As BackgroundWorker = DirectCast(sender, BackgroundWorker)

        Try

            Log.WriteWarning("Starting worker bgwActualizadorDatosDisco")
            ' 验信息并行泵：在途 HTTP 可被 Abort 打断（SendJSON ct 穿透），退出时统一取消。
            Dim verifyCts As New System.Threading.CancellationTokenSource()
            Try
            While Not worker.CancellationPending

                Dim TiempoDormir As Integer = 250

                ' v2.5 beta: 配额期内不做新文件信息校验(每次校验=一次 API 调用,会延长惩罚窗口)。
                Dim quotaHoldVerify As Boolean = MegaQuotaManager.IsQuarantined()
                If quotaHoldVerify Then TiempoDormir = 5000

                ' Account metadata follows the SDK session, not the anonymous quota/credential gate.
                PumpVerifyQueue(verifyCts.Token, Not NecesitaCambiarUsuarioYPassword AndAlso Not quotaHoldVerify)
                If _verifyInflight.Count > 0 Then TiempoDormir = Math.Min(TiempoDormir, 100)

                    ' Miramos si hay que guardar el fichero de downloads
                    ' Se guarda cada 5 segundos siempre O
                    ' Si al menos han pasado 400ms sin peticiones de guardado
                    ' (si un proceso pide 10 veces seguidas que se guarde, solo se guardará una vez,
                    ' no 10 veces, lo cual es innecesario)
                    ' 落盘不受熔断/凭据待换影响(此前整段包在 If 内,60min→2h→6h 的熔断窗口里
                    ' 队列与配置完全不落盘,窗口内崩溃/断电/强杀会丢 FailedByQuota 标记与
                    ' 已 fsync 的分块进度,重启后重复下载再耗配额)。只有验文件信息要让路。

                    If UltimoGuardadoFichero.AddSeconds(5) < Now Or ( _
                       UltimoGuardadoFichero < PeticionGuardadoFichero And _
                       PeticionGuardadoFichero.AddMilliseconds(400) < Now) Then

                        ' One failed save must not terminate the worker: its outer
                        ' Catch ends the While loop, so every later queue/config
                        ' change would silently stop being persisted until restart.
                        Try
                            GuardarFicheroDescargas()
                        Catch ex As Exception
                            Log.WriteError("Saving the download list failed (will retry): " & Log.SafeException(ex))
                        End Try

                    End If

                    If UltimoGuardadoConfig.AddSeconds(5) < Now Or ( _
                      UltimoGuardadoConfig < PeticionGuardadoConfig And _
                      PeticionGuardadoConfig.AddMilliseconds(400) < Now) Then

                        ' Same worker-lifetime guard as the download list above.
                        Try
                            Me.Config.GuardarXML(False)
                            UltimoGuardadoConfig = Now
                        Catch ex As Exception
                            Log.WriteError("Saving the configuration failed (will retry): " & Log.SafeException(ex))
                        End Try

                    End If
                    System.Threading.Thread.Sleep(TiempoDormir)
            End While
            Finally
                ' 退出时打断在途校验 HTTP（Abort 穿透），最多等 5 秒，不卡关闭流程
                Try
                    verifyCts.Cancel()
                Catch
                End Try
                Try
                    Dim pending As New Generic.List(Of System.Threading.Tasks.Task)
                    For Each job As VerifyJob In _verifyInflight.Values
                        If job.Task IsNot Nothing Then pending.Add(job.Task)
                    Next
                    If pending.Count > 0 Then System.Threading.Tasks.Task.WaitAll(pending.ToArray(), 5000)
                Catch
                End Try
                _verifyInflight.Clear()
                Try
                    verifyCts.Dispose()
                Catch
                End Try
            End Try
            Log.WriteWarning("Stopping worker bgwActualizadorDatosDisco")
        Catch ex As Exception
            Log.WriteError("Error in worker bgwActualizadorDatosDisco: " & ex.ToString)
            SafeShowError(ex.Message) ' 完整堆栈已写入上一行日志,给用户只看消息
        Finally
            bgwActualizadorDatosDiscoCompleted = True
        End Try
    End Sub

    Private Const VerifyMaxParallel As Integer = 4

    Private Class VerifyJob
        Public Fic As Fichero
        Public Paq As Paquete
        Public Seq As Long
        Public Err As Conexion.TipoError = Conexion.TipoError.SinErrores
        Public Fault As Exception = Nothing
        Public Task As System.Threading.Tasks.Task = Nothing
    End Class

    Private _verifyInflight As New Generic.Dictionary(Of Fichero, VerifyJob)
    Private _verifySeq As Long = 0

    ''' <summary>
    ''' 验信息泵：挑新文件投递到池线程，收割已完成并串行后处理。
    ''' 投递按列表顺序编号；包命名只认"同包最早投递且无更早在途者"的完成，
    ''' 与串行时代"首个验完命名"结果一致。字典只在 worker 线程碰，无需加锁。
    ''' </summary>
    Private Sub PumpVerifyQueue(ByVal ct As System.Threading.CancellationToken, anonymousAllowed As Boolean)
        Try
            If _verifyInflight.Count > 0 Then
                For Each job As VerifyJob In New Generic.List(Of VerifyJob)(_verifyInflight.Values)
                    If job.Task IsNot Nothing AndAlso job.Task.IsCompleted Then
                        _verifyInflight.Remove(job.Fic)
                        ProcessVerifyResult(job)
                    End If
                Next
            End If
            ' P0-8:全部文件都已验证过时直接 O(1) 返回，不再每 250ms 走完全表。
            If System.Threading.Volatile.Read(_pendingVerifyCandidates) = 0 Then Return
            If _verifyInflight.Count >= VerifyMaxParallel Then Return
            Dim picked As VerifyJob = Nothing
            SyncLock Mutex.ListaDescargas
                For Each paq As Paquete In Me.ListaPaquetes
                    For Each fic As Fichero In paq.ListaFicheros
                        Dim canVerify As Boolean = If(fic.UsesMegaAccount, Not fic.IsMegaAccountConnecting AndAlso Not fic.IsWaitingForFixedAccount AndAlso Not CloudQuotaBlocks(fic) AndAlso fic.DescargaEstado = Estado.EnCola,
                                                      anonymousAllowed AndAlso fic.DescargaEstado <> Estado.Erroneo)
                        If canVerify AndAlso Not fic.DescargaProcesada AndAlso Not _verifyInflight.ContainsKey(fic) Then
                            picked = New VerifyJob()
                            picked.Fic = fic
                            picked.Paq = paq
                            picked.Seq = _verifySeq
                            _verifySeq += 1
                            _verifyInflight(fic) = picked
                            Exit For
                        End If
                    Next
                    If picked IsNot Nothing Then Exit For
                Next
            End SyncLock
            If picked Is Nothing Then Return
            Log.WriteInfo("Updating file info " & picked.Fic.FileID)
            Dim jobRef As VerifyJob = picked
            picked.Task = System.Threading.Tasks.Task.Run(Sub()
                                                              Try
                                                                  Dim e As Conexion.TipoError = Conexion.TipoError.SinErrores
                                                                  jobRef.Fic.ActualizarInformacionFichero(Config, e, False, ct)
                                                                  jobRef.Err = e
                                                              Catch ex As Exception
                                                                  jobRef.Fault = ex
                                                              End Try
                                                          End Sub)
        Catch ex As Exception
            Log.WriteError("PumpVerifyQueue failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>单个验完的后处理（worker 线程串行执行）：与原来单文件分支完全相同的语义。</summary>
    Private Sub ProcessVerifyResult(ByVal job As VerifyJob)
        Try
            If job.Fault IsNot Nothing Then
                If TypeOf job.Fault Is OperationCanceledException Then
                    Log.WriteDebug("Verify aborted for " & job.Fic.FileID)
                Else
                    Log.WriteError("Error retrieving file info " & job.Fic.FileID & ": " & Log.SafeException(job.Fault))
                    ' 必须落到错误态：否则 DescargaProcesada仍为 False 且状态不是 Erroneo，
                    ' PumpVerifyQueue 下一拍会再选中同一个文件，整个队列永久卡在"验证中"且无提示。
                    job.Fic.EstablecerError("The file could not be verified." & vbNewLine & _
                        " * File code: " & job.Fic.FileID & vbNewLine & _
                        " * Error type: Unexpected" & vbNewLine & _
                        " * Internal info: " & job.Fault.Message)
                End If
                Return
            End If
            Dim Err As Conexion.TipoError = job.Err
            If Err = Conexion.TipoError.UsuarioInvalido Then
                ' Si el usuario está mal no vamos a pedir lo mismo 1000 veces seguidas,
                ' abortamos hasta que se cambie el usuario
                NecesitaCambiarUsuarioYPassword = True
                Log.WriteWarning("Error retrieving file info " & job.Fic.FileID & ": " & Err.ToString)
            ElseIf Err = Conexion.TipoError.SinErrores Then
                ' Guardamos!!
                PeticionGuardadoFichero = Now

                Dim canRename As Boolean = True
                For Each other As VerifyJob In _verifyInflight.Values
                    If other.Paq Is job.Paq AndAlso other.Seq < job.Seq Then
                        canRename = False
                        Exit For
                    End If
                Next
                If job.Fic.DescargaProcesada AndAlso job.Paq.PendienteNombrePaquete AndAlso canRename Then
                    ' Issue #4: 多文件包(文件夹/批量)不得取首个文件名当包名建子目录,
                    ' 否则"一个文件名变成文件夹,所有文件挤进去",且原相对子目录被拍平、留下空目录。
                    ' 只有单文件包才保留历史行为(无名包按文件名命名)。
                    Dim filesInPack As Integer = 0
                    Try
                        filesInPack = job.Paq.SnapshotFicheros().Count
                    Catch
                        filesInPack = 0
                    End Try
                    job.Paq.PendienteNombrePaquete = False
                    If filesInPack = 1 Then
                        Dim singleName As String = job.Fic.ObtenerNombreSinExtension
                        If String.IsNullOrEmpty(singleName) Then singleName = Language.GetText("New package")
                        job.Paq.Nombre = singleName
                        If job.Paq.CrearSubdirectorio Then
                            Try
                                job.Paq.RutaLocal = System.IO.Path.Combine(job.Paq.RutaLocal, job.Paq.Nombre)
                                System.IO.Directory.CreateDirectory(job.Paq.RutaLocal)
                                For Each fic As Fichero In job.Paq.SnapshotFicheros()
                                    If Not fic.DescargaComenzada Then
                                        Dim rel As String = If(fic.RutaRelativa, String.Empty)
                                        If String.IsNullOrEmpty(rel) Then
                                            fic.RutaLocal = job.Paq.RutaLocal
                                        Else
                                            Try
                                                fic.RutaLocal = PathGuard.GetSafePathUnderRoot(job.Paq.RutaLocal, rel, allowRoot:=True)
                                                System.IO.Directory.CreateDirectory(fic.RutaLocal)
                                            Catch
                                                fic.RutaLocal = job.Paq.RutaLocal
                                            End Try
                                        End If
                                    End If
                                Next
                            Catch ex As Exception
                                Log.WriteError("Error while creating directory for package " & job.Paq.Nombre & ": " & ex.ToString)
                                ' 后台线程(DoWork)不能直接弹窗:无属主窗体会藏到主窗体后面,用户会以为卡死。
                                ' 走 SafeShowError 编组回 UI 线程显示
                                SafeShowError("Error creating directory: " & ex.Message)
                            End Try
                        End If
                    Else
                        ' 多文件包:包名不再跟随首个文件,文件保持 FinishAddPackage 时
                        ' 已按 RutaRelativa 落好的位置,不再搬移/拍平。
                        If String.IsNullOrEmpty(job.Paq.Nombre) Then
                            Try
                                job.Paq.Nombre = Language.GetText("New package")
                            Catch
                                job.Paq.Nombre = "New package"
                            End Try
                        End If
                    End If
                End If
            Else
                Log.WriteWarning("Error retrieving file info " & job.Fic.FileID & ": " & Err.ToString)
            End If
        Catch ex As Exception
            Log.WriteError("ProcessVerifyResult failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>P0-3/P0-8:短锁拷贝包与文件引用，后续遍历一律在锁外执行。</summary>
    Private Function BuildQueueSnapshot() As Generic.List(Of KeyValuePair(Of Paquete, Generic.List(Of Fichero)))
        Dim snapshot As New Generic.List(Of KeyValuePair(Of Paquete, Generic.List(Of Fichero)))
        SyncLock Mutex.ListaDescargas
            For Each paq As Paquete In Me.ListaPaquetes
                snapshot.Add(New KeyValuePair(Of Paquete, Generic.List(Of Fichero))(paq, paq.SnapshotFicheros()))
            Next
        End SyncLock
        Return snapshot
    End Function

    Private NotInheritable Class UiTickFrame
        Friend StatusRam As String
        Friend StatusProc As String
        Friend StatusEstado As String
        Friend StatusVelocidad As String
        Friend StatusConexiones As String
        Friend TrayText As String
        Friend HasActiveDownloads As Boolean
        Friend Snapshot As Generic.List(Of KeyValuePair(Of Paquete, Generic.List(Of Fichero)))
    End Class

    Private _pendingUiFrame As UiTickFrame
    Private ReadOnly _uiFrameLock As New Object()
    Private _uiFrameScheduled As Integer

    ''' <summary>P0-6:每 tick 只投递一次 UI 编组，承载状态栏/托盘/列表/导航/配额/失败横幅。</summary>
    Private Sub PostUiTickFrame(frame As UiTickFrame)
        SyncLock _uiFrameLock
            _pendingUiFrame = frame
        End SyncLock
        If System.Threading.Interlocked.CompareExchange(_uiFrameScheduled, 1, 0) = 0 Then
            Try
                BeginInvoke(New Action(AddressOf ApplyUiTickFrame))
            Catch ex As InvalidOperationException
                System.Threading.Interlocked.Exchange(_uiFrameScheduled, 0)
            End Try
        End If
    End Sub

    Private Sub ApplyUiTickFrame()
        Try
            If Cerrando OrElse IsDisposed OrElse Not IsHandleCreated Then
                SyncLock _uiFrameLock
                    _pendingUiFrame = Nothing
                End SyncLock
                Return
            End If
            Dim frame As UiTickFrame
            SyncLock _uiFrameLock
                frame = _pendingUiFrame
                _pendingUiFrame = Nothing
            End SyncLock
            If frame Is Nothing Then Return
            Dim showWindow As Boolean = Me.Visible AndAlso WindowState <> FormWindowState.Minimized
            If showWindow Then
                RefreshListaDescargasCore(False, Not frame.HasActiveDownloads)
                SetStatusBar(frame.StatusRam, frame.StatusProc, frame.StatusEstado, frame.StatusVelocidad, frame.StatusConexiones)
                UpdateNavRailOverviewCore()
                ApplyFailureBanner(frame.Snapshot)
            End If
            UpdateQuotaUICore()
            TextoIconoMinimizado(frame.TrayText)
        Catch ex As Exception
            Log.WriteDebug("ApplyUiTickFrame failed: " & Log.SafeException(ex))
        Finally
            System.Threading.Interlocked.Exchange(_uiFrameScheduled, 0)
            Dim reschedule As Boolean
            SyncLock _uiFrameLock
                reschedule = _pendingUiFrame IsNot Nothing
            End SyncLock
            If reschedule AndAlso System.Threading.Interlocked.CompareExchange(_uiFrameScheduled, 1, 0) = 0 Then
                Try
                    BeginInvoke(New Action(AddressOf ApplyUiTickFrame))
                Catch ex As InvalidOperationException
                    System.Threading.Interlocked.Exchange(_uiFrameScheduled, 0)
                End Try
            End If
        End Try
    End Sub

    Private Sub bgwActualizadorListaDescargas_DoWork(ByVal sender As Object, ByVal e As DoWorkEventArgs) Handles bgwActualizadorListaDescargas.DoWork
        Dim worker As BackgroundWorker = DirectCast(sender, BackgroundWorker)
        Dim sw As New System.Diagnostics.Stopwatch
        Dim Flujo As String = ""
        Dim resourceMonitor As ProcessResourceMonitor = Nothing
        Dim monitorFailureLogged As Boolean = False

        Try
            Log.WriteWarning("Starting worker bgwActualizadorListaDescargas")
            While Not worker.CancellationPending
                ' 单点故障防护:单次迭代异常只记日志继续循环,不再整条 worker 死亡
                ' (此前 Try 包在 While 外面,一次异常=列表刷新+状态栏+横幅+倒计时+自动恢复全停摆,且无重启)。
                Try

                sw.Start()
                Flujo = "Checking status" & vbNewLine

                ' Cambio estado + P0-8:状态机在锁外基于同一份快照工作。
                Dim snapshot As Generic.List(Of KeyValuePair(Of Paquete, Generic.List(Of Fichero))) = BuildQueueSnapshot()
                If EstadoAplicacion = TipoEstadoAplicacion.Descargando Then
                    PonerFicherosADescargarDesdeSnapshot(snapshot)
                ElseIf EstadoAplicacion = TipoEstadoAplicacion.Pausa Then
                    PonerFicherosEnPausaDesdeSnapshot(snapshot)
                ElseIf EstadoAplicacion = TipoEstadoAplicacion.Parado Then
                    PararDescargaFicherosDesdeSnapshot(snapshot)
                End If

                Flujo &= "Calculating speed, state, etc" & vbNewLine

                ' Calculo de velocidad, estado y demás datos
                Dim VelocidadGlobal As Decimal = 0

                If worker.CancellationPending Then Exit While
                ' P0-2/P0-3/P0-4/P0-8:同一份引用快照跑完本 tick：
                ' 活跃文件才进全局锁更新进度/ETA；计数在局部变量累加后一次写入；
                ' 包聚合遍历快照、不取全局锁；非活跃文件只清瞬态速度/ETA。
                Dim numActivas As Integer = 0
                Dim numEnCola As Integer = 0
                Dim numErroneas As Integer = 0
                Dim numCompletadas As Integer = 0
                Dim pendingVerify As Integer = 0
                For Each kv As KeyValuePair(Of Paquete, Generic.List(Of Fichero)) In snapshot
                    For Each fic As Fichero In kv.Value
                        Dim estado As Estado = fic.EstadoDescarga
                        If estado = Estado.Descargando OrElse estado = Estado.CreandoLocal OrElse estado = Estado.Verificando Then
                            fic.ActualizarDatosDescarga()
                            estado = fic.EstadoDescarga
                        Else
                            fic.ClearTransientProgress()
                        End If
                        Select Case estado
                            Case Estado.Descargando, Estado.CreandoLocal, Estado.Verificando
                                numActivas += 1
                            Case Estado.EnCola, Estado.Pausado
                                numEnCola += 1
                            Case Estado.Erroneo
                                numErroneas += 1
                            Case Estado.Completado, Estado.ComprobandoMD5, Estado.Descomprimiendo, Estado.EsperandoVolumenes
                                numCompletadas += 1
                        End Select
                        ' 失败且未处理的文件泵不会选（Erroneo 不满足 canVerify），不计入，
                        ' 否则计数永久 >0，验证泵的 250ms 全表扫描退不掉。
                        If Not fic.DescargaProcesada AndAlso estado <> Estado.Erroneo Then pendingVerify += 1
                    Next
                    kv.Key.ActualizarDatosDescarga(kv.Value)
                    VelocidadGlobal += kv.Key.DescargaVelocidadKBs()
                Next
                Me.NumDescargasActivas = numActivas
                Me.NumDescargasEnCola = numEnCola
                Me.NumDescargasErroneas = numErroneas
                Me.NumDescargasCompletadas = numCompletadas
                System.Threading.Volatile.Write(_pendingVerifyCandidates, pendingVerify)

                PublishQueueOverview(snapshot)
                CheckDownloadNotifications(snapshot)

                If worker.CancellationPending Then Exit While

                Flujo &= "Updating download list" & vbNewLine

                VelocidadGlobalDescarga = VelocidadGlobal
                Dim trayText As String = Me.NumDescargasActivas & " " & Language.GetText("active downloads") & " - " & PintarVelocidadDescarga(VelocidadGlobal)


                If worker.CancellationPending Then Exit While

                Flujo &= "Checking if we have finished and we have to turn off the PC" & vbNewLine

                ' Revisamos si hemos terminado y hay que apagar el PC
                RevisarSiHayQueApagarPC()


                Flujo &= "Calculating data (speed, processor and RAM usage, etc)" & vbNewLine
                Dim EstadoTxt As String = Language.GetText("Stopped")
                Dim VelocidadTxt As String = ""
                Select Case EstadoAplicacion
                    Case TipoEstadoAplicacion.Descargando
                        EstadoTxt = Language.GetText("Downloading")
                        If VelocidadGlobalDescarga.HasValue AndAlso VelocidadGlobalDescarga.Value > 0 Then
                            VelocidadTxt = " " & PintarVelocidadDescarga(VelocidadGlobalDescarga.Value)
                        End If
                    Case TipoEstadoAplicacion.Pausa
                        EstadoTxt = Language.GetText("Paused")
                End Select


                ' Calculo procesador y RAM
                Dim RAMStr As String = "-"
                Dim ProcesadorStr As String = "-"
                If System.Threading.Volatile.Read(_resourceMonitoringEnabled) <> 0 Then
                    Try
                        If resourceMonitor Is Nothing Then resourceMonitor = New ProcessResourceMonitor()
                        Dim ramMegabytes As Double
                        Dim cpuPercentage As Double?
                        resourceMonitor.ReadSnapshot(ramMegabytes, cpuPercentage)
                        RAMStr = ramMegabytes.ToString("F2")
                        If cpuPercentage.HasValue Then ProcesadorStr = cpuPercentage.Value.ToString("F2")
                        monitorFailureLogged = False
                    Catch exMonitor As Exception
                        ' A statistics failure must not interrupt queue updates or spam each tick.
                        If Not monitorFailureLogged Then
                            Log.WriteWarning("Process resource monitoring failed: " & Log.SafeException(exMonitor))
                            monitorFailureLogged = True
                        End If
                    End Try
                End If

                Flujo &= "Displaying data in status bar" & vbNewLine

                If Not Config.DownloadSchedule.AllowsDownload(DateTime.Now) Then EstadoTxt = Language.GetText("Schedule_Waiting")
                ' P0-6:本 tick 只投递一次 UI 编组，状态栏/托盘/列表/导航/配额/失败横幅共用一帧。
                Dim frame As New UiTickFrame With {
                    .StatusRam = RAMStr & "MB",
                    .StatusProc = ProcesadorStr & "%",
                    .StatusEstado = EstadoTxt,
                    .StatusVelocidad = VelocidadTxt,
                    .StatusConexiones = Config.ConexionesPorFichero & "/" & Config.DescargasSimultaneas,
                    .TrayText = trayText,
                    .HasActiveDownloads = (numActivas > 0),
                    .Snapshot = snapshot
                }
                PostUiTickFrame(frame)

                If worker.CancellationPending Then Exit While

                ' Dirty trick!!
                Flujo &= "Getting mega:// parameters" & vbNewLine
                ApplicationInstanceManager.GetParameters()

                Flujo &= "Sleeping" & vbNewLine

                ' Final review: an idle-only 1s heartbeat delayed user-visible
                ' actions (start/resume, scheduling, UI state) by up to a second,
                ' because PonerFicherosADescargar runs at the top of this same tick.
                ' Keep the original 430ms cadence. P-03's real gain (moving package
                ' aggregation out of Mutex.ListaDescargas) is unaffected.
                System.Threading.Thread.Sleep(430)

                Flujo &= "Finishing cycle" & vbNewLine

                sw.Stop()
                sw.Reset()

                Catch exIter As Exception
                    Log.WriteError("bgwActualizadorListaDescargas iteration failed, continuing (" & Flujo.Replace(vbNewLine, " ").Trim() & "): " & Log.SafeException(exIter))
                    Try
                        System.Threading.Thread.Sleep(1000)
                    Catch
                    End Try
                End Try

            End While
            Log.WriteWarning("Stopping worker bgwActualizadorListaDescargas")
        Catch ex As Exception
            Log.WriteError("Error in worker bgwActualizadorListaDescargas: " & ex.ToString)
            SafeShowError(ex.Message) ' 完整堆栈已写入上一行日志,给用户只看消息
        Finally
            If sw.ElapsedMilliseconds > 5000 Then
                Log.WriteError("bgwActualizadorListaDescargas was too slow (" & sw.ElapsedMilliseconds & " ms): " & vbNewLine & Flujo)
            End If
            If resourceMonitor IsNot Nothing Then resourceMonitor.Dispose()
            bgwActualizadorListaDescargasCompleted = True
        End Try
    End Sub




    ''' <summary>
    ''' 完成/失败跃迁检测（跑在 430ms 后台循环，无需加锁：所用字段仅本循环读写）。
    ''' 包完成弹一次；文件失败按 tick 合并（单条/汇总），60 秒内已弹 ≥3 条则只记日志防刷屏。
    ''' 任何异常只记 Debug，绝不能掀翻刷新循环。
    ''' </summary>
    Private Sub CheckDownloadNotifications(ByVal snapshot As Generic.List(Of KeyValuePair(Of Paquete, Generic.List(Of Fichero))))
        Try
            Dim now As Date = Now
            While _recentBalloonTimes.Count > 0 AndAlso now.Subtract(_recentBalloonTimes(0)).TotalSeconds > 60
                _recentBalloonTimes.RemoveAt(0)
            End While

            Dim newStates As Generic.Dictionary(Of Fichero, Estado) = _lastFileEstadoScratch
            newStates.Clear()
            Dim newFailures As Generic.List(Of Fichero) = _newFailuresScratch
            newFailures.Clear()
            For Each kv As KeyValuePair(Of Paquete, Generic.List(Of Fichero)) In snapshot
                For Each fic As Fichero In kv.Value
                    Dim st As Estado = fic.EstadoDescarga
                    newStates(fic) = st
                    Dim previousState As Estado
                    If _lastFileEstado.TryGetValue(fic, previousState) AndAlso previousState <> Estado.Erroneo AndAlso st = Estado.Erroneo Then
                        newFailures.Add(fic)
                    End If
                Next
            Next

            Dim stillComplete As Generic.Dictionary(Of Paquete, Boolean) = _notifiedPackagesScratch
            stillComplete.Clear()
            For Each kv As KeyValuePair(Of Paquete, Generic.List(Of Fichero)) In snapshot
                If kv.Value.Count = 0 Then Continue For
                Dim allDone As Boolean = True
                For Each fic As Fichero In kv.Value
                    If fic.EstadoDescarga <> Estado.Completado Then
                        allDone = False
                        Exit For
                    End If
                Next
                If allDone Then
                    stillComplete(kv.Key) = True
                    If Not _notifiedPackages.ContainsKey(kv.Key) Then
                        _notifiedPackages(kv.Key) = True
                        _recentBalloonTimes.Add(now)
                        ShowBalloonTip(Language.GetText("Notify_PackageDone_Title"), _
                            Language.GetText("Notify_PackageDone_Body").Replace("%N%", kv.Key.Nombre), ToolTipIcon.Info)
                    End If
                End If
            Next
            ' 交换缓冲：本 tick 的填充结果成为下一 tick 的比较基准，旧基准清空后复用。
            _lastFileEstadoScratch = _lastFileEstado
            _lastFileEstado = newStates
            _notifiedPackagesScratch = _notifiedPackages
            _notifiedPackages = stillComplete

            If newFailures.Count = 1 AndAlso _recentBalloonTimes.Count < 3 Then
                Dim fic As Fichero = newFailures(0)
                _recentBalloonTimes.Add(now)
                ShowBalloonTip(Language.GetText("Notify_Failed_Title"), _
                    fic.NombreFichero & vbCrLf & If(fic.UsesMegaAccount, DownloadAdvice.FirstLine(fic.DescripcionError),
                        DownloadAdvice.Describe(fic.DescripcionError, fic.FailedByQuota, fic.EsErrorPermanente)), ToolTipIcon.Warning)
            ElseIf newFailures.Count > 1 AndAlso _recentBalloonTimes.Count < 3 Then
                _recentBalloonTimes.Add(now)
                ShowBalloonTip(Language.GetText("Notify_Failed_Title"), _
                    Language.GetText("Notify_FailedMany_Body").Replace("%N%", newFailures.Count.ToString()), ToolTipIcon.Warning)
            ElseIf newFailures.Count > 0 Then
                Log.WriteWarning(newFailures.Count.ToString() & " new download failures suppressed from balloon (flood guard).")
            End If
        Catch ex As Exception
            Log.WriteDebug("CheckDownloadNotifications failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>托盘气泡（调用方可为后台线程，内部编组到 UI）。超长截断，窗体销毁中直接丢弃。</summary>
    Private Sub ShowBalloonTip(ByVal title As String, ByVal text As String, ByVal icon As ToolTipIcon)
        Try
            If Me.IsDisposed OrElse Me.Disposing OrElse Not Me.IsHandleCreated Then Return
            If Me.InvokeRequired Then
                Me.BeginInvoke(New Action(Of String, String, ToolTipIcon)(AddressOf ShowBalloonTip), title, text, icon)
                Return
            End If
            If String.IsNullOrEmpty(text) Then Return
            If text.Length > 250 Then text = text.Substring(0, 250) & "..."
            IconoMinimizado.ShowBalloonTip(10000, title, text, icon)
        Catch ex As Exception
            Log.WriteDebug("ShowBalloonTip failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub IconoMinimizado_BalloonTipClicked(sender As Object, e As EventArgs) Handles IconoMinimizado.BalloonTipClicked
        Try
            RestaurarVentana()
        Catch ex As Exception
            Log.WriteDebug("BalloonTipClicked restore failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub bgwActualizadorListaDescargas_RunWorkerCompleted(sender As Object, e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bgwActualizadorListaDescargas.RunWorkerCompleted
        bgwActualizadorListaDescargasCompleted = True
        ' 看门狗:非关闭流程中的 worker 结束=异常穿透(内层已尽力自保),3 秒后自救重启。
        ' 关闭时 Cerrando/_ForzarCierre/Disposed 必有一真,不重启,不卡退出流程。
        Try
            If e.Cancelled Then Return
            If Cerrando OrElse _ForzarCierre OrElse Me.IsDisposed OrElse Me.Disposing OrElse Not Me.IsHandleCreated Then Return
            Log.WriteError("bgwActualizadorListaDescargas ended unexpectedly; restarting in 3s.")
            System.Threading.Tasks.Task.Run(Sub()
                                                System.Threading.Thread.Sleep(3000)
                                                Try
                                                    If Cerrando OrElse _ForzarCierre OrElse Me.IsDisposed OrElse Me.Disposing OrElse Not Me.IsHandleCreated Then Return
                                                    If bgwActualizadorListaDescargas.IsBusy Then Return
                                                    bgwActualizadorListaDescargasCompleted = False
                                                    bgwActualizadorListaDescargas.RunWorkerAsync()
                                                Catch ex As Exception
                                                    Log.WriteError("bgwActualizadorListaDescargas restart failed: " & Log.SafeException(ex))
                                                End Try
                                            End Sub)
        Catch ex As Exception
            Log.WriteError("bgwActualizadorListaDescargas watchdog failed: " & Log.SafeException(ex))
        End Try
    End Sub
    Private Sub bgwActualizadorDatosDisco_RunWorkerCompleted(sender As Object, e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bgwActualizadorDatosDisco.RunWorkerCompleted
        bgwActualizadorDatosDiscoCompleted = True
    End Sub
    Private Sub bgwComprobarMaxConexiones_RunWorkerCompleted(sender As Object, e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bgwComprobarMaxConexiones.RunWorkerCompleted
        bgwComprobarMaxConexionesCompleted = True
    End Sub

    Private Sub bgwDescompresor_RunWorkerCompleted(sender As Object, e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bgwDescompresor.RunWorkerCompleted
        ' P1-2:解压 worker 看门狗。该 worker 是常驻循环(While Not CancellationPending),
        ' 正常只在关闭(CancelAsync)时结束;非关闭流程中结束 = 异常穿透 = worker 已死,
        ' 此后整个解压队列无人消费,直到重启进程。此前此处理只置标志不重启。
        ' 3 秒后自救重启,与 bgwActualizadorListaDescargas 看门狗同构。
        ' 关闭时 Cerrando/_ForzarCierre/Disposed 必有一真,不重启,不卡退出流程。
        Try
            If e.Cancelled Then Return
            If Cerrando OrElse _ForzarCierre OrElse Me.IsDisposed OrElse Me.Disposing OrElse Not Me.IsHandleCreated Then Return

            ' P1-2:重启防风暴。上一轮存活不足 30s 视为崩溃,连续 5 次放弃重启。
            If _descompresorLastStartUtc <> DateTime.MinValue AndAlso _
               (DateTime.UtcNow - _descompresorLastStartUtc).TotalSeconds < 30 Then
                _descompresorCrashCount += 1
                If _descompresorCrashCount >= 5 Then
                    Log.WriteError("bgwDescompresor crashed " & _descompresorCrashCount.ToString() &
                                    " times in a row; giving up on auto-restart. The extraction queue stays stalled until the app is restarted.")
                    Return
                End If
            Else
                _descompresorCrashCount = 0
            End If

            Log.WriteError("bgwDescompresor ended unexpectedly; restarting in 3s.")
            System.Threading.Tasks.Task.Run(Sub()
                                                System.Threading.Thread.Sleep(3000)
                                                Try
                                                    If Cerrando OrElse _ForzarCierre OrElse Me.IsDisposed OrElse Me.Disposing OrElse Not Me.IsHandleCreated Then Return
                                                    If bgwDescompresor.IsBusy Then Return
                                                    _descompresorLastStartUtc = DateTime.UtcNow
                                                    bgwDescompresor.RunWorkerAsync()
                                                Catch ex As Exception
                                                    Log.WriteError("bgwDescompresor restart failed: " & Log.SafeException(ex))
                                                End Try
                                            End Sub)
        Catch ex As Exception
            Log.WriteError("bgwDescompresor watchdog failed: " & Log.SafeException(ex))
        End Try
    End Sub

    ''' <summary>P0-8:快照可能已过期。动作前确认文件仍在队列里，避免和删除并发时
    ''' 启动/恢复一个已经被移除的任务。</summary>
    Private Function QueueContainsFile(package As Paquete, file As Fichero) As Boolean
        SyncLock Mutex.ListaDescargas
            Return QueueContainsFileLocked(package, file)
        End SyncLock
    End Function

    ' Caller must hold Mutex.ListaDescargas.
    Private Function QueueContainsFileLocked(package As Paquete, file As Fichero) As Boolean
        If package Is Nothing OrElse file Is Nothing OrElse Me.ListaPaquetes Is Nothing Then Return False
        If Not Me.ListaPaquetes.Contains(package) Then Return False
        Return package.ListaFicheros IsNot Nothing AndAlso package.ListaFicheros.Contains(file)
    End Function

    ' Caller must hold Mutex.ListaDescargas.
    ''' <summary>P0-8:一次加锁建立“仍在队列中”的成员集合。批量动作逐项调用
    ''' List.Contains 会把一次 tick 拖成 O(n²);成员检查应为 O(1)。</summary>
    Private Function BuildQueuedFilesSnapshot() As HashSet(Of Fichero)
        Dim files As New HashSet(Of Fichero)()
        If Me.ListaPaquetes Is Nothing Then Return files
        For Each package As Paquete In Me.ListaPaquetes
            If package IsNot Nothing AndAlso package.ListaFicheros IsNot Nothing Then
                files.UnionWith(package.ListaFicheros)
            End If
        Next
        Return files
    End Function

    Private Sub PonerFicherosADescargar()
        PonerFicherosADescargarDesdeSnapshot(BuildQueueSnapshot())
    End Sub

    Private Sub PonerFicherosADescargarDesdeSnapshot(snapshot As Generic.List(Of KeyValuePair(Of Paquete, Generic.List(Of Fichero))))
        SyncLock Me
        If Not ScheduleAllowsStart() Then Return
        Dim ColaDescarga As New Generic.List(Of KeyValuePair(Of Paquete, Fichero)) ' Lista de ficheros en cola
        Dim ColaDescargaPausa As New Generic.List(Of KeyValuePair(Of Paquete, Fichero)) ' Lista de ficheros pausados en cola
        Dim ColaReseteo As New Generic.List(Of KeyValuePair(Of Paquete, Fichero)) ' Lista de ficheros a resetear
        Dim NumFicherosDescargando As Integer = 0
        Dim NumConexionesAbiertas As Integer = 0

        Dim configConexionesPorFichero As Integer = Config.ConexionesPorFichero
        Dim ResetearErrores As Boolean = Config.ResetearErrores
        Dim ResetearErroresPeriodo As Integer = Config.ResetearErroresPeriodoMinutos
        ' v2.5 beta: 配额熔断状态。配额期内不唤醒配额失败项、不开新任务；到期后配额失败项立即唤醒。
        Dim quotaHold As Boolean = MegaQuotaManager.IsQuarantined()
        ' P1:配额到期唤醒必须独立于自愈开关。WakeQuotaFailedItems 的唯一旧出口藏在下面
        ' If ResetearErrores 分支里,用户关掉"失败自愈"后横幅消失、倒计时归零,失败项却永久停在
        ' Erroneo——发布说明承诺的行为静默失效。此处熔断解除边沿直接复用 WakeQuotaFailedItems。
        Static quotaHoldPrev As Boolean = False
        Try
            If quotaHoldPrev AndAlso Not quotaHold Then WakeQuotaFailedItems()
        Catch ex As Exception
            Log.WriteError("Quota auto-wake failed: " & Log.SafeException(ex))
        End Try
        quotaHoldPrev = quotaHold

        Dim breakthrough = MegaQuotaManager.IsBreakthroughMode()
        Dim retryBefore = Now.AddMinutes(-Math.Max(1, ResetearErroresPeriodo))
        For Each kv In snapshot
            For Each Fichero In kv.Value
                If Fichero.DescargaEstado <> Estado.Erroneo OrElse Fichero.EsErrorPermanente Then Continue For
                Dim retryDue = Fichero.FechaUltimoError.GetValueOrDefault() < retryBefore
                If Fichero.UsesMegaAccount Then
                    If CanRetryMegaAccountFailure(Fichero, retryDue, ResetearErrores) Then ColaReseteo.Add(New KeyValuePair(Of Paquete, Fichero)(kv.Key, Fichero))
                ElseIf ResetearErrores OrElse breakthrough Then
                    If Fichero.FailedByQuota Then
                        If If(breakthrough, retryDue, Not quotaHold) Then ColaReseteo.Add(New KeyValuePair(Of Paquete, Fichero)(kv.Key, Fichero))
                    ElseIf ResetearErrores AndAlso retryDue Then
                        ColaReseteo.Add(New KeyValuePair(Of Paquete, Fichero)(kv.Key, Fichero))
                    End If
                End If
            Next
        Next
        If ColaReseteo.Count > 0 Then
            ' P0-8:快照可能已过期。一次加锁建立成员集合,避免每个候选都做
            ' List.Contains——整批失败项在同一 tick 到期时那是 O(n²)
            ' (5 万项可达数秒,还会拖住本 tick 的启动/状态更新)。
            Dim queuedFiles As HashSet(Of Fichero)
            SyncLock Mutex.ListaDescargas
                queuedFiles = BuildQueuedFilesSnapshot()
            End SyncLock
            For Each item In ColaReseteo
                If Not queuedFiles.Contains(item.Value) Then Continue For
                item.Value.ResetearDescarga(preserveProgress:=True)
                item.Value.SetDescargaEstado = Estado.EnCola
                Log.WriteInfo("Retrying file " & item.Value.FileID & " automatically.")
            Next
        End If


        For Each kv In snapshot
            For Each Fichero As Fichero In kv.Value

                Dim backendAllowsStart As Boolean = If(Fichero.UsesMegaAccount,
                    Fichero.HasRecordedMegaAccountOutput OrElse (Not Fichero.IsMegaAccountConnecting AndAlso Not Fichero.IsWaitingForFixedAccount AndAlso Not CloudQuotaBlocks(Fichero)), Not quotaHold)
                If Fichero.DescargaEstado = Estado.EnCola And Fichero.DescargaProcesada AndAlso Not Fichero.PausaIndividual AndAlso backendAllowsStart Then
                    ColaDescarga.Add(New KeyValuePair(Of Paquete, Fichero)(kv.Key, Fichero))
                ElseIf Fichero.DescargaEstado = Estado.Pausado AndAlso Not Fichero.PausaIndividual AndAlso backendAllowsStart Then
                    ColaDescargaPausa.Add(New KeyValuePair(Of Paquete, Fichero)(kv.Key, Fichero))
                ElseIf Fichero.DescargaEstado = Estado.Descargando Or (Fichero.DescargaEstado = Estado.Pausado And Fichero.PausaIndividual) Then
                    ' Las pausas individuales significa que el resto de ficheros está descargando, pero el fichero pausado no, por tanto no abrimos nuevas conexiones
                    NumFicherosDescargando += 1
                    Dim NumConAbiertas As Integer = Fichero.NumeroConexionesAbiertas
                    If NumConAbiertas = 0 Then
                        NumConAbiertas = If(Fichero.UsesMegaAccount, 1, configConexionesPorFichero) ' Todavía no está descargando pero empezará en breve
                    End If
                    NumConexionesAbiertas += NumConAbiertas
                ElseIf Fichero.DescargaEstado = Estado.CreandoLocal Or Fichero.DescargaEstado = Estado.Verificando Then
                    NumFicherosDescargando += 1
                    NumConexionesAbiertas += If(Fichero.UsesMegaAccount, 1, configConexionesPorFichero)
                End If

            Next
        Next

        Dim ConexionesPorAbrir As Integer
        SyncLock Mutex.NumeroConexionesMaxima
            ConexionesPorAbrir = Me.NumeroConexionesMaxima - NumConexionesAbiertas
        End SyncLock
        Dim FicherosPorAbrir As Integer = Config.DescargasSimultaneas - NumFicherosDescargando

        ' P0-8: 启动/恢复动作与删除共享 ListaDescargas 锁，避免快照过期后把已删除任务拉起来。
        SyncLock Mutex.ListaDescargas
            For Each item In ColaDescargaPausa ' Primero reanudamos los ficheros en pausa y luego el resto
                Dim Fichero As Fichero = item.Value
                If ConexionesPorAbrir > 0 AndAlso FicherosPorAbrir > 0 AndAlso QueueContainsFileLocked(item.Key, Fichero) Then
                    Log.WriteInfo("Continuing paused file download " & Fichero.NombreFichero)
                    Fichero.[Resume]()
                    ConexionesPorAbrir -= If(Fichero.UsesMegaAccount, 1, Fichero.NumeroConexionesAbiertas)
                    FicherosPorAbrir -= 1
                End If
            Next
            For Each item In ColaDescarga
                Dim Fichero As Fichero = item.Value
                If ConexionesPorAbrir > 0 AndAlso FicherosPorAbrir > 0 AndAlso QueueContainsFileLocked(item.Key, Fichero) Then
                    ' One logical queue slot per SDK transfer; socket scheduling belongs to the SDK.
                    Dim ConexionesParaEstaDescarga As Integer = If(Fichero.UsesMegaAccount, 1, configConexionesPorFichero)
                    If ConexionesPorAbrir < ConexionesParaEstaDescarga Then ConexionesParaEstaDescarga = ConexionesPorAbrir
                    Log.WriteInfo("Starting file download " & Fichero.NombreFichero)
                    Fichero.Start(Me.Config, ConexionesParaEstaDescarga)
                    ConexionesPorAbrir -= ConexionesParaEstaDescarga
                    FicherosPorAbrir -= 1
                End If
            Next
        End SyncLock
        End SyncLock
    End Sub

    ''' <summary>强制恢复一个文件。返回 Nothing 表示已执行恢复;否则返回阻止原因(同时已弹提示)。</summary>
    Private Function ForzarDescarga(Fichero As Fichero) As String
        Dim blocked As String = ScheduleStartBlockReason()
        If blocked IsNot Nothing Then
            ToastForm.ShowToast(Me, blocked)
            Return blocked
        End If
        If CloudQuotaBlocks(Fichero) Then
            Dim quotaText As String = CloudQuotaText(MegaAccountService.Current.GetStatus(Fichero.MegaAccountEmail))
            ToastForm.ShowToast(Me, quotaText)
            Return quotaText
        End If
        Log.WriteInfo("Forcing download" & Fichero.NombreFichero)
        Dim realizado As Boolean = False
        SyncLock Mutex.ListaDescargas
            If Fichero.DescargaEstado = Estado.Pausado Then
                Fichero.PausaIndividual = False
                Fichero.DescargaIndividual = True
                Fichero.Resume()
                realizado = True
            ElseIf Fichero.DescargaEstado = Estado.EnCola And Fichero.DescargaProcesada Then
                Fichero.PausaIndividual = False
                Fichero.DescargaIndividual = True
                Fichero.Start(Me.Config, Me.Config.ConexionesPorFichero)
                realizado = True
            ElseIf Fichero.DescargaEstado = Estado.Erroneo AndAlso Not Fichero.EsErrorPermanente Then
                Fichero.ResetearDescarga(preserveProgress:=Fichero.FailedByQuota OrElse Fichero.MegaDriveNodeHandle.HasValue OrElse Fichero.HasDeliveredOutput)
                Fichero.PausaIndividual = False
                Fichero.SetDescargaEstado = Estado.EnCola
                Fichero.DescargaIndividual = True
                Fichero.Start(Me.Config, Me.Config.ConexionesPorFichero)
                realizado = True
            End If
        End SyncLock
        If Not realizado Then Return "Nothing to resume"
        Return Nothing
    End Function
    Private Sub QuitarDescargasIndividuales()
        SyncLock Mutex.ListaDescargas
            For Each paq As Paquete In Me.ListaPaquetes
                For Each Fichero As Fichero In paq.ListaFicheros
                    Fichero.DescargaIndividual = False
                Next
            Next
        End SyncLock
    End Sub

    Private Sub PonerFicherosEnPausa()
        PonerFicherosEnPausaDesdeSnapshot(BuildQueueSnapshot())
    End Sub

    Private Sub PonerFicherosEnPausaDesdeSnapshot(snapshot As Generic.List(Of KeyValuePair(Of Paquete, Generic.List(Of Fichero))))
        SyncLock Me
            For Each kv In snapshot
                For Each Fichero As Fichero In kv.Value
                    If (Fichero.DescargaEstado = Estado.Descargando And Not Fichero.DescargaIndividual) Or Fichero.DescargaEstado = Estado.CreandoLocal Then
                        If Not QueueContainsFile(kv.Key, Fichero) Then Continue For
                        Log.WriteInfo("Pausing file " & Fichero.NombreFichero)
                        Fichero.Pause()
                    End If
                Next
            Next
        End SyncLock
    End Sub
    Private Sub QuitarPausasIndividuales()
        SyncLock Mutex.ListaDescargas
            For Each paq As Paquete In Me.ListaPaquetes
                For Each Fichero As Fichero In paq.ListaFicheros
                    Fichero.PausaIndividual = False
                Next
            Next
        End SyncLock
    End Sub
    Private Sub PonerFicheroEnPausa(ByVal Fichero As Fichero)
        SyncLock Mutex.ListaDescargas
            If Fichero.DescargaEstado = Estado.Descargando Or Fichero.DescargaEstado = Estado.CreandoLocal Then
                Log.WriteInfo("Pausing file " & Fichero.NombreFichero)
                Fichero.PausaIndividual = True
                Fichero.Pause()
                If Not Fichero.UsesMegaAccount Then ThrottledStreamController.GetController.Abortar(Fichero.FileID)
            End If
        End SyncLock
    End Sub

    Private Sub PararDescargaFicheros()
        PararDescargaFicherosDesdeSnapshot(BuildQueueSnapshot())
    End Sub

    Private Sub PararDescargaFicherosDesdeSnapshot(snapshot As Generic.List(Of KeyValuePair(Of Paquete, Generic.List(Of Fichero))))
        SyncLock Me
            For Each kv In snapshot
                For Each Fichero As Fichero In kv.Value
                    If (Fichero.DescargaEstado = Estado.Descargando AndAlso
                        (Not Fichero.DescargaIndividual OrElse (Cerrando AndAlso Fichero.MegaDriveNodeHandle.HasValue))) OrElse
                       Fichero.DescargaEstado = Estado.Pausado OrElse Fichero.DescargaEstado = Estado.CreandoLocal Then
                        If Not QueueContainsFile(kv.Key, Fichero) Then Continue For
                        Log.WriteInfo("Stopping file " & Fichero.NombreFichero)
                        Fichero.Stop()
                    End If
                Next
            Next
        End SyncLock
    End Sub

    Private Sub EsperarParadaDescargasYWorkers()
        Dim TodosFinalizados As Boolean = False
        Dim TimeoutSeg As Integer = 15
        Integer.TryParse(InternalConfiguration.ObtenerValueFromInternalConfig("TIMEOUT_CLOSE"), TimeoutSeg)
        Dim Ini As Date = Now
        While Not TodosFinalizados

            TodosFinalizados = True
            SyncLock Mutex.ListaDescargas
                For Each paq As Paquete In Me.ListaPaquetes
                    For Each Fichero As Fichero In paq.ListaFicheros
                        ' B2-⑩:关闭必须等瞬态(此前只等 Descargando/Pausado,CreandoLocal/
                        ' Verificando/解压/MD5 回补中的任务会被撕裂存盘且关后复活)。
                        ' P2-2:Pausado 不再入等待集——它是稳态(下载器已被
                        ' PararDescargaFicheros 停止,分块进度由磁盘 worker 落盘),
                        ' 且重启时 Paquete.MarcarFicherosComoParados 会把它归一化回
                        ' EnCola;留着它只会让每次带暂停任务的关闭都白等满超时。
                        If Fichero.DescargaEstado = Estado.Descargando Or _
                           Fichero.DescargaEstado = Estado.CreandoLocal Or _
                           Fichero.DescargaEstado = Estado.Verificando Or _
                           Fichero.DescargaEstado = Estado.ComprobandoMD5 Then
                            TodosFinalizados = False
                        End If
                    Next
                Next
            End SyncLock

            If Not bgwActualizadorDatosDiscoCompleted Then TodosFinalizados = False
            If Not bgwComprobarMaxConexionesCompleted Then TodosFinalizados = False
            If Not bgwActualizadorListaDescargasCompleted Then TodosFinalizados = False
            If DescompresorController.GetController.IsExtracting OrElse bgwDescompresor.IsBusy Then TodosFinalizados = False
            ' P2-2: pump the message loop instead of Thread.Sleep. Sleeping on the UI
            ' thread stopped the pump, so BackgroundWorker completions marshaled back
            ' to the UI thread (several "Completed" flags above are set from
            ' RunWorkerCompleted) could never fire — the loop then always burned the
            ' full timeout with a frozen UI. DoEvents lets those handlers run so the
            ' loop exits as soon as everything is genuinely done. Reentrancy during
            ' shutdown is already guarded by Cerrando/_ForzarCierre in the workers.
            ' R2: DoEvents alone is NOT a wait - with an empty queue it returns immediately,
            ' which measured ~174,000 iterations/sec here, each one taking
            ' Mutex.ListaDescargas above and walking the whole download list. That burns a
            ' core for the full TIMEOUT_CLOSE and starves the very threads we are waiting for
            ' (they need the same lock, e.g. DescompresionFinalizada_EventHandler). Sleep(50)
            ' keeps the pump - RunWorkerCompleted only needs ~20 Hz - without the spin.
            System.Windows.Forms.Application.DoEvents()
            System.Threading.Thread.Sleep(50)

            If Ini.AddSeconds(TimeoutSeg) < Now Then TodosFinalizados = True
        End While
        If Ini.AddSeconds(TimeoutSeg) < Now Then
            Log.WriteInfo("We have waited " & TimeoutSeg & " seconds... we can't wait more!")
        End If


    End Sub

    Private autoShutdownCheckPending As Integer

    Private Function DownloadsCompleted() As Boolean
        Dim hasFiles As Boolean = False
        SyncLock Mutex.ListaDescargas
            For Each package As Paquete In ListaPaquetes
                For Each file As Fichero In package.ListaFicheros
                    If file.DescargaEstado <> Estado.Completado Then Return False
                    hasFiles = True
                Next
            Next
        End SyncLock
        Return hasFiles
    End Function

    Private Sub RevisarSiHayQueApagarPC()
        If Cerrando OrElse Not Config.ApagarPC OrElse Not DownloadsCompleted() Then Return
        If System.Threading.Interlocked.CompareExchange(autoShutdownCheckPending, 1, 0) <> 0 Then Return
        Try
            BeginInvoke(New Action(AddressOf CheckAutoShutdownOnUi))
        Catch ex As InvalidOperationException
            System.Threading.Interlocked.Exchange(autoShutdownCheckPending, 0)
        End Try
    End Sub

    Private Sub CheckAutoShutdownOnUi()
        Try
            If Cerrando OrElse _ForzarCierre OrElse Not Config.ApagarPC Then Return
            For Each frm As Form In Application.OpenForms
                If TypeOf frm Is Configuration AndAlso frm.Visible Then Return
            Next
            ' The queue may have changed between the worker's check and this callback.
            If Not DownloadsCompleted() Then Return
            Log.WriteWarning("Turning off PC automatically")
            Process.Start("shutdown", "/s /t 60 /c """ & Language.GetText("Turning off in 60 seconds") & """")
            _ForzarCierre = True
            Close()
        Finally
            System.Threading.Interlocked.Exchange(autoShutdownCheckPending, 0)
        End Try
    End Sub

#End Region

#Region "Manejo orden y prioridad de cola"

    ''' <summary>
    ''' Reordena la prioridad en base al orden interno (el orden de la lista de paquetes y descarga se toma como 
    ''' referencia a la hora de pintar la prioridad)
    ''' </summary>
    ''' <remarks>Se debe llamar a esta función cada vez que se modifica la lista de paquetes y descarga</remarks>
    Private Sub ReordenarPrioridadPaquetes(RefrescarFicheros As Boolean)
        Dim i As Integer = 0
        SyncLock Mutex.ListaDescargas
            For Each paquete As Paquete In Me.ListaPaquetes
                i += 1
                paquete.SetDescargaPrioridad = i
                If paquete.ListaFicheros IsNot Nothing Then
                    For Each fichero As Fichero In paquete.ListaFicheros
                        i += 1
                        fichero.SetDescargaPrioridad = i
                    Next
                End If
            Next
        End SyncLock
        If RefrescarFicheros Then
            RefreshListaDescargas(RefrescarFicheros)
        End If
    End Sub



    ''' <summary>
    ''' Define el comportamiento del listView cuando se arrastra un elemento (drag and drop)
    ''' </summary>
    ''' <param name="sender"></param>
    ''' <param name="e"></param>
    ''' <remarks></remarks>
    Private Sub ListaDescargas_DragDrop(sender As Object, e As System.Windows.Forms.DragEventArgs) Handles ListaDescargas.DragDrop
        If e.Data.GetData("BrightIdeasSoftware.OLVListItem") IsNot Nothing Then
            ' Nothing, dropSink_ModelDropped will handle
        Else
            Main_DragDrop(sender, e) ' File drag & drop
        End If
    End Sub

    ''' <summary>
    ''' Define el comportamiento del listView cuando se arrastra un elemento (drag and drop)
    ''' </summary>
    ''' <param name="sender"></param>
    ''' <param name="e"></param>
    ''' <remarks></remarks>
    Private Sub ListaDescargas_CanDrop(sender As Object, e As BrightIdeasSoftware.OlvDropEventArgs) Handles ListaDescargas.CanDrop

        e.Effect = DragDropEffects.Move

        If e.DragEventArgs.Data.GetData(DataFormats.FileDrop) IsNot Nothing Then
            ' File drag & drop
            Dim ficheros() As String = CType(e.DragEventArgs.Data.GetData(DataFormats.FileDrop), String())
            Dim TodosExisten As Boolean = True
            For Each Fichero As String In ficheros
                If Not IO.File.Exists(Fichero) Then
                    TodosExisten = False
                End If
            Next
            If TodosExisten Then
                e.Effect = DragDropEffects.Copy
            Else
                e.Effect = DragDropEffects.None
            End If
        End If

    End Sub


    ''' <summary>
    ''' Define el comportamiento del listView cuando se arrastra un elemento (drag and drop)
    ''' </summary>
    ''' <param name="sender"></param>
    ''' <param name="e"></param>
    ''' <remarks></remarks>
    Private Sub dropSink_ModelDropped(sender As Object, e As BrightIdeasSoftware.ModelDropEventArgs) Handles dropSink.ModelDropped

        For Each Source As IDescarga In e.SourceModels
            RealizarMovimiento(Source, e.TargetModel, e.DropTargetLocation)
        Next
        ReordenarPrioridadPaquetes(True)
    End Sub

    ''' <summary>
    ''' Realiza un movimiento dentro de la lista de paquetes
    ''' </summary>
    ''' <param name="Source"></param>
    ''' <param name="Target"></param>
    ''' <param name="TargetLocation"></param>
    ''' <returns></returns>
    ''' <remarks></remarks>
    Private Function RealizarMovimiento(Source As Object, Target As Object, ByVal TargetLocation As DropTargetLocation) As Boolean
        If TypeOf (Source) Is Fichero And TypeOf (Target) Is Fichero Then

            Dim sourcet As Fichero = CType(Source, Fichero)
            Dim targett As Fichero = CType(Target, Fichero)

            ' Comprobamos que forman parte del mismo paquete
            SyncLock Mutex.ListaDescargas
                For Each paq As Paquete In Me.ListaPaquetes

                    Dim indSource As Integer = paq.ListaFicheros.FindIndex(Function(x)
                                                                               Return x.DescargaPrioridad = sourcet.DescargaPrioridad
                                                                           End Function)
                    Dim indTarget As Integer = paq.ListaFicheros.FindIndex(Function(x)
                                                                               Return x.DescargaPrioridad = targett.DescargaPrioridad
                                                                           End Function)
                    If indSource >= 0 And indTarget >= 0 And indTarget <> indSource Then
                        paq.ListaFicheros.RemoveRange(indSource, 1)
                        ' Recalculamos el target (puede haber cambiado al eliminar el source!)
                        indTarget = paq.ListaFicheros.FindIndex(Function(x)
                                                                    Return x.DescargaPrioridad = targett.DescargaPrioridad
                                                                End Function)
                        paq.ListaFicheros.Insert(If(TargetLocation = DropTargetLocation.BelowItem, indTarget + 1, indTarget), sourcet)
                        Return True
                    End If

                Next
            End SyncLock

        ElseIf TypeOf (Source) Is Paquete And TypeOf (Target) Is Paquete Then

            Dim sourcet As Paquete = CType(Source, Paquete)
            Dim targett As Paquete = CType(Target, Paquete)

            SyncLock Mutex.ListaDescargas
                Dim indSource As Integer = Me.ListaPaquetes.FindIndex(Function(x)
                                                                          Return x.DescargaPrioridad = sourcet.DescargaPrioridad
                                                                      End Function)
                Dim indTarget As Integer = Me.ListaPaquetes.FindIndex(Function(x)
                                                                          Return x.DescargaPrioridad = targett.DescargaPrioridad
                                                                      End Function)
                If indSource >= 0 And indTarget >= 0 And indTarget <> indSource Then
                    Me.ListaPaquetes.RemoveRange(indSource, 1)
                    ' Recalculamos el target (puede haber cambiado al eliminar el source!)
                    indTarget = Me.ListaPaquetes.FindIndex(Function(x)
                                                               Return x.DescargaPrioridad = targett.DescargaPrioridad
                                                           End Function)
                    Me.ListaPaquetes.Insert(If(TargetLocation = DropTargetLocation.BelowItem, indTarget + 1, indTarget), sourcet)
                    Return True
                End If
            End SyncLock

        End If
        Return False
    End Function


    ''' <summary>
    ''' Sube la prioridad de un elemento en un punto
    ''' </summary>
    ''' <param name="sender"></param>
    ''' <param name="e"></param>
    ''' <remarks></remarks>
    Private Sub SubirPrioridad_Click(sender As System.Object, e As System.EventArgs) Handles SubirPrioridadMenuItem.Click

        If ListaDescargas.SelectedObjects Is Nothing Then Exit Sub
        Dim ObjetoASeleccionar As Object = Nothing
        For Each selobject As Object In ListaDescargas.SelectedObjects
            Dim moved As Object = Nothing
            If TypeOf (selobject) Is Paquete Then
                Dim Prioridad As Integer = CType(selobject, Paquete).DescargaPrioridad
                Dim i As Integer = 0
                Dim Encontrado As Boolean = False

                SyncLock Mutex.ListaDescargas
                    For Each paq As Paquete In Me.ListaPaquetes
                        If paq.DescargaPrioridad = Prioridad And i > 0 Then
                            Encontrado = True
                            Exit For
                        End If
                        i += 1
                    Next
                    If Encontrado Then
                        Dim paqTemp As Paquete = Me.ListaPaquetes(i - 1)
                        Me.ListaPaquetes(i - 1) = CType(selobject, Paquete)
                        Me.ListaPaquetes(i) = paqTemp
                        moved = Me.ListaPaquetes(i - 1)
                    End If
                End SyncLock

            ElseIf TypeOf (selobject) Is Fichero Then
                Dim Prioridad As Integer = CType(selobject, Fichero).DescargaPrioridad

                SyncLock Mutex.ListaDescargas
                    For Each paq As Paquete In Me.ListaPaquetes
                        Dim i As Integer = 0
                        Dim Encontrado As Boolean = False
                        For Each file As Fichero In paq.ListaFicheros
                            If file.DescargaPrioridad = Prioridad And i > 0 Then
                                Encontrado = True
                                Exit For
                            End If
                            i += 1
                        Next
                        If Encontrado Then
                            Dim ficTemp As Fichero = paq.ListaFicheros(i - 1)
                            paq.ListaFicheros(i - 1) = CType(selobject, Fichero)
                            paq.ListaFicheros(i) = ficTemp
                            moved = paq.ListaFicheros(i - 1)
                            Exit For
                        End If
                    Next
                End SyncLock
            End If
            If moved IsNot Nothing Then
                ReordenarPrioridadPaquetes(True)
                ObjetoASeleccionar = moved
            End If
        Next
        If ObjetoASeleccionar IsNot Nothing Then ListaDescargas.SelectedObject = ObjetoASeleccionar
    End Sub

    ''' <summary>
    ''' Baja la prioridad de un elemento en un punto
    ''' </summary>
    ''' <param name="sender"></param>
    ''' <param name="e"></param>
    ''' <remarks></remarks>
    Private Sub BajarPrioridadMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles BajarPrioridadMenuItem.Click

        If ListaDescargas.SelectedObjects Is Nothing Then Exit Sub
        For Each selobject As Object In ListaDescargas.SelectedObjects


            If TypeOf (selobject) Is Paquete Then
                Dim Prioridad As Integer = CType(selobject, Paquete).DescargaPrioridad

                Dim paqSeleccionar As Paquete = Nothing
                SyncLock Mutex.ListaDescargas
                    Dim numPaquetes As Integer = Me.ListaPaquetes.Count - 1
                    Dim i As Integer = 0
                    Dim Encontrado As Boolean = False
                    For Each paq As Paquete In Me.ListaPaquetes
                        If paq.DescargaPrioridad = Prioridad And i < numPaquetes Then
                            Encontrado = True
                            Exit For
                        End If
                        i += 1
                    Next
                    If Encontrado Then
                        Dim paqTemp As Paquete = Me.ListaPaquetes(i + 1)
                        Me.ListaPaquetes(i + 1) = CType(selobject, Paquete)
                        Me.ListaPaquetes(i) = paqTemp
                        paqSeleccionar = Me.ListaPaquetes(i + 1)
                    End If
                End SyncLock
                If paqSeleccionar IsNot Nothing Then
                    ReordenarPrioridadPaquetes(True)
                    ListaDescargas.SelectedObject = paqSeleccionar
                End If


            ElseIf TypeOf (selobject) Is Fichero Then
                Dim Prioridad As Integer = CType(selobject, Fichero).DescargaPrioridad

                Dim FicheroASeleccionar As Fichero = Nothing
                SyncLock Mutex.ListaDescargas
                    For Each paq As Paquete In Me.ListaPaquetes
                        Dim numFicheros As Integer = paq.ListaFicheros.Count - 1
                        Dim i As Integer = 0
                        Dim Encontrado As Boolean = False
                        For Each file As Fichero In paq.ListaFicheros
                            If file.DescargaPrioridad = Prioridad And i < numFicheros Then
                                Encontrado = True
                                Exit For
                            End If
                            i += 1
                        Next
                        If Encontrado Then
                            Dim ficTemp As Fichero = paq.ListaFicheros(i + 1)
                            paq.ListaFicheros(i + 1) = CType(selobject, Fichero)
                            paq.ListaFicheros(i) = ficTemp
                            FicheroASeleccionar = paq.ListaFicheros(i + 1)
                            Exit For
                        End If
                    Next
                End SyncLock

                If FicheroASeleccionar IsNot Nothing Then
                    ReordenarPrioridadPaquetes(True)
                    ListaDescargas.SelectedObject = FicheroASeleccionar
                End If
            End If
        Next
    End Sub

#End Region

#Region "Eliminar descarga"


    Private Sub EliminarMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles EliminarMenuItem.Click
        If ListaDescargas.SelectedObjects Is Nothing Then Exit Sub

        If MessageBox.Show(Language.GetText("Do you want to delete the element(s)?") & vbNewLine & Language.GetText("Note: files will NOT be deleted"), _
                           Language.GetText("Confirmation"), MessageBoxButtons.YesNo) = DialogResult.No Then
            Exit Sub
        End If

        For Each selobject As Object In ListaDescargas.SelectedObjects
            If TypeOf (selobject) Is IDescarga Then
                Log.WriteError("Deleting from list " & CType(selobject, IDescarga).DescargaNombre)
                Eliminar(CType(selobject, IDescarga), False, False)
            End If
        Next
        RefreshListaDescargas(True)
    End Sub

    Private Sub EliminarYBorrarMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles EliminarYBorrarMenuItem.Click
        If ListaDescargas.SelectedObjects Is Nothing Then Exit Sub

        If MessageBox.Show(Language.GetText("Do you want to delete the element(s)?") & vbNewLine & Language.GetText("Note: files will BE deleted"), _
                         Language.GetText("Confirmation"), MessageBoxButtons.YesNo) = DialogResult.No Then
            Exit Sub
        End If

        Dim seleccion As New Generic.List(Of IDescarga)()
        Dim candidatos As New Generic.List(Of Fichero)()
        For Each selobject As Object In ListaDescargas.SelectedObjects
            If TypeOf (selobject) Is IDescarga Then
                Dim desc As IDescarga = CType(selobject, IDescarga)
                seleccion.Add(desc)
                If TypeOf desc Is Fichero Then
                    candidatos.Add(CType(desc, Fichero))
                ElseIf TypeOf desc Is Paquete Then
                    candidatos.AddRange(CType(desc, Paquete).ListaFicheros)
                End If
            End If
        Next
        If seleccion.Count = 0 Then Exit Sub

        ' B3: 旧队列条目的归属校验要整文件算 MetaMAC(1GB 约 36~48s),原实现在 UI
        ' 线程、且持 Mutex.DeletingFiles 全局锁同步执行,大文件一次删除就卡死界面。
        ' 先在后台线程预热出缓存,再回 UI 线程执行删除(此时归属判定已是 O(1))。
        Dim preparador As New System.ComponentModel.BackgroundWorker()
        AddHandler preparador.DoWork,
            Sub(s As Object, ev As System.ComponentModel.DoWorkEventArgs)
                For Each fic As Fichero In candidatos
                    fic.PrepareOutputOwnership()
                Next
            End Sub
        AddHandler preparador.RunWorkerCompleted,
            Sub(s As Object, ev As System.ComponentModel.RunWorkerCompletedEventArgs)
                If ev.Error IsNot Nothing Then
                    Log.WriteError("Output ownership precheck failed: " & Log.SafeException(ev.Error))
                End If
                ' B4: 4 词公链 key 没有 MetaMAC,无法自动确认归属。批量只询问一次,
                ' 不再像原实现那样静默把成品留在磁盘上、用户却毫不知情。
                Dim sinConfirmar As New Generic.List(Of Fichero)()
                For Each fic As Fichero In candidatos
                    If fic.OutputNeedsConfirmation AndAlso Not String.IsNullOrEmpty(fic.OutputConfirmationPath) Then
                        sinConfirmar.Add(fic)
                    End If
                Next
                If sinConfirmar.Count > 0 Then
                    Dim texto As String = Language.GetText("Delete_UnverifiedOutputConfirm").Replace("{COUNT}", sinConfirmar.Count.ToString())
                    If MessageBox.Show(Me, texto, Language.GetText("Confirmation"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
                        For Each fic As Fichero In sinConfirmar
                            fic.ConfirmUnverifiedOutputDeletion = True
                        Next
                    Else
                        ' "No" cancels the whole remove+delete operation. Otherwise the
                        ' tasks would disappear from the queue while their unverified
                        ' output stayed on disk as orphaned files.
                        ToastForm.ShowToast(Me, Language.GetText("Delete_UnverifiedOutputKept"))
                        Exit Sub
                    End If
                End If
                For Each desc As IDescarga In seleccion
                    Log.WriteError("Deleting from list and disk " & desc.DescargaNombre)
                    Eliminar(desc, True, False)
                Next
                RefreshListaDescargas(True)
                If candidatos.Any(Function(file) file.OutputPreservedPath IsNot Nothing) Then
                    ToastForm.ShowToast(Me, Language.GetText("Delete_OutputOwnershipChanged"))
                End If
            End Sub
        preparador.RunWorkerAsync()
    End Sub

    Private Sub Eliminar(Objeto As IDescarga, ByVal BorrarFicheros As Boolean, ByVal RefrescarFicheros As Boolean)

        ' Quitamos el objeto de la lista y así no lo pintamos ni procesamos más
        Dim paqueteAEliminar As Paquete = Nothing
        Dim ficheroAEliminar As Fichero = Nothing

        SyncLock Mutex.ListaDescargas
        Try
            ' P1-1: locate the object by reference identity, never by DescargaPrioridad.
            ' The priority is a mutable 1..N index that ReordenarPrioridadPaquetes renumbers
            ' after every single deletion, so in a multi-select delete (or the "remove all
            ' failed"/"remove completed" loops) the 2nd..Nth lookups matched whatever object
            ' had been renumbered into the stale slot — unrelated tasks got deleted (with
            ' BorrarFicheros=True their files too) while the real targets were skipped.
            ' SelectedObjects and the collectors hand us the live model instances, so
            ' ReferenceEquals is exact for every caller.
            For Each paq As Paquete In Me.ListaPaquetes
                If ReferenceEquals(paq, Objeto) Then
                    paqueteAEliminar = paq
                    Exit Try
                End If
                For Each fic As Fichero In paq.ListaFicheros
                    If ReferenceEquals(fic, Objeto) Then
                        ficheroAEliminar = fic
                        paqueteAEliminar = paq
                        Exit Try
                    End If
                Next
            Next
        Finally
        End Try
        If ficheroAEliminar Is Nothing AndAlso paqueteAEliminar Is Nothing Then
            ' 选中"包及其子文件"时子项会走到这里:它已随包被一并移除,
            ' 跳过后续 Stop/Dispose,避免 CancellationComplete 双挂导致 BorrarFicheroLocal/Dispose 执行两遍
            Exit Sub
        End If
        If ficheroAEliminar IsNot Nothing Then
            paqueteAEliminar.ListaFicheros.Remove(ficheroAEliminar)
            ThrottledStreamController.GetController.RemoveId(ficheroAEliminar.FileID)
            If paqueteAEliminar.ListaFicheros.Count = 0 Then
                ListaPaquetes.Remove(paqueteAEliminar)
            End If
        ElseIf paqueteAEliminar IsNot Nothing Then
            ListaPaquetes.Remove(paqueteAEliminar)
            For Each fic As Fichero In paqueteAEliminar.ListaFicheros
                ThrottledStreamController.GetController.RemoveId(fic.FileID)
            Next
        End If
        PeticionGuardadoFichero = Now
        End SyncLock
        ReordenarPrioridadPaquetes(RefrescarFicheros)


        ' Ya podemos trabajar con el objeto "tranquilamente"
        If TypeOf (Objeto) Is Fichero Then
            Dim fic As Fichero = CType(Objeto, Fichero)
            fic.RemovePendingExtraction()
            Select Case Objeto.DescargaEstado
                Case Estado.ComprobandoMD5, Estado.Descargando, Estado.Pausado, Estado.Descomprimiendo, Estado.EsperandoVolumenes, Estado.CreandoLocal
                    AddHandler fic.CancellationComplete, AddressOf DisposeFichero
                    fic.MarcadoParaBorrarFicheroLocal = BorrarFicheros
                    If BorrarFicheros Then fic.LimpiezaPaquete = paqueteAEliminar
                    fic.Stop()
                    Log.WriteDebug("File download stopped " & fic.NombreFichero)
                Case Else
                    If BorrarFicheros Then fic.DiscardPrivateMegaCheckpoint()
                    fic.MarcadoParaBorrarFicheroLocal = BorrarFicheros
                    fic.BorrarFicheroLocal()
                    fic.Dispose()
                    If BorrarFicheros Then LimpiarDirectoriosVacios(paqueteAEliminar, New Fichero() {fic})
            End Select

        ElseIf TypeOf (Objeto) Is Paquete Then

            Dim paqObj As Paquete = CType(Objeto, Paquete)
            Dim limpios As New Generic.List(Of Fichero)
            For Each fic As Fichero In paqObj.ListaFicheros
                fic.RemovePendingExtraction()
                Select Case fic.DescargaEstado
                    Case Estado.ComprobandoMD5, Estado.Descargando, Estado.Pausado, Estado.Descomprimiendo, Estado.EsperandoVolumenes, Estado.CreandoLocal
                        AddHandler fic.CancellationComplete, AddressOf DisposeFichero
                        fic.MarcadoParaBorrarFicheroLocal = BorrarFicheros
                        If BorrarFicheros Then fic.LimpiezaPaquete = paqObj
                        fic.Stop()
                        Log.WriteDebug("File download stopped " & fic.NombreFichero)
                    Case Else
                        If BorrarFicheros Then fic.DiscardPrivateMegaCheckpoint()
                        fic.MarcadoParaBorrarFicheroLocal = BorrarFicheros
                        fic.BorrarFicheroLocal()
                        fic.Dispose()
                        If BorrarFicheros Then limpios.Add(fic)
                End Select
            Next
            If BorrarFicheros Then LimpiarDirectoriosVacios(paqObj, limpios)
            paqObj.ListaFicheros.Clear()
        End If

    End Sub

    ''' <summary>删盘后顺手清理变空的目录:从各文件所在目录向上,空则删;
    ''' 绝不越过包根;包根本身仅当 CrearSubdirectorio(程序自建)且已空才删,
    ''' 用户自选下载目录(未建子目录)永远保留。只删空目录,有文件/子目录即停。</summary>
    Private Sub LimpiarDirectoriosVacios(ByVal paquete As Paquete, ByVal ficheros As Generic.IEnumerable(Of Fichero))
        Try
            If paquete Is Nothing OrElse String.IsNullOrWhiteSpace(paquete.RutaLocal) Then Return
            Dim sep As Char = System.IO.Path.DirectorySeparatorChar
            Dim pkgRoot As String = System.IO.Path.GetFullPath(paquete.RutaLocal).TrimEnd(sep, System.IO.Path.AltDirectorySeparatorChar)
            Dim dirs As New Generic.List(Of String)()
            If ficheros IsNot Nothing Then
                For Each f As Fichero In ficheros
                    Try
                        If f Is Nothing OrElse String.IsNullOrWhiteSpace(f.RutaLocal) Then Continue For
                        Dim d As String = System.IO.Path.GetFullPath(f.RutaLocal).TrimEnd(sep, System.IO.Path.AltDirectorySeparatorChar)
                        If d.Equals(pkgRoot, StringComparison.OrdinalIgnoreCase) OrElse d.StartsWith(pkgRoot & sep, StringComparison.OrdinalIgnoreCase) Then
                            If Not dirs.Contains(d, StringComparer.OrdinalIgnoreCase) Then dirs.Add(d)
                        End If
                    Catch
                    End Try
                Next
            End If
            ' 深的先删,父目录随后变空才能继续删
            dirs.Sort(New Comparison(Of String)(Function(x As String, y As String) y.Length.CompareTo(x.Length)))
            For Each d As String In dirs
                Try
                    If Not d.Equals(pkgRoot, StringComparison.OrdinalIgnoreCase) AndAlso
                       System.IO.Directory.Exists(d) AndAlso
                       System.IO.Directory.GetFileSystemEntries(d).Length = 0 Then
                        System.IO.Directory.Delete(d)
                        Log.WriteInfo("Deleted empty directory: " & d)
                    End If
                Catch
                End Try
            Next
            Try
                If paquete.CrearSubdirectorio AndAlso
                   System.IO.Directory.Exists(pkgRoot) AndAlso
                   System.IO.Directory.GetFileSystemEntries(pkgRoot).Length = 0 Then
                    System.IO.Directory.Delete(pkgRoot)
                    Log.WriteInfo("Deleted empty package directory: " & pkgRoot)
                End If
            Catch ex As Exception
                Log.WriteWarning("Could not delete empty package directory " & pkgRoot & ": " & Log.SafeException(ex))
            End Try
        Catch ex As Exception
            Log.WriteWarning("LimpiarDirectoriosVacios failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub DisposeFichero(ByVal sender As System.Object, ByVal e As System.EventArgs)
        If TypeOf (sender) Is Fichero Then
            Dim fic As Fichero = CType(sender, Fichero)
            If fic IsNot Nothing Then
                ' B7: 回调可能在同一轮取消里到达两次。先摘钩,再用每实例门闩保证
                ' BorrarFicheroLocal / Dispose 只执行一次(原代码会执行两遍)。
                RemoveHandler fic.CancellationComplete, AddressOf DisposeFichero
                If System.Threading.Interlocked.Exchange(fic.DisposalHandled, 1) <> 0 Then Return
                Log.WriteDebug("Download file stopped " & fic.NombreFichero & ", pending delete")
                If fic.MarcadoParaBorrarFicheroLocal Then
                    fic.DiscardPrivateMegaCheckpoint()
                    fic.BorrarFicheroLocal()
                    If fic.OutputPreservedPath IsNot Nothing AndAlso IsHandleCreated Then
                        ToastForm.ShowToast(Me, Language.GetText("Delete_OutputOwnershipChanged"))
                    End If
                End If
                Dim paqLimpieza As Paquete = fic.LimpiezaPaquete
                fic.LimpiezaPaquete = Nothing
                If paqLimpieza IsNot Nothing Then
                    LimpiarDirectoriosVacios(paqLimpieza, New Fichero() {fic})
                End If
                fic.Dispose()
            End If
        End If
    End Sub

#End Region

#Region "Funciones control remoto"

    Public Function ControlRemotoObtenerVelocidad() As Decimal? Implements IDownloaderService.ControlRemotoObtenerVelocidad
        Return Me.VelocidadGlobalDescarga
    End Function

    Public Function ControlRemotoObtenerDescargasActivas() As Integer? Implements IDownloaderService.ControlRemotoObtenerDescargasActivas
        Return Me.NumDescargasActivas
    End Function

    Public Function ControlRemotoObtenerDescargasCompletadas() As Integer? Implements IDownloaderService.ControlRemotoObtenerDescargasCompletadas
        Return Me.NumDescargasCompletadas
    End Function

    Public Function ControlRemotoObtenerDescargasErroneas() As Integer? Implements IDownloaderService.ControlRemotoObtenerDescargasErroneas
        Return Me.NumDescargasErroneas
    End Function

    Public Function ControlRemotoObtenerDescargasEnCola() As Integer? Implements IDownloaderService.ControlRemotoObtenerDescargasEnCola
        Return Me.NumDescargasEnCola
    End Function

    Friend Function ControlRemotoObtenerEstado() As TipoEstadoAplicacion
        Return Me.EstadoAplicacion
    End Function

    ' IDownloaderService 实现：Web 层只经接口取状态，不再依赖 Main.TipoEstadoAplicacion。
    ' 成员顺序与 TipoEstadoAplicacion 一致（Descargando=0/Pausa=1/Parado=2），CType 直接映射。
    Public Function ControlRemotoObtenerEstadoSvc() As DownloaderEstado Implements IDownloaderService.ControlRemotoObtenerEstado
        Return CType(Me.EstadoAplicacion, DownloaderEstado)
    End Function

    Public Function ControlRemotoDescargar() As String Implements IDownloaderService.ControlRemotoDescargar
        Return TryStartDownload(False)
    End Function
    Public Sub ControlRemotoParar() Implements IDownloaderService.ControlRemotoParar
        btnStop_Click(Nothing, Nothing)
    End Sub

    Public Function ControlRemotoAgregarLinks(ByVal Links As String, ByVal NombrePaquete As String, ByVal CrearDirectorio As Boolean) As String Implements IDownloaderService.ControlRemotoAgregarLinks
        If System.Threading.Volatile.Read(_startupQueueLoading) Then Return Language.GetText("Loading please wait")
        If Paquete.HasTransientLoadError Then Return Language.GetText("Queue_LoadFailed")
        Dim URLs As Generic.List(Of String) = URLExtractor.ExtraerURLs(Links)
        If URLs.Count = 0 Then
            Return Language.GetText("No valid URLs have been inserted")
        ElseIf String.IsNullOrEmpty(Config.RutaDefecto) OrElse Not System.IO.Directory.Exists(Config.RutaDefecto) Then
            Return Language.GetText("Can not add remote links without a default path")
        Else
            ' B1-①:Web 推送与手动加链走同链路——先经 URLProcessor 展开文件夹/ELC
            ' (此前逐 URL 直建 Fichero,文件夹链变成单个 FileID=根ID 的坏任务,API 报 ENOENT 永久错误);
            ' pckname 强净化(此前字符串拼接 .RutaLocal & "\" & .Nombre,已认证任意目录创建+下载落盘越狱)。
            Dim expanded As Generic.List(Of URLProcessor.FileURL) = Nothing
            Try
                expanded = URLProcessor.ProcessURLs(URLs, Config)
            Catch ex As Exception
                Log.WriteError("ControlRemotoAgregarLinks: failed to resolve links: " & Log.SafeException(ex))
                Return ex.Message
            End Try
            If expanded Is Nothing OrElse expanded.Count = 0 Then
                Return Language.GetText("No valid URLs have been inserted")
            End If
            Dim oPaquete As New Paquete
            With oPaquete
                .Nombre = NombrePaquete
                If String.IsNullOrEmpty(.Nombre) Then
                    ' 文件夹分享用真名(MegaFolderHelper 展开时已解密带出),其余仍兜底"新建包"。
                    Dim folderName As String = URLProcessor.GetCommonFolderName(expanded)
                    .Nombre = If(String.IsNullOrEmpty(folderName), Language.GetText("New package"), folderName)
                End If
                .RutaLocal = Config.RutaDefecto
                .CrearSubdirectorio = CrearDirectorio

                ' Creamos el directorio
                If .CrearSubdirectorio Then
                    Dim packageSegment As String = PathGuard.SanitizeFileName(.Nombre, Language.GetText("New package"))
                    Try
                        .RutaLocal = PathGuard.GetSafePathUnderRoot(.RutaLocal, packageSegment, allowRoot:=False)
                    Catch ex As Exception
                        Log.WriteError("ControlRemotoAgregarLinks: invalid package name: " & Log.SafeException(ex))
                        Return Language.GetText("Invalid package name")
                    End Try
                    System.IO.Directory.CreateDirectory(.RutaLocal)
                End If

                Log.WriteWarning("Adding package in " & .RutaLocal)

                .SetDescargaExtraccionAutomatica(Nothing) = Config.ExtraerAutomaticamente
                For Each FileURL As URLProcessor.FileURL In expanded

                    Dim ruta As String = .RutaLocal
                    If Not String.IsNullOrEmpty(FileURL.Path) Then
                        Try
                            ruta = PathGuard.GetSafePathUnderRoot(.RutaLocal, FileURL.Path, allowRoot:=True)
                        Catch ex As Exception
                            Log.WriteError("ControlRemotoAgregarLinks: invalid subfolder path, using package root: " & Log.SafeException(ex))
                            ruta = .RutaLocal
                        End Try
                        System.IO.Directory.CreateDirectory(ruta)
                    End If

                    Dim URLFile As String = FileURL.URL
                    Dim Visible As Boolean = True
                    If Not String.IsNullOrEmpty(URLFile) AndAlso URLFile.Contains(Fichero.HIDDEN_LINK) Then
                        Visible = False
                        URLFile = URLFile.Replace(Fichero.HIDDEN_LINK, "")
                    End If

                    Dim oFichero As New Fichero(URLFile)
                    With oFichero
                        .LinkVisible = Visible
                        .RutaLocal = ruta
                        .RutaRelativa = If(FileURL.Path, String.Empty)
                        .NombreFichero = If(Visible, URLFile, Fichero.HIDDEN_LINK_DESC)
                        .FileID = Fichero.ExtraerFileID(URLFile)
                        .FileKey = Fichero.ExtraerFileKey(URLFile)
                        .SetDescargaExtraccionAutomatica(Nothing) = Config.ExtraerAutomaticamente
                        Log.WriteWarning("Adding files to package: " & .FileID)
                    End With
                    .AgregarFichero(oFichero)

                Next
            End With
            Me.AgregarPaquete(oPaquete, True)

            Return ""
        End If
    End Function

    ' ------------------------------------------------------------------
    ' Web 远控 2.0: 队列快照与单任务动作
    ' ------------------------------------------------------------------

    Private Shared Function ControlRemotoEstadoTexto(estado As Estado) As String
        Select Case estado
            Case Estado.Verificando : Return "verificando"
            Case Estado.CreandoLocal : Return "creando"
            Case Estado.EnCola : Return "encola"
            Case Estado.Descargando : Return "descargando"
            Case Estado.Pausado : Return "pausado"
            Case Estado.Completado : Return "completado"
            Case Estado.ComprobandoMD5 : Return "comprobando"
            Case Estado.Descomprimiendo : Return "descomprimiendo"
            Case Estado.Erroneo : Return "erroneo"
            Case Estado.EsperandoVolumenes : Return "esperandovolumenes"
            Case Else : Return estado.ToString().ToLowerInvariant()
        End Select
    End Function

    Private Shared Function ControlRemotoMinutoTexto(minuto As Integer) As String
        Dim m As Integer = Math.Max(0, Math.Min(1439, minuto))
        Return (m \ 60).ToString("00") & ":" & (m Mod 60).ToString("00")
    End Function

    ''' <summary>调度窗口的人类可读文本;未启用或配置无效时返回空串。</summary>
    Private Shared Function ControlRemotoTextoPlan(plan As DownloadScheduleSettings) As String
        If plan Is Nothing OrElse Not plan.Enabled OrElse Not plan.IsValid() Then Return ""
        If plan.Daily Then
            Return ControlRemotoMinutoTexto(plan.StartMinute) & "-" & ControlRemotoMinutoTexto(plan.EndMinute)
        End If
        Return plan.OnceStart.ToString("yyyy-MM-dd HH:mm") & " - " & plan.OnceEnd.ToString("yyyy-MM-dd HH:mm")
    End Function

    ''' <summary>Web 远控队列快照。持 Mutex.ListaDescargas 只读字段拷贝(与
    ''' BuildQueueSnapshot 同口径),序列化为 JSON;id 用 RuntimeHelpers 身份哈希,
    ''' 进程内稳定,重启或重排后由前端重新拉取。每个任务另带 pausable/reanudable/
    ''' reintentable 三个布尔量,与 ControlRemotoAccionCola 的判定口径完全一致,
    ''' 前端不再自行猜状态。顶层附带调度窗口与全局限速,远程页面可解释「为什么
    ''' 现在恢复不了」。</summary>
    Public Function ControlRemotoObtenerCola() As String Implements IDownloaderService.ControlRemotoObtenerCola
        Dim paquetes As New Generic.List(Of Object)
        SyncLock Mutex.ListaDescargas
            For Each paq As Paquete In Me.ListaPaquetes
                Dim ficheros As New Generic.List(Of Object)
                Dim total As Integer = 0, completados As Integer = 0, conError As Integer = 0, activos As Integer = 0
                Dim pausable As Boolean = False, reanudable As Boolean = False, reintentable As Boolean = False
                If paq.ListaFicheros IsNot Nothing Then
                    For Each fic As Fichero In paq.ListaFicheros
                        total += 1
                        Dim estado As Estado = fic.EstadoDescarga
                        If estado = Estado.Completado Then
                            completados += 1
                        ElseIf estado = Estado.Erroneo Then
                            conError += 1
                        ElseIf estado = Estado.Descargando OrElse estado = Estado.CreandoLocal OrElse
                               estado = Estado.ComprobandoMD5 OrElse estado = Estado.Descomprimiendo OrElse
                               estado = Estado.Verificando Then
                            activos += 1
                        End If
                        Dim esPausable As Boolean = (estado = Estado.Descargando)
                        Dim esReintentable As Boolean = (estado = Estado.Erroneo AndAlso Not fic.EsErrorPermanente)
                        Dim esReanudable As Boolean = (estado = Estado.Pausado) OrElse
                            (estado = Estado.EnCola AndAlso fic.DescargaProcesada) OrElse esReintentable
                        If esPausable Then pausable = True
                        If esReanudable Then reanudable = True
                        If esReintentable Then reintentable = True
                        ficheros.Add(New With {
                            .id = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(fic),
                            .nombre = fic.NombreFichero,
                            .estado = ControlRemotoEstadoTexto(estado),
                            .porcentaje = Math.Round(fic.Porcentaje, 1),
                            .tamano = fic.TamanoBytes,
                            .descargado = fic.BytesDescargados,
                            .velocidad = Math.Round(fic.VelocidadKBs, 1),
                            .eta = If(fic.TiempoEstimadoDescarga, ""),
                            .error = If(estado = Estado.Erroneo, If(fic.DescripcionError, ""), ""),
                            .permanente = fic.EsErrorPermanente,
                            .cuota = fic.FailedByQuota,
                            .identidad = If(String.IsNullOrEmpty(fic.MegaAccountEmail), "anonymous", fic.MegaAccountEmail),
                            .pausable = esPausable,
                            .reanudable = esReanudable,
                            .reintentable = esReintentable
                        })
                    Next
                End If
                paquetes.Add(New With {
                    .id = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(paq),
                    .nombre = paq.Nombre,
                    .estado = ControlRemotoEstadoTexto(paq.DescargaEstado()),
                    .porcentaje = Math.Round(paq.Porcentaje, 1),
                    .tamano = paq.TamanoBytes,
                    .velocidad = Math.Round(paq.DescargaVelocidadKBs(), 1),
                    .carpeta = If(paq.RutaLocal, ""),
                    .ficherosTotal = total,
                    .ficherosCompletados = completados,
                    .ficherosConError = conError,
                    .ficherosActivos = activos,
                    .pausable = pausable,
                    .reanudable = reanudable,
                    .reintentable = reintentable,
                    .ficheros = ficheros
                })
            Next
        End SyncLock

        Dim cuotaSegundos As Long? = Nothing
        Try
            If MegaQuotaManager.IsQuarantined() Then
                Dim restante As TimeSpan? = MegaQuotaManager.GetRemaining()
                If restante.HasValue Then cuotaSegundos = CLng(Math.Max(0, Math.Floor(restante.Value.TotalSeconds)))
            End If
        Catch ex As Exception
            Log.WriteDebug("ControlRemotoObtenerCola: quota read failed: " & Log.SafeException(ex))
        End Try

        Dim estadoApp As String = "parado"
        Select Case Me.EstadoAplicacion
            Case TipoEstadoAplicacion.Descargando : estadoApp = "descargando"
            Case TipoEstadoAplicacion.Pausa : estadoApp = "pausa"
        End Select

        Dim ahora As DateTime = DateTime.Now
        Dim plan As DownloadScheduleSettings = Nothing
        Dim limiteKBs As Integer = 0
        If Config IsNot Nothing Then
            plan = Config.DownloadSchedule
            limiteKBs = Config.LimiteVelocidadKBs
        End If
        Dim planActivo As Boolean = plan IsNot Nothing AndAlso plan.Enabled AndAlso plan.IsValid()
        Dim planPermitido As Boolean = True
        If planActivo Then planPermitido = plan.AllowsDownload(ahora)

        Dim snapshot = New With {
            .ok = True,
            .estado = estadoApp,
            .velocidad = Me.VelocidadGlobalDescarga,
            .activas = Me.NumDescargasActivas,
            .enCola = Me.NumDescargasEnCola,
            .erroneas = Me.NumDescargasErroneas,
            .completadas = Me.NumDescargasCompletadas,
            .cuotaSegundos = cuotaSegundos,
            .planActivo = planActivo,
            .planPermitido = planPermitido,
            .planTexto = ControlRemotoTextoPlan(plan),
            .limiteKBs = limiteKBs,
            .hora = ahora.ToString("HH:mm:ss"),
            .paquetes = paquetes
        }
        Return Newtonsoft.Json.JsonConvert.SerializeObject(snapshot)
    End Function

    ''' <summary>Web 远控:调整全局限速(KB/s,0 = 不限速)。只改内存配置并立即生效;
    ''' 主窗体后台存盘(GuardarXML(False))在下个周期发现限速值变化后落盘,
    ''' 避免从 Web 线程与 UI 线程并发保存配置文件。</summary>
    Public Function ControlRemotoFijarLimite(ByVal KBs As Integer) As String Implements IDownloaderService.ControlRemotoFijarLimite
        If Config Is Nothing Then Return "Configuration unavailable"
        If Config.LoadTransientError Then Return Language.GetText("Config_LoadLockedWarning")
        If KBs < 0 Then Return Language.GetText("Invalid speed limit")
        Const LimiteMaximoKBs As Integer = 104857600 ' 与 Configuracion.ApplyConfigLimits 的上限(100 GB/s)一致
        If KBs > LimiteMaximoKBs Then KBs = LimiteMaximoKBs
        Config.LimiteVelocidadKBs = KBs
        ThrottledStreamController.GetController.SetMaxGlobalSpeed(CLng(KBs) * 1024L)
        Return ""
    End Function

    ''' <summary>Web 远控单任务动作。语义与右键菜单一致:
    ''' pausar = 暂停正在下载的文件(单文件或整包);
    ''' reanudar = 「强制下载」(暂停/排队/可重试失败 → 立即恢复);
    ''' reintentar = 「重置」(失败 → 回到队列,等调度器接手);
    ''' eliminar = 仅从列表移除,不删除磁盘文件。
    ''' 另有两个队列级批量动作(不看 Id):reintentarfallidos / limpiarcompletados。</summary>
    Public Function ControlRemotoAccionCola(ByVal Id As String, ByVal Accion As String) As String Implements IDownloaderService.ControlRemotoAccionCola
        Dim accionNorm As String = If(Accion, "").Trim().ToLowerInvariant()
        If accionNorm = "reintentarfallidos" OrElse accionNorm = "limpiarcompletados" OrElse accionNorm = "reintentarcuota" Then
            Return ControlRemotoAccionGlobal(accionNorm)
        End If
        Dim objetivoId As Integer
        If Not Integer.TryParse(If(Id, "").Trim(), objetivoId) Then Return "Invalid task id"
        If accionNorm <> "pausar" AndAlso accionNorm <> "reanudar" AndAlso accionNorm <> "reintentar" AndAlso accionNorm <> "eliminar" Then
            Return "Unknown action"
        End If

        Dim paquete As Paquete = Nothing
        Dim fichero As Fichero = Nothing
        SyncLock Mutex.ListaDescargas
            For Each paq As Paquete In Me.ListaPaquetes
                If System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(paq) = objetivoId Then
                    paquete = paq
                    Exit For
                End If
                If paq.ListaFicheros IsNot Nothing Then
                    For Each fic As Fichero In paq.ListaFicheros
                        If System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(fic) = objetivoId Then
                            fichero = fic
                            paquete = paq
                            Exit For
                        End If
                    Next
                End If
                If fichero IsNot Nothing Then Exit For
            Next
        End SyncLock
        If paquete Is Nothing Then Return "Task not found"

        Dim ficheros As New Generic.List(Of Fichero)
        If fichero IsNot Nothing Then
            ficheros.Add(fichero)
        Else
            ficheros.AddRange(paquete.SnapshotFicheros())
        End If

        Select Case accionNorm
            Case "pausar"
                Dim afectados As Integer = 0
                For Each fic As Fichero In ficheros
                    If fic.DescargaEstado = Estado.Descargando Then
                        PonerFicheroEnPausa(fic)
                        afectados += 1
                    End If
                Next
                If afectados = 0 Then Return "Nothing to pause"
            Case "reanudar"
                ' 与「强制下载」同一道闸:计划窗口/配置锁/队列恢复期都不允许越过。
                Dim bloqueo As String = Nothing
                If Config Is Nothing OrElse System.Threading.Volatile.Read(_startupQueueLoading) Then
                    bloqueo = Language.GetText("Loading please wait")
                ElseIf Config.LoadTransientError Then
                    bloqueo = Language.GetText("Config_LoadLockedWarning")
                ElseIf Paquete.HasTransientLoadError Then
                    bloqueo = Language.GetText("Queue_LoadFailed")
                ElseIf Not Config.DownloadSchedule.AllowsDownload(DateTime.Now) Then
                    bloqueo = Language.GetText("Schedule_Outside")
                End If
                If bloqueo IsNot Nothing Then Return bloqueo
                Dim afectados As Integer = 0
                Dim motivo As String = Nothing
                For Each fic As Fichero In ficheros
                    If fic.DescargaEstado = Estado.Pausado OrElse
                       (fic.DescargaEstado = Estado.EnCola AndAlso fic.DescargaProcesada) OrElse
                       (fic.DescargaEstado = Estado.Erroneo AndAlso Not fic.EsErrorPermanente) Then
                        Dim rechazo As String = ForzarDescarga(fic)
                        If rechazo Is Nothing Then
                            afectados += 1
                        ElseIf motivo Is Nothing Then
                            motivo = rechazo
                        End If
                    End If
                Next
                If afectados = 0 Then
                    If motivo IsNot Nothing Then Return motivo
                    Return "Nothing to resume"
                End If
            Case "reintentar"
                Dim afectados As Integer = 0
                SyncLock Mutex.ListaDescargas
                    For Each fic As Fichero In ficheros
                        If fic.DescargaEstado = Estado.Erroneo AndAlso Not fic.EsErrorPermanente Then
                            ResetFailedFile(fic)
                            afectados += 1
                        End If
                    Next
                End SyncLock
                If afectados = 0 Then Return "Nothing to retry"
                ControlRemotoRefrescarLista()
            Case "eliminar"
                Dim objetivo As IDescarga = If(fichero IsNot Nothing, CType(fichero, IDescarga), CType(paquete, IDescarga))
                Eliminar(objetivo, False, False)
                ControlRemotoRefrescarLista()
        End Select
        Return ""
    End Function

    ''' <summary>Web 远控:配额失败处置。与桌面「立即重试」同语义:清配额熔断并唤醒
    ''' 配额失败项;不在 Web 线程直接改 Fichero,全部经由桌面既有方法。</summary>
    Public Function ControlRemotoReintentarCuota() As String Implements IDownloaderService.ControlRemotoReintentarCuota
        If Config Is Nothing OrElse System.Threading.Volatile.Read(_startupQueueLoading) Then Return Language.GetText("Loading please wait")
        If Config.LoadTransientError Then Return Language.GetText("Config_LoadLockedWarning")
        If Paquete.HasTransientLoadError Then Return Language.GetText("Queue_LoadFailed")
        Try
            MegaQuotaManager.ClearQuota()
            WakeQuotaFailedItems()
            UpdateQuotaUI()
            ControlRemotoRefrescarLista()
        Catch ex As Exception
            Log.WriteError("ControlRemotoReintentarCuota failed: " & Log.SafeException(ex))
            Return "Action failed"
        End Try
        Return ""
    End Function

    Private Shared Function ControlRemotoJsonError(ByVal message As String) As String
        Return Newtonsoft.Json.JsonConvert.SerializeObject(New With {.ok = False, .error = If(message, "")})
    End Function

    ''' <summary>Web 远控:加链预览。只做解析/展开,不创建包或文件;文件夹链接会走
    ''' URLProcessor 的展开(可能需要联网),由用户显式点击「预览」触发。</summary>
    Public Function ControlRemotoPrevisualizarLinks(ByVal Links As String) As String Implements IDownloaderService.ControlRemotoPrevisualizarLinks
        If System.Threading.Volatile.Read(_startupQueueLoading) Then Return ControlRemotoJsonError(Language.GetText("Loading please wait"))
        If Config Is Nothing OrElse Config.LoadTransientError Then Return ControlRemotoJsonError(Language.GetText("Config_LoadLockedWarning"))
        If Paquete.HasTransientLoadError Then Return ControlRemotoJsonError(Language.GetText("Queue_LoadFailed"))
        Dim lineas() As String = If(Links, "").Split(New String() {vbCrLf, vbLf, vbCr}, StringSplitOptions.None)
        Dim urls As New Generic.List(Of String)
        Dim invalidas As New Generic.List(Of Integer)
        For i As Integer = 0 To lineas.Length - 1
            Dim linea As String = lineas(i).Trim()
            If linea.Length = 0 Then Continue For
            Dim extraidas As Generic.List(Of String) = URLExtractor.ExtraerURLs(linea)
            If extraidas Is Nothing OrElse extraidas.Count = 0 Then
                invalidas.Add(i + 1)
            Else
                urls.AddRange(extraidas)
            End If
        Next
        If urls.Count = 0 Then Return ControlRemotoJsonError(Language.GetText("No valid URLs have been inserted"))
        Dim expanded As Generic.List(Of URLProcessor.FileURL) = Nothing
        Try
            expanded = URLProcessor.ProcessURLs(urls, Config)
        Catch ex As Exception
            Log.WriteError("ControlRemotoPrevisualizarLinks: failed to resolve links: " & Log.SafeException(ex))
            Return ControlRemotoJsonError(Log.Redact(ex.Message))
        End Try
        If expanded Is Nothing OrElse expanded.Count = 0 Then Return ControlRemotoJsonError(Language.GetText("No valid URLs have been inserted"))
        Dim carpetas As New Generic.List(Of String)
        Dim ficheros As New Generic.List(Of String)
        For Each fu As URLProcessor.FileURL In expanded
            If Not String.IsNullOrEmpty(fu.FolderName) AndAlso Not carpetas.Contains(fu.FolderName) Then carpetas.Add(fu.FolderName)
            Dim nombre As String = If(fu.DisplayName, "")
            If String.IsNullOrEmpty(nombre) Then
                Dim u As String = If(fu.URL, "").Replace(Fichero.HIDDEN_LINK, "")
                Dim fid As String = Fichero.ExtraerFileID(u)
                nombre = If(String.IsNullOrEmpty(fid), "(?)", fid)
            End If
            ficheros.Add(nombre)
        Next
        Const MaxPreviewFiles As Integer = 20
        Dim shownFiles As New Generic.List(Of String)
        For i As Integer = 0 To Math.Min(ficheros.Count, MaxPreviewFiles) - 1
            shownFiles.Add(ficheros(i))
        Next
        Return Newtonsoft.Json.JsonConvert.SerializeObject(New With {
            .ok = True,
            .total = expanded.Count,
            .folders = carpetas,
            .files = shownFiles,
            .invalid = invalidas
        })
    End Function

    ''' <summary>队列级批量动作,不针对单个任务:
    ''' reintentarfallidos 与桌面「重试全部失败」同语义(只重置非永久失败,失败项留在原包);
    ''' limpiarcompletados 与「清理已完成」同语义(仅移出列表,不删除磁盘文件)。</summary>
    Private Function ControlRemotoAccionGlobal(ByVal accion As String) As String
        If accion = "reintentarcuota" Then Return ControlRemotoReintentarCuota()
        If accion = "reintentarfallidos" Then
            Dim pendientes As New Generic.List(Of Fichero)
            SyncLock Mutex.ListaDescargas
                For Each paq As Paquete In Me.ListaPaquetes
                    If paq.ListaFicheros Is Nothing Then Continue For
                    For Each fic As Fichero In paq.ListaFicheros
                        If fic.DescargaEstado = Estado.Erroneo AndAlso Not fic.EsErrorPermanente Then
                            pendientes.Add(fic)
                        End If
                    Next
                Next
                If pendientes.Count = 0 Then Return "Nothing to retry"
                For Each fic As Fichero In pendientes
                    ResetFailedFile(fic)
                Next
            End SyncLock
            ControlRemotoRefrescarLista()
            Return ""
        End If
        ' limpiarcompletados
        Dim completados As New Generic.List(Of Fichero)
        SyncLock Mutex.ListaDescargas
            For Each paq As Paquete In Me.ListaPaquetes
                If paq.ListaFicheros Is Nothing Then Continue For
                For Each fic As Fichero In paq.ListaFicheros
                    If fic.DescargaEstado = Estado.Completado Then completados.Add(fic)
                Next
            Next
        End SyncLock
        If completados.Count = 0 Then Return "Nothing to clean"
        For Each fic As Fichero In completados
            Eliminar(fic, False, False)
        Next
        ControlRemotoRefrescarLista()
        Return ""
    End Function

    ''' <summary>Web 线程触发的列表刷新:窗口句柄未建/正在关闭时静默跳过,
    ''' 避免远程请求在启动或退出窗口期抛 InvalidOperationException。</summary>
    Private Sub ControlRemotoRefrescarLista()
        Try
            If Not Me.IsDisposed AndAlso Me.IsHandleCreated Then RefreshListaDescargas(True)
        Catch ex As Exception
            Log.WriteDebug("ControlRemotoRefrescarLista skipped: " & Log.SafeException(ex))
        End Try
    End Sub


#End Region

#Region "Eventos varios"


    ''' <summary>
    ''' Define el comportamiento del evento del portapapeles
    ''' </summary>
    ''' <param name="sender"></param>
    ''' <param name="e"></param>
    ''' <remarks></remarks>
    Private Sub clipChange_ClipboardChanged(ByVal sender As Object, ByVal e As System.EventArgs) Handles clipChange.ClipboardChanged
        'Application.DoEvents()

        If _startupReady AndAlso Config IsNot Nothing AndAlso Config.AnalizarPortapapeles Then
            LeerPortapapelesYAgregarLinks()
        End If
    End Sub

    ''' <summary>
    ''' Reads the clipboard text and pushes it through ComprobarYAgregarLinks.
    ''' Web browsers (Chrome/Edge/Firefox) use DELAYED RENDERING: when the clipboard
    ''' change notification arrives the data has not been written yet, and an
    ''' immediate read returns empty or throws CLIPBRD_E_CANT_OPEN because the
    ''' source process still owns the clipboard. Retry for a short window before
    ''' giving up (fixes "clipboard monitoring misses copies from web pages").
    ''' </summary>
    Private Async Sub LeerPortapapelesYAgregarLinks()
        Const MaxIntentos As Integer = 5
        Const RetrasoMs As Integer = 150

        For intento As Integer = 1 To MaxIntentos
            Dim textoPortapapeles As String = Nothing
            Try
                Dim data As IDataObject = Clipboard.GetDataObject()
                If data IsNot Nothing Then
                    textoPortapapeles = TryCast(data.GetData(GetType(String)), String)
                End If
            Catch ex As System.Runtime.InteropServices.ExternalException
                ' CLIPBRD_E_CANT_OPEN: another process holds the clipboard open — retry shortly
                Log.WriteWarning("Clipboard busy on change notification (attempt " & intento & "): " & Log.SafeException(ex))
            Catch ex As Exception
                Log.WriteWarning("Clipboard read failed (attempt " & intento & "): " & Log.SafeException(ex))
            End Try

            If Not String.IsNullOrEmpty(textoPortapapeles) Then
                If String.Equals(textoPortapapeles, _lastClipboardText, StringComparison.Ordinal) Then Return
                _lastClipboardText = textoPortapapeles
                ComprobarYAgregarLinks(textoPortapapeles, True, False)
                Return
            End If

            ' Empty read: either delayed rendering (data not materialized yet) or
            ' a non-text copy. Wait briefly and try again before discarding.
            If intento < MaxIntentos Then
                Await Threading.Tasks.Task.Delay(RetrasoMs)
            End If
        Next
    End Sub

    Public Shared Function IsFormAlreadyOpen(FormType As Type) As Form
        For Each OpenForm As Form In Application.OpenForms
            If OpenForm.GetType.FullName = FormType.FullName Then
                Return OpenForm
            End If
        Next
        Return Nothing
    End Function





    ' This delegate enables asynchronous calls for setting
    ' the text property on a TextBox control.
    Delegate Sub MsgBoxCallback(text As String, caption As String, buttons As System.Windows.Forms.MessageBoxButtons, icon As System.Windows.Forms.MessageBoxIcon)
    Private Sub MsgBox(text As String, caption As String, buttons As System.Windows.Forms.MessageBoxButtons, icon As System.Windows.Forms.MessageBoxIcon)
        ' InvokeRequired required compares the thread ID of the
        ' calling thread to the thread ID of the creating thread.
        ' If these threads are different, it returns true.
        If Me.StatusStrip1.InvokeRequired Then
            Dim d As New MsgBoxCallback(AddressOf MsgBox)
            Me.Invoke(d, New Object() {text, caption, buttons, icon})
        Else
            MessageBox.Show(text, caption, buttons, icon)
        End If
    End Sub

    ' P0-6:只在 UI 帧内调用，不再同步 Invoke 回 UI。
    Private Sub SetStatusBar(RAM As String, Proc As String, Estado As String, velocidad As String, configuracionConexiones As String)
        Try
            If Cerrando Then Exit Sub
            Me.RAMProcToolStripStatusLabel.Text = Language.GetText("RAM") & ": " & RAM & " / " & Language.GetText("Proc") & ": " & Proc
            Dim quotaSuffix As String = ""
            Try
                Dim qrem As TimeSpan? = MegaQuotaManager.GetRemaining()
                If qrem.HasValue Then
                    quotaSuffix = "    " & Language.GetText("Quota_Status").Replace("%T%", FormatQuotaRemaining(qrem.Value))
                End If
            Catch
            End Try
            Me.StatusToolStripStatusLabel.Text = Language.GetText("Status") & ": " & Estado & velocidad & "    " & Language.GetText("Connection conf") & ": " & configuracionConexiones & quotaSuffix
        Catch ex As Exception
            ' No hacemos nada
        End Try
    End Sub

    ' Permite refrescar el listado de descargas
    ' This delegate enables asynchronous calls for refreshing ListaDescargas
    Delegate Sub RefreshListaDescargasCallback(ByVal SetObjects As Boolean)
    Private _periodicListRefreshPending As Integer

    Private Sub QueuePeriodicListRefresh()
        If System.Threading.Interlocked.CompareExchange(_periodicListRefreshPending, 1, 0) <> 0 Then Return
        Try
            Me.BeginInvoke(New Action(Sub()
                Try
                    If Not Cerrando AndAlso Not IsDisposed AndAlso Me.Visible AndAlso WindowState <> FormWindowState.Minimized Then
                        RefreshListaDescargas(False)
                    End If
                Finally
                    System.Threading.Interlocked.Exchange(_periodicListRefreshPending, 0)
                End Try
            End Sub))
        Catch ex As InvalidOperationException
            System.Threading.Interlocked.Exchange(_periodicListRefreshPending, 0)
        End Try
    End Sub

    Private Sub RefreshListaDescargas(ByVal SetObjects As Boolean)
        RefreshListaDescargasCore(SetObjects, False)
    End Sub

    Private Sub RefreshListaDescargasCore(ByVal SetObjects As Boolean, ByVal lightRefresh As Boolean)
        If Cerrando OrElse IsDisposed OrElse ListaDescargas.IsDisposed Then Return
        ' InvokeRequired required compares the thread ID of the
        ' calling thread to the thread ID of the creating thread.
        ' If these threads are different, it returns true.
        If Me.ListaDescargas.InvokeRequired Then
            If SetObjects Then
                Dim d As New RefreshListaDescargasCallback(AddressOf RefreshListaDescargas)
                Me.Invoke(d, New Object() {True})
            Else
                QueuePeriodicListRefresh()
            End If
        Else
            Dim overview As QueueOverview = System.Threading.Volatile.Read(queueOverviewSnapshot)
            Dim scopeChanged As Boolean = overview IsNot Nothing AndAlso overview.ScopeVersion <> appliedScopeVersion
            Dim searchVersionChanged As Boolean = overview IsNot Nothing AndAlso overview.SearchVersion <> appliedSearchVersion
            Dim rowChanged As Boolean = overview IsNot Nothing AndAlso overview.RowVersion <> appliedRowVersion
            Dim rebuildRoots As Boolean = SetObjects OrElse (_navScope <> DownloadEstadoFilter.NavScope.All AndAlso scopeChanged)
            Dim fullRefresh As Boolean = SetObjects OrElse (Not lightRefresh) OrElse scopeChanged OrElse searchVersionChanged OrElse rowChanged
            If SetObjects Then CaptureQueueTree()
            ListaDescargas.BeginUpdate()
            Try
                If rebuildRoots Then ApplyNavRoots(replaceObjects:=SetObjects)
                If fullRefresh Then
                    ListaDescargas.RefreshObjects(CType(ListaDescargas.Roots, Collections.IList))
                Else
                    ' P0-7:无活动下载且状态/结构未变时只重绘可见行，不重置选中项，
                    ' 避免每 430ms 触发 SelectionChanged。直接调用方默认仍走完整刷新。
                    ListaDescargas.Invalidate()
                End If
            Finally
                ListaDescargas.EndUpdate()
            End Try
            If rebuildRoots Then UpdateWorkbenchHeading()
            UpdateNavCounts()
            UpdateDetailPanel()
            If overview IsNot Nothing Then
                appliedScopeVersion = overview.ScopeVersion
                appliedSearchVersion = overview.SearchVersion
                appliedRowVersion = overview.RowVersion
            End If
            If workbenchReady AndAlso workbenchSearch.TextLength > 0 AndAlso
                (SetObjects OrElse (overview IsNot Nothing AndAlso overview.SearchVersion <> requestedSearchVersion)) Then
                If overview IsNot Nothing Then requestedSearchVersion = overview.SearchVersion
                System.Threading.Interlocked.Increment(queueSearchGeneration)
                workbenchSearchTimer.Stop()
                workbenchSearchTimer.Start()
            End If

        End If
    End Sub

    ' P0-6:只在 UI 帧内调用，不再同步 Invoke 回 UI。
    Private Sub TextoIconoMinimizado(txt As String)
        Me.IconoMinimizado.Text = txt
    End Sub

    ''' <summary>
    ''' P2(审查):空态 hint 承诺"拖入链接",但此前只收 FileDrop(.dlc/.elc),
    ''' 浏览器拖过来的链接文本被静默丢弃;且侧栏子控件 AllowDrop=False 会吞事件。
    ''' 此处补文本分支(复用 ComprobarYAgregarLinks,与剪贴板同一入口),
    ''' 子面板由 EnableLinkDrop 递归打开并转发到这两个处理器(文件逻辑不动)。
    ''' </summary>
    Private Sub EnableLinkDrop(target As Control)
        If target Is Nothing OrElse target.IsDisposed Then Return
        Try
            target.AllowDrop = True
            RemoveHandler target.DragEnter, AddressOf Main_DragEnter
            RemoveHandler target.DragDrop, AddressOf Main_DragDrop
            AddHandler target.DragEnter, AddressOf Main_DragEnter
            AddHandler target.DragDrop, AddressOf Main_DragDrop
            For Each c As Control In target.Controls
                EnableLinkDrop(c)
            Next
        Catch
        End Try
    End Sub

    Private Sub Main_DragDrop(sender As Object, e As System.Windows.Forms.DragEventArgs) Handles Me.DragDrop
        Dim dropText As String = TryCast(e.Data.GetData(DataFormats.UnicodeText), String)
        If String.IsNullOrEmpty(dropText) Then dropText = TryCast(e.Data.GetData(DataFormats.Text), String)
        If Not String.IsNullOrEmpty(dropText) Then
            ComprobarYAgregarLinks(dropText, True, False, False)
            Return
        End If
        If e.Data.GetData(DataFormats.FileDrop) IsNot Nothing Then
            ' File drag & drop

            Dim ficheros() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
            Dim TodosExisten As Boolean = True
            For Each Fichero As String In ficheros
                If Not IO.File.Exists(Fichero) Then ' No permitimos directorios
                    TodosExisten = False
                End If
            Next
            If TodosExisten Then

                ' ⑥:多个 .elc/.dlc 逐个排队导入,此前 Exit Sub 只进第一个。
                Dim handled As Integer = 0
                For Each Fichero As String In ficheros
                    If Fichero.ToUpper.EndsWith(".DLC") Or Fichero.ToUpper.EndsWith(".ELC") Then
                        AddDLC(Fichero)
                        handled += 1
                    End If
                Next
                If handled > 0 Then Return

                ' 拖入的是其它类型文件:给出提示而不是静默丢弃。
                ' 文件夹走不到这里 —— DragEnter 已置 None,OLE 不会再调 Drop,
                ' 用户看到的是"禁止放置"光标,这是 Windows 的标准反馈。
                MessageBox.Show(Language.GetText("Only ELC and DLC files are supported by drag and drop"), Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
            End If
        End If
    End Sub

    Private Sub Main_DragEnter(sender As Object, e As System.Windows.Forms.DragEventArgs) Handles Me.DragEnter
        If e.Data.GetDataPresent(DataFormats.UnicodeText) OrElse e.Data.GetDataPresent(DataFormats.Text) Then
            e.Effect = DragDropEffects.Copy
            Return
        End If
        If e.Data.GetData(DataFormats.FileDrop) IsNot Nothing Then
            ' File drag & drop
            Dim ficheros() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
            Dim TodosExisten As Boolean = True
            For Each Fichero As String In ficheros
                If Not IO.File.Exists(Fichero) Then  ' No permitimos directorios
                    TodosExisten = False
                End If
            Next
            If TodosExisten Then
                e.Effect = DragDropEffects.Copy
            Else
                ' 必须显式置 None:e.Effect 进来时是源允许的效果,不写回就等于告诉用户
                ' "可以放",松手后却什么都不发生(拖文件夹是最常见的情形)。
                e.Effect = DragDropEffects.None
            End If
        End If
    End Sub

    Private ProximoAvisoActualizacion As Date?
    Private manualUpdateReminder As Boolean

    ' Update availability and the reminder deadline belong to the UI thread.
    Private Sub ApplyUpdateCheckResult(url As String, version As String, manual As Boolean)
        If Cerrando OrElse IsDisposed OrElse Config Is Nothing Then Return
        If Not manual AndAlso (Not Config.CheckUpdates OrElse Config.UpdateManualOnly) Then Return
        Dim available As Boolean = Not String.IsNullOrEmpty(url) AndAlso Not String.IsNullOrEmpty(version)
        If manual AndAlso Not available Then
            Dim mensaje As String
            If Not String.IsNullOrEmpty(_lastUpdateCheckError) Then
                mensaje = Language.GetText("Check for updates failed")
                Log.WriteWarning("Manual update check failed: " & _lastUpdateCheckError)
            Else
                mensaje = Language.GetText("Check for updates up to date")
            End If
            _lastUpdateCheckError = Nothing
            MessageBox.Show(Me, mensaje, Language.GetText("Check for updates"), MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If manual Then _lastUpdateCheckError = Nothing
        ' Do not replace a reminder requested by the user with a periodic result.
        If Not manual AndAlso manualUpdateReminder AndAlso ProximoAvisoActualizacion.HasValue Then Return
        Dim sameVersion As Boolean = String.Equals(VersionNuevaVersionMegadownloader, version, StringComparison.Ordinal)
        UrlNuevaVersionMegadownloader = If(available, url, Nothing)
        VersionNuevaVersionMegadownloader = If(available, version, Nothing)
        btnUpdate.Visible = available
        If manual Then
            manualUpdateReminder = True
            ProximoAvisoActualizacion = Now.AddSeconds(15)
        ElseIf Not available OrElse String.Equals(Config.UpdateSkipVersion, version, StringComparison.Ordinal) Then
            ProximoAvisoActualizacion = Nothing
        ElseIf Not sameVersion Then
            ProximoAvisoActualizacion = Now.AddSeconds(15)
        End If
    End Sub

    Private Sub UpdateReminder_Tick(sender As Object, e As EventArgs) Handles Me.Activated
        If Cerrando OrElse IsDisposed OrElse Config Is Nothing OrElse
           Not Me.Visible OrElse Form.ActiveForm IsNot Me OrElse WindowState = FormWindowState.Minimized OrElse
           Not ProximoAvisoActualizacion.HasValue OrElse Now < ProximoAvisoActualizacion.Value Then Return
        If Not manualUpdateReminder AndAlso (Not Config.CheckUpdates OrElse Config.UpdateManualOnly) Then Return

        Dim manual As Boolean = manualUpdateReminder
        ProximoAvisoActualizacion = Nothing
        manualUpdateReminder = False
        Dim version As String = VersionNuevaVersionMegadownloader
        If String.IsNullOrEmpty(UrlNuevaVersionMegadownloader) OrElse
           (Not manual AndAlso String.Equals(Config.UpdateSkipVersion, version, StringComparison.Ordinal)) Then Return
        Dim mensaje As String = Language.GetText("New version do you want to download it? Recommended!") &
            vbNewLine & vbNewLine & "Version: " & version & vbNewLine & Language.GetText("Update prompt hint")
        Dim respuesta As DialogResult = MessageBox.Show(Me, mensaje, Language.GetText("New version available"), MessageBoxButtons.YesNoCancel)
        Select Case respuesta
            Case DialogResult.Yes
                btnUpdate_Click(Nothing, Nothing)
            Case DialogResult.No
                If String.Equals(VersionNuevaVersionMegadownloader, version, StringComparison.Ordinal) Then
                    manualUpdateReminder = manual
                    ProximoAvisoActualizacion = Now.AddHours(3)
                End If
            Case DialogResult.Cancel
                Config.UpdateSkipVersion = version
                Config.GuardarXML(False)
                Log.WriteInfo("User skipped version reminder: " & version)
        End Select
    End Sub


#End Region

#Region "Botones y menús"

    ''' <summary>
    ''' Definimos el menú que saldrá según donde se haga click derecho
    ''' </summary>
    ''' <param name="sender"></param>
    ''' <param name="e"></param>
    ''' <remarks></remarks>
    Private Sub ListaDescargas_CellRightClick(sender As Object, e As BrightIdeasSoftware.CellRightClickEventArgs) Handles ListaDescargas.CellRightClick

        If ListaDescargas.SelectedObjects Is Nothing OrElse ListaDescargas.SelectedObjects.Count = 0 Then
            e.MenuStrip = MenuPanel
        Else
            VerErrorToolStripMenuItem.Visible = False
            VerProgresoDescompresionToolStripMenuItem.Visible = False
            ResetToolStripMenuItem.Visible = False
            PropiedadesToolStripMenuItem.Enabled = False
            PausarStripMenuItem.Visible = False
            ForceDownloadStripMenuItem.Visible = False
            RetryAllFailedMenuItem.Visible = False
            RemoveAllFailedMenuItem.Visible = False
            Dim failed = CollectErroneoFiles()
            If failed.Count > 0 Then
                RemoveAllFailedMenuItem.Visible = True
                ' A dead "Retry all failed" action is worse than hiding it when every
                ' remaining failure is permanent (dead link / bad key / blocked).
                RetryAllFailedMenuItem.Visible = failed.Any(Function(fic) Not fic.EsErrorPermanente)
            End If
            ' 批量组隐藏时连带藏起它的分隔线,避免"恢复列宽"上方出现双线。
            sepBatchMenuItem.Visible = RetryAllFailedMenuItem.Visible OrElse RemoveAllFailedMenuItem.Visible
            If ListaDescargas.SelectedObjects.Count = 1 Then
                PropiedadesToolStripMenuItem.Enabled = True
            End If
            For Each o As Object In ListaDescargas.SelectedObjects
                If TypeOf (o) Is IDescarga AndAlso CType(o, IDescarga).DescargaEstado = Estado.Erroneo Then
                    VerErrorToolStripMenuItem.Visible = True
                    ResetToolStripMenuItem.Visible = True
                    ' "强制下载"与 Reset 都跳过永久错误(死链/坏 key),对单文件直接隐藏;
                    ' 包分支里含可重试成员时仍显示,执行时逐个跳过永久错误。
                    Dim esPermanente As Boolean = True
                    If TypeOf (o) Is Fichero Then
                        esPermanente = CType(o, Fichero).EsErrorPermanente
                    ElseIf TypeOf (o) Is Paquete Then
                        esPermanente = Not CType(o, Paquete).SnapshotFicheros().Any(Function(fic) fic.DescargaEstado = Estado.Erroneo AndAlso Not fic.EsErrorPermanente)
                    Else
                        esPermanente = False
                    End If
                    If Not esPermanente Then
                        ForceDownloadStripMenuItem.Visible = True
                    End If
                ElseIf TypeOf (o) Is Fichero AndAlso CType(o, Fichero).DescargaEstado = Estado.Descargando Then
                    PausarStripMenuItem.Visible = True
                ElseIf TypeOf (o) Is Fichero AndAlso CType(o, Fichero).DescargaEstado = Estado.EnCola Then
                    ForceDownloadStripMenuItem.Visible = True
                ElseIf TypeOf (o) Is Fichero AndAlso CType(o, Fichero).DescargaEstado = Estado.Pausado Then
                    ForceDownloadStripMenuItem.Visible = True
                ElseIf TypeOf (o) Is Fichero AndAlso CType(o, Fichero).DescargaEstado = Estado.Descomprimiendo Then
                    VerProgresoDescompresionToolStripMenuItem.Visible = True
                End If
            Next
            PopulateQueueIdentityMenu()
            PrepareCloudQuotaActions()
            PrepareQueueWaitActions(ListaDescargas.SelectedObjects)
            e.MenuStrip = MenuDescarga
        End If
    End Sub

    Private Sub PopulateQueueIdentityMenu()
        While queueIdentityMenu.DropDownItems.Count > 0
            queueIdentityMenu.DropDownItems(0).Dispose()
        End While
        AddQueueIdentityMenuItem(Language.GetText("MegaAccount_Anonymous"), "", True)
        For Each status In MegaAccountService.Current.GetAccounts()
            Dim caption = If(status.AliasName = "", status.Email, status.AliasName & " (" & status.Email & ")")
            Dim availability = QueueAccountAvailability(status)
            If availability <> "" Then caption &= " · " & availability
            If status.Remember Then caption &= " · " & Language.GetText("MegaAccount_Remembered")
            AddQueueIdentityMenuItem(caption, status.Email, status.SignedIn AndAlso Not status.Connecting)
        Next
    End Sub

    Private Sub AddQueueIdentityMenuItem(caption As String, email As String, enabled As Boolean)
        Dim item As New ToolStripMenuItem(caption.Replace("&", "&&")) With {.Enabled = enabled}
        AddHandler item.Click, Sub() ChangeSelectedDownloadIdentity(email)
        queueIdentityMenu.DropDownItems.Add(item)
    End Sub

    Private Sub ChangeSelectedDownloadIdentity(email As String)
        If email <> "" Then
            Dim availability = QueueAccountAvailability(MegaAccountService.Current.GetStatus(email))
            If availability <> "" Then
                ToastForm.ShowToast(Me, availability)
                Return
            End If
        End If
        Dim files As New Generic.HashSet(Of Fichero)()
        Dim problem As String = ""
        SyncLock Mutex.ListaDescargas
            For Each selected In ListaDescargas.SelectedObjects
                Dim file = TryCast(selected, Fichero)
                Dim package = TryCast(selected, Paquete)
                If file IsNot Nothing Then files.Add(file)
                If package IsNot Nothing Then files.UnionWith(package.ListaFicheros)
            Next
            SyncLock Mutex.FicheroDownloader
                files.RemoveWhere(Function(file) file.DescargaEstado() = Estado.Completado)
                For Each file In files
                    If file.MegaDriveNodeHandle.HasValue Then
                        problem = "MegaDrive_AccountBound"
                        Exit For
                    End If
                    If Not file.CanChangeDownloadIdentity() Then
                        problem = "MegaAccount_QueueAccountInUse"
                        Exit For
                    End If
                    If email <> "" AndAlso file.MegaAccountDownloadLink Is Nothing Then
                        problem = "MegaAccount_QueueOnlyFiles"
                        Exit For
                    End If
                Next
                If problem = "" Then
                    For Each file In files
                        file.ChangeDownloadIdentity(email)
                    Next
                End If
            End SyncLock
        End SyncLock
        If problem <> "" Then
            ToastForm.ShowToast(Me, Language.GetText(problem))
        Else
            RefreshListaDescargas(False)
        End If
    End Sub

    ''' <summary>
    ''' Agregamos links con el menú contextual
    ''' </summary>
    ''' <param name="sender"></param>
    ''' <param name="e"></param>
    ''' <remarks></remarks>
    Private Sub AgregarLinksToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles AgregarLinksToolStripMenuItem.Click
        AgregarLink()
    End Sub

    Private Sub AgregarLinkStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles AgregarLinkStripMenuItem.Click
        AgregarLink()
    End Sub


    Private Sub btnAddLink_Click(sender As System.Object, e As System.EventArgs) Handles btnAddLink.Click
        AgregarLink()
    End Sub


    Private Sub LimpiarCompletados2ToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles LimpiarCompletados2ToolStripMenuItem.Click
        LimpiarCompletados()
    End Sub
    Private Sub LimpiarCompletadosToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles LimpiarCompletadosToolStripMenuItem.Click
        LimpiarCompletados()
    End Sub

    Private Sub LimpiarCompletados()
        Dim listaFicherosEliminar As New Generic.List(Of Fichero)
        SyncLock Mutex.ListaDescargas
            For Each paq As Paquete In Me.ListaPaquetes
                For Each fic As Fichero In paq.ListaFicheros
                    If fic.EstadoDescarga = Estado.Completado Then
                        listaFicherosEliminar.Add(fic)
                    End If
                Next
            Next
        End SyncLock
        For Each fic As Fichero In listaFicherosEliminar
            Log.WriteDebug("Deleting file " & fic.NombreFichero)
            Eliminar(fic, False, False)
        Next
        RefreshListaDescargas(True)
    End Sub


    Private Sub About_Click(sender As System.Object, e As System.EventArgs)

        Dim ventanaError As New Credits
        ventanaError.Text = Language.GetText("About")
        ventanaError.ShowDialog(Me)
        ventanaError.Dispose()

    End Sub

    Friend Sub FAQ_Click(sender As System.Object, e As System.EventArgs)
        Dim codIdi As String = Language.GetCurrentLanguageCode.ToUpperInvariant
        If codIdi.StartsWith("ES") Then
            System.Diagnostics.Process.Start(InternalConfiguration.ObtenerValueFromInternalConfig("FAQ_LINK_ES"))
        ElseIf codIdi.StartsWith("FR") Then
            System.Diagnostics.Process.Start(InternalConfiguration.ObtenerValueFromInternalConfig("FAQ_LINK_FR"))
        Else
            System.Diagnostics.Process.Start(InternalConfiguration.ObtenerValueFromInternalConfig("FAQ_LINK_EN"))
        End If
    End Sub

    Private _updateCheckInFlight As Integer = 0

    Private Sub CheckUpdates_Click(sender As System.Object, e As System.EventArgs)
        ' F8: manual check must actually query and show the result (was: open releases page).
        ' 防连点：上一次手动检查未回 UI 前再次点击直接忽略，
        ' 避免慢网络下排队弹出多个结果框要逐个点掉。
        If System.Threading.Interlocked.Exchange(_updateCheckInFlight, 1) = 1 Then Return
        System.Threading.Tasks.Task.Run(Sub()
            Dim url As String = Nothing
            Dim version As String = Nothing
            Dim checkError As String = Nothing
            Try
                Updater.ComprobarVersionMegadownloader(url, version, checkError)
            Catch ex As Exception
                checkError = ex.Message
                Log.WriteWarning("Manual version check failed: " & Log.SafeException(ex))
            End Try
            Log.WriteWarning("Manual version check requested")

            BeginInvoke(New Action(
                Sub()
                    System.Threading.Interlocked.Exchange(_updateCheckInFlight, 0)
                    _lastUpdateCheckError = checkError
                    ApplyUpdateCheckResult(url, version, True)
                End Sub))
        End Sub)
    End Sub


    Private Sub Collaborate_Click(sender As System.Object, e As System.EventArgs) Handles btnCollaborate.Click
        Dim codIdi As String = Language.GetCurrentLanguageCode.ToUpperInvariant
        If codIdi.StartsWith("ES") Then
            System.Diagnostics.Process.Start(InternalConfiguration.ObtenerValueFromInternalConfig("COLLABORATE_LINK_ES"))
        Else
            System.Diagnostics.Process.Start(InternalConfiguration.ObtenerValueFromInternalConfig("COLLABORATE_LINK_EN"))
        End If
    End Sub

    ''' <summary>
    ''' Botón de "Configuración"
    ''' </summary>
    ''' <param name="sender"></param>
    ''' <param name="e"></param>
    ''' <remarks></remarks>
    Private Sub btnConfig_Click(sender As System.Object, e As System.EventArgs) Handles btnConfig.Click
        OpenSettings(Me)
    End Sub

    Friend Sub OpenSettings(owner As IWin32Window, Optional showSubscriptions As Boolean = False)
        ' 设置窗口复用同一个实例：首次打开先构建，之后只刷新字段并重新显示。
        ' 关闭时窗体由 ShowDialog 隐藏而不销毁，重开实测约 0.2 秒。
        If _settingsForm Is Nothing OrElse _settingsForm.IsDisposed Then
            _settingsForm = New Configuration()
        End If
        _settingsForm.MainForm = Me
        _settingsForm.Config = Config
        _settingsForm.RequiereConfiguracion = False
        _settingsForm.PrepareForReopen()
        If showSubscriptions Then _settingsForm.SelectSubscriptionPage()
        _settingsForm.ShowDialog(owner)
    End Sub


    Private Sub VerStreaming_Click(sender As System.Object, e As System.EventArgs)
        If Main.IsFormAlreadyOpen(GetType(StreamingForm)) Is Nothing Then
            Dim frmName As New StreamingForm
            frmName.MainForm = Me
            frmName.Config = Me.Config
            frmName.Show()
        End If
    End Sub
    Private Sub CreateStegano_Click(sender As System.Object, e As System.EventArgs)
        If Main.IsFormAlreadyOpen(GetType(Stegano.SteganoWizardSave)) Is Nothing Then
            Dim frmName As New Stegano.SteganoWizardSave
            frmName.MainForm = Me
            frmName.Config = Me.Config
            frmName.Show()
        End If
    End Sub

    Private Sub UseStegano_Click(sender As System.Object, e As System.EventArgs)
        OpenSteganoWizard()
    End Sub

    Public Function OpenSteganoWizard() As Stegano.SteganoWizardLoad
        Dim f As Stegano.SteganoWizardLoad = CType(Main.IsFormAlreadyOpen(GetType(Stegano.SteganoWizardLoad)), Stegano.SteganoWizardLoad)
        If f Is Nothing Then
            f = New Stegano.SteganoWizardLoad
            f.MainForm = Me
            f.Config = Me.Config
            f.Show()
        End If
        Return f
    End Function


    Private Sub LibraryManager_Click(sender As System.Object, e As System.EventArgs)
        If Not Config.ServidorStreamingActivo Then
            MessageBox.Show(Language.GetText("Streaming server not activated"), Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Else
            System.Diagnostics.Process.Start(StreamingHelper.LibraryManagerURL(Config.ServidorStreamingPuerto, True))
        End If
    End Sub

    Private Sub SeeLibraryManager_Click(sender As System.Object, e As System.EventArgs)
        If Not Config.ServidorStreamingActivo Then
            MessageBox.Show(Language.GetText("Streaming server not activated"), Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Else
            System.Diagnostics.Process.Start(StreamingHelper.LibraryManagerURL(Config.ServidorStreamingPuerto, False))
        End If
    End Sub

    ''' <summary>左栏快捷入口:直接复用既有菜单命令的事件处理器,不复制业务逻辑,
    ''' 保证侧栏与菜单两条路径行为完全一致(避免逻辑分叉)。</summary>
    Private Sub navQuickExtractButton_Click(sender As Object, e As EventArgs) Handles navQuickExtractButton.Click
        VerDescompresor_Click(sender, e)
    End Sub

    Private Sub navQuickLibraryButton_Click(sender As Object, e As EventArgs) Handles navQuickLibraryButton.Click
        SeeLibraryManager_Click(sender, e)
    End Sub

    Private Sub navQuickLogsButton_Click(sender As Object, e As EventArgs) Handles navQuickLogsButton.Click
        VerLogs_Click(sender, e)
    End Sub

    Private Sub VerLogs_Click(sender As System.Object, e As System.EventArgs)
        Dim PathLog As String = IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MegaDownloader")

        If Not System.IO.Directory.Exists(PathLog) Then
            System.IO.Directory.CreateDirectory(PathLog)
        End If

        System.Diagnostics.Process.Start(PathLog)
    End Sub

    Private Sub CodificarEnlaces_Click(sender As System.Object, e As System.EventArgs)
        If Main.IsFormAlreadyOpen(GetType(EncodeLinksForm)) Is Nothing Then
            Dim frmName As New EncodeLinksForm
            frmName.MainForm = Me
            frmName.Show()
        End If
    End Sub

    Private Sub GenerateELC_Click(sender As System.Object, e As System.EventArgs)
        ' P2-4: 类型不匹配 —— 这里查重用的是 EncodeLinksForm,开的却是 ELCForm。
        ' 后果:开着"Encode links"时点"Generate ELC",条件恒为假 → 窗口永远打不开,
        ' 且没有任何提示;已经开着 ELC 时再点一次,查重的仍是 EncodeLinksForm
        ' (永远是 Nothing)→ 又开一个 ELC 窗口,每个都起一条常驻后台线程。
        ' 全仓 11 处 IsFormAlreadyOpen(GetType(...)) 里唯一的一处错配,改为按实际
        ' 要打开的窗体类型查重。
        If Main.IsFormAlreadyOpen(GetType(ELCForm)) Is Nothing Then
            Dim frmName As New ELCForm
            frmName.MainForm = Me
            frmName.Show()
        End If
    End Sub

    Public Sub StartDownload()
        TryStartDownload(True)
    End Sub

    Private Function TryStartDownload(showMessage As Boolean) As String
        Dim blocked = ScheduleStartBlockReason()
        If blocked IsNot Nothing Then
            If showMessage Then ToastForm.ShowToast(Me, blocked)
            Return blocked
        End If
        If MegaQuotaManager.IsQuarantined() AndAlso Not HasPendingMegaAccountDownload() Then
            If showMessage Then ShowQuotaBlockedToast()
            Return Language.GetText("Advice_Quota")
        End If
        SyncLock scheduleActionLock
            scheduleController.MarkManualStart()
            QuitarPausasIndividuales()
            Me.EstadoAplicacion = TipoEstadoAplicacion.Descargando
            ThrottledStreamController.GetController.Continuar()
        End SyncLock
        Return ""
    End Function
    Public Sub PauseDownload()
        If System.Threading.Volatile.Read(_startupQueueLoading) Then Return
        SyncLock scheduleActionLock
            scheduleController.MarkManualPause(Config.DownloadSchedule, DateTime.Now)
            QuitarDescargasIndividuales()
            Me.EstadoAplicacion = TipoEstadoAplicacion.Pausa
            ThrottledStreamController.GetController.Abortar()
        End SyncLock
    End Sub
    Public Sub StopDownload()
        If System.Threading.Volatile.Read(_startupQueueLoading) Then Return
        SyncLock scheduleActionLock
            scheduleController.MarkManualPause(Config.DownloadSchedule, DateTime.Now)
            QuitarDescargasIndividuales()
            Me.EstadoAplicacion = TipoEstadoAplicacion.Parado
            ThrottledStreamController.GetController.Abortar()
        End SyncLock
    End Sub

    Private Sub btnPlay_Click(sender As System.Object, e As System.EventArgs) Handles btnPlay.Click
        StartDownload()
    End Sub

    Private Function HasPendingMegaAccountDownload() As Boolean
        SyncLock Mutex.ListaDescargas
            For Each package As Paquete In ListaPaquetes
                For Each fic As Fichero In package.ListaFicheros
                    If Not fic.UsesMegaAccount Then Continue For
                    Select Case fic.DescargaEstado()
                        Case Estado.EnCola, Estado.Pausado, Estado.Verificando, Estado.CreandoLocal, Estado.Descargando
                            Return True
                    End Select
                Next
            Next
        End SyncLock
        Return False
    End Function

    ''' <summary>配额熔断提示。工具栏 Play 与"立即下载"(AddLinks)共用同一出口,
    ''' 免得两边的文案/倒计时格式走样。</summary>
    Private Sub ShowQuotaBlockedToast()
        Dim qrem As TimeSpan? = MegaQuotaManager.GetRemaining()
        Dim msg As String = Language.GetText("Quota_Error")
        If qrem.HasValue Then
            msg &= " (" & Language.GetText("Quota_Status").Replace("%T%", FormatQuotaRemaining(qrem.Value)) & ")"
        End If
        ToastForm.ShowToast(Me, msg)
    End Sub

    Private Sub btnPause_Click(sender As System.Object, e As System.EventArgs) Handles btnPause.Click
        PauseDownload()
    End Sub

    Private Sub btnStop_Click(sender As System.Object, e As System.EventArgs) Handles btnStop.Click
        StopDownload()
    End Sub


    Private Sub btnUpdate_Click(sender As System.Object, e As System.EventArgs) Handles btnUpdate.Click
        If String.IsNullOrEmpty(Me.UrlNuevaVersionMegadownloader) Then Exit Sub
        ' B3:更新 URL 只允许 https。version.xml 若被投毒/中间人替换,http 明文链接
        ' 会把用户送到钓鱼站;Process.Start 直接打开,必須掐掉降级。
        If Not Me.UrlNuevaVersionMegadownloader.StartsWith("https", StringComparison.OrdinalIgnoreCase) Then
            Log.WriteError("Update URL rejected (not https): " & Log.Redact(Me.UrlNuevaVersionMegadownloader))
            Exit Sub
        End If
        Dim Key As String = Fichero.ExtraerFileKey(UrlNuevaVersionMegadownloader)
        Dim LinkToAdd As String = UrlNuevaVersionMegadownloader
        If String.IsNullOrEmpty(Key) AndAlso URLExtractor.EsUrlAcortador(UrlNuevaVersionMegadownloader) Then
            ' P2-5: resolve the short link and use the RESOLVED URL for both the key
            ' extraction and the download. The old code assigned `url` but then
            ' re-extracted the key from the original short link (which never contains
            ' one), so the key stayed empty and clicking Update opened the browser
            ' instead of queueing the download. Keep the https-only policy for the
            ' resolved URL too.
            Dim url As String = Conexion.ObtenerUrlDesdeAcortador(UrlNuevaVersionMegadownloader)
            If Not String.IsNullOrEmpty(url) AndAlso url.StartsWith("https", StringComparison.OrdinalIgnoreCase) Then
                LinkToAdd = url
                Key = Fichero.ExtraerFileKey(url)
            End If
        End If

        If String.IsNullOrEmpty(Key) Then
            ' Parece que no es un link de mega, será un link directo al ejecutable...
            System.Diagnostics.Process.Start(UrlNuevaVersionMegadownloader)
        Else
            AgregarLink(LinkToAdd, "MegaDownloader v" & VersionNuevaVersionMegadownloader, True, False)
        End If
    End Sub

    Private Sub AbrirEnCarpetaToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles AbrirEnCarpetaToolStripMenuItem.Click
        If ListaDescargas.SelectedObjects Is Nothing Then Exit Sub
        Dim Ruta As String = ""
        For Each selobject As Object In ListaDescargas.SelectedObjects
            If TypeOf (selobject) Is Fichero Then
                Ruta = CType(selobject, Fichero).RutaLocal
            ElseIf TypeOf (selobject) Is Paquete Then
                Ruta = CType(selobject, Paquete).RutaLocal
            End If
        Next
        ' 未选中任何条目(或条目尚无本地路径)时直接退出,避免弹出误导性的空目录错误
        If String.IsNullOrEmpty(Ruta) Then Exit Sub
        If System.IO.Directory.Exists(Ruta) Then
            System.Diagnostics.Process.Start(Ruta)
        Else
            MessageBox.Show(Language.GetText("Directory %D% does not exist").Replace("%D%", Ruta), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
        End If

    End Sub

    ' Reset 与"全部重试"/"强制下载"同一语义：永久错误跳过（死链点了立刻变红只添困惑），
    ' 配额失败/云盘节点/已交付成品保留断点，其余才清零重下。
    Private Shared Sub ResetFailedFile(fic As Fichero)
        If fic.EsErrorPermanente Then Return
        fic.ResetearDescarga(preserveProgress:=fic.FailedByQuota OrElse fic.MegaDriveNodeHandle.HasValue OrElse fic.HasDeliveredOutput)
        fic.PausaIndividual = False
        fic.SetDescargaEstado = Estado.EnCola
    End Sub

    Private Sub ResetToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles ResetToolStripMenuItem.Click
        SyncLock Mutex.ListaDescargas
            For Each obj As Object In ListaDescargas.SelectedObjects
                If TypeOf (obj) Is Paquete Then
                    For Each fic As Fichero In CType(obj, Paquete).ListaFicheros
                        If fic.DescargaEstado = Estado.Erroneo Then
                            Log.WriteDebug("Reseting file " & fic.NombreFichero)
                            ResetFailedFile(fic)
                        End If
                    Next
                ElseIf TypeOf (obj) Is Fichero Then
                    Dim fic As Fichero = CType(obj, Fichero)
                    If fic.DescargaEstado = Estado.Erroneo Then
                        Log.WriteDebug("Reseting file " & fic.NombreFichero)
                        ResetFailedFile(fic)
                    End If
                End If
            Next
        End SyncLock
        RefreshListaDescargas(True)

    End Sub


    Private Sub VerProgresoDescompresionToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles VerProgresoDescompresionToolStripMenuItem.Click
        If Main.IsFormAlreadyOpen(GetType(Descompresor)) Is Nothing Then
            Dim frmName As New Descompresor
            frmName.Show()
        End If
    End Sub

    ''' <summary>Error text for the "See error" action. A task saved by an older version may have
    ''' failed without a persisted description; it must not inherit an unrelated quota message.</summary>
    Friend Shared Function ErrorReportText(selected As System.Collections.IEnumerable) As String
        Dim ht As New HashSet(Of String) ' Evitamos repetidos (por ejemplo si seleccionamos un paquete y sus ficheros, saldrían los errores 2 veces)
        For Each obj As Object In selected
            If TypeOf (obj) Is Paquete Then
                For Each fic As Fichero In CType(obj, Paquete).ListaFicheros
                    If fic.DescargaEstado = Estado.Erroneo AndAlso Not String.IsNullOrWhiteSpace(fic.DescripcionError) Then
                        ht.Add(fic.DescripcionError)
                    End If
                Next
            ElseIf TypeOf (obj) Is Fichero Then
                Dim fic As Fichero = CType(obj, Fichero)
                If fic.DescargaEstado = Estado.Erroneo AndAlso Not String.IsNullOrWhiteSpace(fic.DescripcionError) Then
                    ht.Add(fic.DescripcionError)
                End If
            End If
        Next
        Dim msg As String = ""
        For Each Str As String In ht
            msg &= Str & vbNewLine & vbNewLine
        Next
        msg = msg.Trim
        ' RC:老队列重启后描述为空时不再弹空白窗,给可操作 fallback。
        If msg.Length = 0 Then msg = Language.GetText("Notify_UnknownError")
        Return msg
    End Function

    Private Sub VerErrorToolStripMenuItem_Click(sender As Object, e As System.EventArgs) Handles VerErrorToolStripMenuItem.Click

        Dim ventanaError As New PantallaMsg
        ventanaError.Text = Language.GetText("Error information")
        ventanaError.TextoError = ErrorReportText(ListaDescargas.SelectedObjects)
        ventanaError.ShowDialog(Me)
        ventanaError.Dispose()
    End Sub

    Private Sub VerLinksToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles VerLinksToolStripMenuItem.Click
        VerLinks(False, False)
    End Sub
    Private Sub VerLinksDescToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles VerLinksDescToolStripMenuItem.Click
        VerLinks(True, False)
    End Sub
    Private Sub OcultarEnlacesImagenMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles OcultarEnlacesImagenMenuItem.Click
        VerLinks(True, True)
    End Sub

    Private Sub VerLinks(DescripcionFichero As Boolean, stegano As Boolean)
        Dim ht As New HashSet(Of String) ' Evitamos repetidos (por ejemplo si seleccionamos un paquete y sus ficheros, saldrían los links 2 veces)
        For Each obj As Object In ListaDescargas.SelectedObjects
            If TypeOf (obj) Is Paquete Then
                For Each fic As Fichero In CType(obj, Paquete).ListaFicheros
                    If DescripcionFichero Then
                        ht.Add(GetFullFileDesc(fic))
                    Else
                        ht.Add(If(fic.LinkVisible, fic.URL, Fichero.HIDDEN_LINK_DESC))
                    End If
                Next
            ElseIf TypeOf (obj) Is Fichero Then
                Dim fic As Fichero = CType(obj, Fichero)
                If DescripcionFichero Then
                    ht.Add(GetFullFileDesc(fic))
                Else
                    ht.Add(If(fic.LinkVisible, fic.URL, Fichero.HIDDEN_LINK_DESC))
                End If
            End If
        Next
        Dim msg As New System.Text.StringBuilder

        Dim order As Boolean = DescripcionFichero

        If order Then
            For Each Str As String In (From s In ht Order By s)
                msg.Append(Str & vbNewLine & If(DescripcionFichero, vbNewLine, String.Empty))
            Next
        Else
            For Each Str As String In ht
                msg.Append(Str & vbNewLine & If(DescripcionFichero, vbNewLine, String.Empty))
            Next
        End If

        If stegano Then

            Dim frm As Form = IsFormAlreadyOpen(GetType(Stegano.SteganoWizardSave))
            ' Si ya está abierta la pantalla no la volvemos a abrir
            If (frm Is Nothing) Then
                Dim frmStegano As New Stegano.SteganoWizardSave
                frmStegano.MainForm = Me
                frmStegano.Config = Me.Config
                frmStegano.txtLinks.Text = msg.ToString.Trim
                frmStegano.Show()
            Else
                Dim frmStegano As Stegano.SteganoWizardSave = CType(frm, MegaDownloader.Stegano.SteganoWizardSave)
                If String.IsNullOrEmpty(frmStegano.txtLinks.Text) Then
                    frmStegano.txtLinks.Text = msg.ToString.Trim
                Else
                    frmStegano.txtLinks.Text &= vbNewLine & msg.ToString.Trim
                End If
                frmStegano.Focus()
            End If

        Else

            Dim ventanaError As New PantallaMsg
            ventanaError.Text = Language.GetText("Links")
            ventanaError.TextoError = msg.ToString.Trim
            ventanaError.MostrarCodificarEnlaces = True
            ventanaError.ShowDialog(Me)
            ventanaError.Dispose()

        End If

    End Sub

    Private Function GetFullFileDesc(ByRef fic As Fichero) As String
        Dim str As New System.Text.StringBuilder
        str.Append(fic.DescargaNombre)
        If fic.TamanoBytes > 0 Then
            str.Append(" (").Append(PintarTamano(fic.TamanoBytes)).Append(")")
        End If
        str.Append(vbNewLine)
        If fic.LinkVisible Then
            str.Append(fic.URL)
        Else
            str.Append(Fichero.HIDDEN_LINK_DESC)
        End If
        Return str.ToString
    End Function

    Private Sub PropiedadesToolStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles PropiedadesToolStripMenuItem.Click
        If TypeOf (ListaDescargas.SelectedObject) Is IDescarga Then
            Dim v As New PropiedadesDescarga
            v.Descarga = CType(ListaDescargas.SelectedObject, IDescarga)
            v.ShowDialog(Me)

            v.Dispose()
        End If
    End Sub

    Private Sub PausarStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles PausarStripMenuItem.Click
        For Each o As Object In ListaDescargas.SelectedObjects
            If TypeOf (o) Is Fichero AndAlso CType(o, Fichero).DescargaEstado = Estado.Descargando Then
                PonerFicheroEnPausa(CType(o, Fichero))
            End If
        Next
    End Sub

    Private Sub ForceDownloadStripMenuItem_Click(sender As System.Object, e As System.EventArgs) Handles ForceDownloadStripMenuItem.Click
        For Each file As Fichero In CollectForceDownloadTargets(ListaDescargas.SelectedObjects)
            ForzarDescarga(file)
        Next
    End Sub

    ' Expand selected packages into retryable files; permanent failures are skipped.
    Friend Shared Function CollectForceDownloadTargets(selected As System.Collections.IEnumerable) As Generic.List(Of Fichero)
        Dim targets As New Generic.List(Of Fichero)()
        If selected Is Nothing Then Return targets
        For Each o As Object In selected
            Dim file As Fichero = TryCast(o, Fichero)
            If file IsNot Nothing Then
                If Not file.EsErrorPermanente AndAlso
                   (file.DescargaEstado = Estado.Pausado OrElse file.DescargaEstado = Estado.EnCola OrElse file.DescargaEstado = Estado.Erroneo) Then
                    targets.Add(file)
                End If
            Else
                Dim package As Paquete = TryCast(o, Paquete)
                If package IsNot Nothing Then
                    For Each child As Fichero In package.SnapshotFicheros()
                        If child.EsErrorPermanente Then Continue For
                        If child.DescargaEstado = Estado.Pausado OrElse child.DescargaEstado = Estado.EnCola OrElse child.DescargaEstado = Estado.Erroneo Then
                            targets.Add(child)
                        End If
                    Next
                End If
            End If
        Next
        Return targets
    End Function

#End Region

#Region "Agregar enlaces"

    Public Async Sub ComprobarYAgregarLinks(ByVal Texto As String, ExtraerURLs As Boolean, EsconderLinks As Boolean,
                                          Optional clipboardInput As Boolean = True)

        If Me.IsDisposed OrElse Cerrando Then Return
        If Me.InvokeRequired Then
            Me.BeginInvoke(New Action(Sub() ComprobarYAgregarLinks(Texto, ExtraerURLs, EsconderLinks, clipboardInput)))
            Return
        End If
        Try
            ' Capture the copy-time focus before background parsing can yield to another app.
            Dim inbox As AddLinks = TryCast(IsFormAlreadyOpen(GetType(AddLinks)), AddLinks)
            If clipboardInput AndAlso inbox IsNot Nothing AndAlso inbox.ContainsFocus Then
                ' The user is already typing in AddLinks; do not pop a second
                ' dialog. Keep the text so it is merged when that dialog closes.
                _pendingClipboardText = Texto
                _pendingClipboardExtraer = ExtraerURLs
                Return
            End If
            If Not Await WaitForStartupQueueAsync() Then Return
            Dim parsed = Await System.Threading.Tasks.Task.Run(Function() Tuple.Create(URLExtractor.ExtraerConfiguracionELC(Texto), URLExtractor.ExtraerURLs(Texto)))
            If Me.IsDisposed OrElse Cerrando Then Return

            Dim frm As Form = IsFormAlreadyOpen(GetType(AddLinks))
            ' Si ya está abierta la pantalla de agregar link no la volvemos a abrir
            If (frm Is Nothing) Then

                ' Si tenemos abierta la pantalla de "ver links", seguramente copiemos los links así que no queremos que salte
                ' ToastForm deliberately NOT listed: it is a 2-second notification with no links
                ' in it, and blocking on it silently swallowed whatever the user copied right
                ' after adding a package (which is exactly when the toast is showing).
                Dim formsDiscarded As New Generic.List(Of Type)
                formsDiscarded.Add(GetType(PantallaMsg))
                formsDiscarded.Add(GetType(ELCForm))
                formsDiscarded.Add(GetType(EncodeLinksForm))
                If clipboardInput Then
                    For Each t As Type In formsDiscarded
                        frm = IsFormAlreadyOpen(t)
                        If (frm IsNot Nothing) Then
                            ' Do not drop a copy made while a link/error dialog
                            ' is open. The 1s recovery heartbeat replays it
                            ' once those forms are gone.
                            _pendingClipboardText = Texto
                            _pendingClipboardExtraer = ExtraerURLs
                            Exit Sub
                        End If
                    Next
                End If

                Dim ConfigsELC As Generic.List(Of String) = parsed.Item1
                If ConfigsELC IsNot Nothing AndAlso ConfigsELC.Count > 0 Then
                    Dim Helper As New ELCAccountHelper(Me.Config)
                    If Helper.ImportConfig(ConfigsELC, Me) Then
                        Helper.SaveToConfig(Me.Config)
                        ' P0-1: SaveToConfig only updates the in-memory list. Without a forced
                        ' save the imported accounts never reach disk (the background periodic
                        ' GuardarXML(False) compares a snapshot taken before the ELCAccounts
                        ' node is appended, so it sees "no change" and skips the write).
                        Me.Config.GuardarXML(True)
                    End If
                    Helper.Dispose()
                End If


                Dim URLs As Generic.List(Of String) = parsed.Item2
                If URLs IsNot Nothing AndAlso URLs.Count > 0 Then

                    ' Damos foco a la ventana
                    Me.Activate()

                    AgregarLink(Texto, String.Empty, ExtraerURLs, EsconderLinks, parsed.Item2)
                End If

            ElseIf frm.GetType.FullName = GetType(AddLinks).FullName Then
                ' Añadimos links a la ventana ya abierta
                Dim frmName As AddLinks = CType(frm, AddLinks)
                If frmName.AgregarEnlaces(Texto, False, ExtraerURLs, EsconderLinks, parsed.Item2) Then
                    frmName.PonerFoco()
                End If
            End If
        Catch ex As Exception
            Log.WriteWarning("Importing clipboard links failed: " & Log.SafeException(ex))
        End Try
    End Sub

    Private Sub AgregarLink()
        If StartupQueueUnavailable Then
            ToastForm.ShowToast(Me, Language.GetText("Queue_LoadFailed"))
            Return
        End If
        AgregarLink(String.Empty, String.Empty, True, False)
    End Sub

    Private Async Sub AgregarLink(Url As String, ByVal NombrePaquete As String, ByVal ExtraerURLs As Boolean, EsconderLinks As Boolean, Optional parsed As Generic.List(Of String) = Nothing)
        If Not Await WaitForStartupQueueAsync() Then Return
        ' This method is Async Sub: when the startup-completion task is not yet set
        ' (for example command-line URLs processed during CompleteStartup, before
        ' _startupQueueCompletion is signalled), the Await above yields and the rest of
        ' this body runs later on the UI thread, OUTSIDE the caller's Try/Catch. Any
        ' exception here would then escape the Async Sub as an unhandled async-void
        ' exception (logged, but destabilising the message loop). Keep it contained.
        Try
            Dim importedPackage As Paquete
            Dim openStegano As Boolean
            Using frmName As New AddLinks
                frmName.Main = Me

                frmName.Config = Me.Config
                If Not String.IsNullOrEmpty(Url) Then
                    frmName.AgregarEnlaces(Url, True, ExtraerURLs, EsconderLinks, parsed)
                End If
                If Not String.IsNullOrEmpty(NombrePaquete) Then
                    frmName.txtNombre.Text = NombrePaquete
                End If

                frmName.ShowDialog(Me)

                importedPackage = frmName.LastImportedPackage
                openStegano = frmName.OpenSteganoLoadOnExit
            End Using

            If importedPackage IsNot Nothing Then RevealImportedPackage(importedPackage)


            ' Ñapa para abrir el cuadro de carga esteganografica... necesario porque AddLinks contiene un botón a ese cuadro :/
            If openStegano Then OpenSteganoWizard()
        Catch ex As Exception
            Log.WriteError("Adding links failed: " & Log.SafeException(ex))
        End Try
    End Sub


    ' Append params
    Public Sub ProcessArgs(args As String())
        If args Is Nothing OrElse args.Length = 0 Then Exit Sub
        If DeferStartupArguments(args) Then Return

        ' 只有首个参数确实是本程序的可执行文件路径时才剥掉。此前用 Contains(assemblyName),
        ' 于是 "D:\MegaDownloader\links.dlc" 这类路径也被当成程序名剥掉 —— 第二实例传进来的
        ' .dlc/.elc 被静默丢弃(GetParameters 已经剥过一次 exe)。
        Dim exePath As String = System.Windows.Forms.Application.ExecutablePath
        If String.Equals(args(0), exePath, StringComparison.OrdinalIgnoreCase) Then
            ' First argument is app, ignore
            args = args.ToList.Skip(1).ToArray
        End If
        If args.Length = 0 Then Exit Sub


        Dim URLlist As New Generic.HashSet(Of String)
        Dim DLCList As New Generic.HashSet(Of String)
        For Each arg As String In args

            Dim ConfigsELC As Generic.List(Of String) = URLExtractor.ExtraerConfiguracionELC(arg)
            If ConfigsELC IsNot Nothing AndAlso ConfigsELC.Count > 0 Then
                Dim Helper As New ELCAccountHelper(Me.Config)
                If Helper.ImportConfig(ConfigsELC, Me) Then
                    Helper.SaveToConfig(Me.Config)
                    ' P0-1: same as ComprobarYAgregarLinks — persist imported accounts now.
                    Me.Config.GuardarXML(True)
                End If
                Helper.Dispose()
            End If

            For Each url As String In URLExtractor.ExtraerURLs(arg)
                URLlist.Add(url)
            Next
            ' ⑦:双击/命令行 .elc 此前无分支静默无操作;多 .dlc 只取 [0]。统一排队逐个导入。
            If IO.File.Exists(arg) AndAlso (arg.ToUpper.EndsWith(".DLC") OrElse arg.ToUpper.EndsWith(".ELC")) Then
                DLCList.Add(arg)
            End If
        Next
        If URLlist.Count > 0 Then
            ComprobarYAgregarLinks(String.Join(vbNewLine, URLlist.ToArray), True, False, False)
        End If
        For Each dlcPath As String In DLCList
            AddDLC(dlcPath)
        Next

    End Sub



#End Region

#Region "Agregar DLCs"

    ' Owned by the UI thread, including the completion of each queued import.
    Private DLCProcessing As Boolean
    Private ReadOnly DLCQueue As New Generic.Queue(Of String)

    Private Sub AddDLC(DLCFilePath As String)
        If String.IsNullOrWhiteSpace(DLCFilePath) Then Return
        DLCQueue.Enqueue(DLCFilePath)
        PumpDLCQueue()
    End Sub

    Private Async Sub PumpDLCQueue()
        If DLCProcessing Then Return
        DLCProcessing = True
        Try
            While DLCQueue.Count > 0 AndAlso Not Cerrando AndAlso Not IsDisposed
                Dim path As String = DLCQueue.Dequeue()
                Dim read = Task.Run(Function() ReadLinkContainer(path))
                Dim finished = Await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(30)))
                If Cerrando OrElse IsDisposed Then Return

                ' A late read only owns its own result and cannot affect the next item.
                Dim result = If(finished Is read, read.Result, Tuple.Create(Of String, String)(Nothing, "30s timeout"))
                If result.Item2 IsNot Nothing Then
                    MessageBox.Show(Me, Language.GetText("The DLC could not be loaded. Reason: %REASON").Replace("%REASON", result.Item2),
                                    Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                Else
                    ComprobarYAgregarLinks(result.Item1, True, False, False)
                End If
            End While
        Finally
            DLCProcessing = False
        End Try
    End Sub

    Private Shared Function ReadLinkContainer(path As String) As Tuple(Of String, String)
        Try
            If Not IO.File.Exists(path) Then Return Tuple.Create(Of String, String)(Nothing, Language.GetText("The path is not valid"))
            If Not path.EndsWith(".elc", StringComparison.OrdinalIgnoreCase) Then
                Return Tuple.Create(Of String, String)(Nothing, Language.GetText("DLC format is no longer supported (dcrypt.it service discontinued). Please use .elc files instead."))
            End If
            Dim elc As String = IO.File.ReadAllText(path)
            If elc.Length = 0 Then Return Tuple.Create(Of String, String)(Nothing, Language.GetText("ELC file is empty"))
            Return Tuple.Create("mega://" & URLExtractor.SERVERENCODEDPREFIX & elc, CStr(Nothing))
        Catch ex As Exception
            Log.WriteError("Error processing DLC: " & Log.SafeException(ex))
            Return Tuple.Create(Of String, String)(Nothing, ex.Message)
        End Try
    End Function

#End Region


End Class

