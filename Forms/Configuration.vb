Imports System.IO

Public Class Configuration

    Public Sub New()
        SuspendLayout()
        InitializeComponent()
        UiStyles.InitializeForm(Me)
        InitConfigurationLayout()
        ResumeLayout(True)
        AddHandler TabControl1.SelectedIndexChanged, AddressOf SettingsTabChanged
        AddHandler Shown, AddressOf ConfigurationShown
    End Sub

    Public Config As Configuracion
    Public MainForm As Main
    Public RequiereConfiguracion As Boolean = False
    Friend StartupConfigurationSaved As Boolean = False

    Public Const PASSWORDDEFECTO As String = "*****"

	' P1-9:设置搜索框。回车按当前语言文本定位 Tab(控件 Text 已翻译,10 语言零额外工作)。
	Private Const EM_SETCUEBANNER As Integer = &H1501
	<System.Runtime.InteropServices.DllImport("user32.dll", CharSet:=System.Runtime.InteropServices.CharSet.Unicode)>
	Private Shared Function SendMessage(hWnd As IntPtr, msg As Integer, wParam As Integer, lParam As String) As IntPtr
	End Function

	Private Sub TrySetSearchCue()
		Try
			Dim h As IntPtr = txtSearchConfig.Handle
			SendMessage(h, EM_SETCUEBANNER, 0, Language.GetText("Config_SearchHint"))
		Catch ex As Exception
			Log.WriteError("TrySetSearchCue failed: " & ex.ToString)
		End Try
	End Sub

	''' <summary>搜索框里的 Enter 只执行搜索。窗体设了 AcceptButton=btnGuardar,
	''' WinForms 会把单行 TextBox 的 Enter 当对话框键直接点"保存"并关窗,
	''' 所以必须在 ProcessCmdKey(早于 ProcessDialogKey)阶段截住。</summary>
	Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
		If keyData = Keys.Enter AndAlso txtSearchConfig IsNot Nothing AndAlso txtSearchConfig.Focused Then
			LocateConfigText(txtSearchConfig.Text)
			Return True
		End If
		Return MyBase.ProcessCmdKey(msg, keyData)
	End Function

	Private Sub LocateConfigText(raw As String)
		Try
			Dim q As String = raw.Trim().ToLowerInvariant()
			If q.Length < 2 Then Return
			For Each tp As TabPage In TabControl1.TabPages
				' 设置搜索必须能搜到尚未打开过的页：先按需构建该页，
				' 再检查标题/控件文本。搜索是用户主动操作，构建成本可以接受。
				EnsureSettingsPage(tp)
				If tp.Text.ToLowerInvariant().Contains(q) Then
					TabControl1.SelectedTab = tp
					Return
				End If
				Dim hit As Control = FindConfigControl(tp, q)
				If hit IsNot Nothing Then
					TabControl1.SelectedTab = tp
                        tp.PerformLayout()
                        tp.ScrollControlIntoView(hit)
					If hit.CanSelect Then
						hit.Focus()
					ElseIf hit.Parent IsNot Nothing AndAlso hit.Parent.CanSelect Then
						hit.Parent.Focus()
					Else
						TabControl1.Focus()
					End If
					Return
				End If
			Next
			' RC:无命中给声音反馈,此前零反馈以为按钮死了。
			Try
				System.Media.SystemSounds.Beep.Play()
			Catch
			End Try
		Catch ex As Exception
			Log.WriteError("LocateConfigText failed: " & ex.ToString)
		End Try
	End Sub

	Private Shared Function FindConfigControl(parent As Control, q As String) As Control
		For Each c As Control In parent.Controls
			If TypeOf c Is TextBox OrElse TypeOf c Is ComboBox OrElse TypeOf c Is CheckBox _
					OrElse TypeOf c Is Button OrElse TypeOf c Is LinkLabel OrElse TypeOf c Is Label _
					OrElse TypeOf c Is GroupBox OrElse TypeOf c Is NumericUpDown _
					OrElse TypeOf c Is ListBox OrElse TypeOf c Is CheckedListBox _
					OrElse TypeOf c Is DataGridView Then
				If c.Text IsNot Nothing AndAlso c.Text.ToLowerInvariant().Contains(q) Then Return c
				' ComboBox 下拉候选项存在 DataSource/Items,当前 Text 搜不到时继续搜候选项。
				If TypeOf c Is ComboBox Then
					Try
						Dim cb As ComboBox = CType(c, ComboBox)
						If TypeOf cb.DataSource Is System.Windows.Forms.BindingSource Then
							For Each v As Object In CType(cb.DataSource, System.Windows.Forms.BindingSource)
								Dim s As String = ""
								If TypeOf v Is Generic.KeyValuePair(Of String, String) Then
									s = CType(v, Generic.KeyValuePair(Of String, String)).Value
								Else
									s = If(v Is Nothing, "", v.ToString())
								End If
								If Not String.IsNullOrEmpty(s) AndAlso s.ToLowerInvariant().Contains(q) Then Return c
							Next
						Else
							For Each it As Object In cb.Items
								Dim s As String = If(it Is Nothing, "", it.ToString())
								If Not String.IsNullOrEmpty(s) AndAlso s.ToLowerInvariant().Contains(q) Then Return c
							Next
						End If
					Catch
					End Try
				End If
			End If
			Dim inner As Control = FindConfigControl(c, q)
			If inner IsNot Nothing Then Return inner
		Next
		Return Nothing
	End Function

    Private configurationLoaded As Boolean
    Private elcAccountsLoaded As Boolean
    Private themeApplied As Boolean
    ' Load 只在首开触发；复用重开靠 PrepareForReopen 调 ReloadConfigurationValues 重填。
    ' 该标志防止重开时重复给 combo 赋 DataSource（订阅事件会翻倍）。
    Private configurationDataBound As Boolean
    ' comboTheme 的选项文本只填一次；签名变才换，避免切语言重开后文本陈旧。
    Private themeOptionsSignature As String

    Private Sub Configuration_Load(sender As Object, e As System.EventArgs) Handles Me.Load

        Dim suspended = UiStyles.SuspendLayouts(Me)
        Try
            ' ELC 页在第一次选中前不创建，避免 DataGridView 的构造/JIT 影响首次打开。
            If ElcAccountControl IsNot Nothing Then ElcAccountControl.Config = Config

            Translate()
            If settingsPagesBuilt.Contains(subscriptionPage) Then LoadSubscriptionSettings()
            TrySetSearchCue()
            If Not configurationDataBound Then
                BindConfigurationCombos()
                configurationDataBound = True
            End If
            ReloadConfigurationValues()
            configurationLoaded = True
            EnsureElcAccounts()
        Finally
            UiStyles.ResumeLayouts(suspended)
        End Try

    End Sub

    ''' <summary>combo 数据源与显示文本只在首次打开绑定一次。复用重开时
    ''' ReloadConfigurationValues 只刷新选中值，不重绑，避免事件订阅翻倍。</summary>
    Private Sub BindConfigurationCombos()
            Dim ListaLogs As New Generic.Dictionary(Of String, String)
            ListaLogs(Log.LevelLogType.Minimal.ToString) = Language.GetText("Log_Minimum")
            ListaLogs(Log.LevelLogType.Normal.ToString) = Language.GetText("Log_Normal")
            ListaLogs(Log.LevelLogType.Info.ToString) = Language.GetText("Log_Informative")
            ListaLogs(Log.LevelLogType.Debug.ToString) = Language.GetText("Log_Debug")
            ' The combo is detached from the form until the advanced page is built.
            comboLog.BindingContext = BindingContext
            comboLog.DataSource = New BindingSource(ListaLogs, Nothing)
            comboLog.DisplayMember = "Value"
            comboLog.ValueMember = "Key"


            Dim ListaPrioridadExtraccion As New Generic.Dictionary(Of String, String)
            ListaPrioridadExtraccion(DescompresionPriority.Normal.ToString) = Language.GetText("Priority_Normal")
            ListaPrioridadExtraccion(DescompresionPriority.Low.ToString) = Language.GetText("Priority_Low")
            ' P2-9:VeryLow 必须也在列表里。DescompresionPriority 枚举定义了该成员且
            ' DescompresionThrottle 有对应实现(Sleep 3ms),存量 Configuration.xml 也可能存着
            ' "VeryLow"(v1.8 继承或手工编辑)。此前下拉只有 Normal/Low → 绑定该存量值失败 →
            ' SelectedIndex=-1、SelectedValue=Nothing → 保存时 Enum.IsDefined(type, Nothing) 抛
            ' ArgumentNullException → 整份配置静默丢失。让下拉能表示枚举的每个合法值即可
            ' 从根上消除该触发条件(与 :591 的空值守卫互为双保险)。
            ListaPrioridadExtraccion(DescompresionPriority.VeryLow.ToString) = Language.GetText("Priority_VeryLow")
            comboPrioridad.DataSource = New BindingSource(ListaPrioridadExtraccion, Nothing)
            comboPrioridad.DisplayMember = "Value"
            comboPrioridad.ValueMember = "Key"


            Dim ListaIdiomas As New Generic.List(Of Generic.KeyValuePair(Of String, String)) From {
                New Generic.KeyValuePair(Of String, String)(Language.FollowSystemLanguageCode, Language.GetText("Theme_Auto"))}
            ListaIdiomas.AddRange(Language.GetAvailableLanguages())
            comboIdiomas.DataSource = New BindingSource(ListaIdiomas, Nothing)
            comboIdiomas.DisplayMember = "Value"
            comboIdiomas.ValueMember = "Key"

            Dim ListaTemas As New Generic.Dictionary(Of String, String)
            ListaTemas(ConfiguracionUI.ThemeModeType.Auto.ToString) = Language.GetText("Theme_Auto")
            ListaTemas(ConfiguracionUI.ThemeModeType.Light.ToString) = Language.GetText("Theme_Light")
            ListaTemas(ConfiguracionUI.ThemeModeType.Dark.ToString) = Language.GetText("Theme_Dark")
            comboTheme.DataSource = New BindingSource(ListaTemas, Nothing)
            comboTheme.DisplayMember = "Value"
            comboTheme.ValueMember = "Key"
            themeOptionsSignature = Language.GetText("Theme_Auto") & "|" & Language.GetText("Theme_Light") & "|" & Language.GetText("Theme_Dark")
    End Sub

    ''' <summary>按当前 Config 重填全部已建控件，并刷新已建订阅页。
    ''' 首开由 Configuration_Load 调用（在 BindConfigurationCombos 之后）；
    ''' 复用重开由 PrepareForReopen 调用，丢弃上次取消掉的编辑。</summary>
    Private Sub ReloadConfigurationValues()
            If ElcAccountControl IsNot Nothing Then ElcAccountControl.Config = Config
            If settingsPagesBuilt.Contains(subscriptionPage) Then LoadSubscriptionSettings()

            txtRuta.Text = Config.RutaDefecto
            If String.IsNullOrEmpty(txtRuta.Text) Then
                txtRuta.Text = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            End If
            txtUsuario.Text = Config.Usuario
            txtPassword.Text = PASSWORDDEFECTO

            txtVLCPath.Text = Config.VLCPath
            If String.IsNullOrEmpty(Config.VLCPath) Then
                Try
                    Dim registryKey As Microsoft.Win32.RegistryKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("SOFTWARE\VideoLan\VLC", False)
                    If registryKey Is Nothing Then
                        registryKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("SOFTWARE\Wow6432Node\VideoLan\VLC", False)
                    End If
                    If registryKey IsNot Nothing AndAlso registryKey.GetValue("InstallDir") IsNot Nothing Then
                        Dim VLCInstallDir As Object = registryKey.GetValue("InstallDir")
                        txtVLCPath.Text = CStr(VLCInstallDir)
                    End If
                Catch ex As Security.SecurityException
                    Log.WriteError("SECURITY ERROR: Not enough privileges to access the registry. Can't read VLC path.")
                End Try
            End If

            chkAnalisisPortapapeles.Checked = Config.AnalizarPortapapeles
            chkCrearDirectorio.Checked = Config.CrearDirectorioPaquete
            chkUnZip.Checked = Config.ExtraerAutomaticamente
            chkApagarPC.Checked = Config.ApagarPC
            chkCheckUpdates.Checked = Config.CheckUpdates
            chkUpdateManualOnly.Checked = Config.UpdateManualOnly
            txtUpdateCheckInterval.Text = Config.UpdateCheckIntervalHours.ToString
            chkUltimaConfig.Checked = Config.MantenerUltimaConfiguracion
            chkComenzarPlay.Checked = Config.ComenzarDescargando
            chkStartWindows.Checked = Config.IniciarConWindows
            chkMegaProtocol.Checked = MegaURIProtocol.IsRegisteredForCurrentExe()
            initialMegaProtocolRegistered = chkMegaProtocol.Checked
            comboLog.SelectedValue = Config.NivelLog.ToString
            comboPrioridad.SelectedValue = Config.PrioridadDescompresion.ToString
            comboIdiomas.SelectedValue = Language.NormalizeLanguagePreference(Config.Idioma)
            If String.IsNullOrEmpty(CStr(comboIdiomas.SelectedValue)) Then
                comboIdiomas.SelectedValue = Language.GetCurrentLanguageCode()
                If String.IsNullOrEmpty(CStr(comboIdiomas.SelectedValue)) Then comboIdiomas.SelectedValue = Language.FollowSystemLanguageCode
            End If
            ' 选项文本随语言签名变化时重绑一次；正常重开不重绑。
            Dim themeSignature As String = Language.GetText("Theme_Auto") & "|" & Language.GetText("Theme_Light") & "|" & Language.GetText("Theme_Dark")
            If themeSignature <> themeOptionsSignature Then
                Dim ListaTemas As New Generic.Dictionary(Of String, String)
                ListaTemas(ConfiguracionUI.ThemeModeType.Auto.ToString) = Language.GetText("Theme_Auto")
                ListaTemas(ConfiguracionUI.ThemeModeType.Light.ToString) = Language.GetText("Theme_Light")
                ListaTemas(ConfiguracionUI.ThemeModeType.Dark.ToString) = Language.GetText("Theme_Dark")
                comboTheme.DataSource = New BindingSource(ListaTemas, Nothing)
                comboTheme.DisplayMember = "Value"
                comboTheme.ValueMember = "Key"
                themeOptionsSignature = themeSignature
            End If
            comboTheme.SelectedValue = Config.ConfigUI.Tema.ToString
            If String.IsNullOrEmpty(CStr(comboTheme.SelectedValue)) AndAlso comboTheme.Items.Count > 0 Then
                comboTheme.SelectedIndex = 0
            End If

            chkReintentarError.Checked = Config.ResetearErrores
            chkQuotaBreak.Checked = Config.QuotaBreakthroughMode
            txtPeriodoReintento.Text = Config.ResetearErroresPeriodoMinutos.ToString


            If Config.TamanoPaqueteKB > 0 Then
                txtTamanoPaquete.Text = Config.TamanoPaqueteKB.ToString
            End If
            If Config.TamanoBufferKB > 0 Then
                txtTamanoBuffer.Text = Config.TamanoBufferKB.ToString
            End If

            If Config.ConexionesPorFichero > 0 Then
                txtConFic.Text = Config.ConexionesPorFichero.ToString
            End If
            If Config.DescargasSimultaneas > 0 Then
                txtDescSimult.Text = Config.DescargasSimultaneas.ToString
            End If


            chkLimitarVelocidad.Checked = (Config.LimiteVelocidadKBs > 0)
            txtLimiteVelocidadKBs.Enabled = chkLimitarVelocidad.Checked
            ' 取消过的编辑也不能在复用重开时残留:未限速时明确清空文本框。
            txtLimiteVelocidadKBs.Text = If(Config.LimiteVelocidadKBs > 0, Utils.FormatSpeedLimit(Config.LimiteVelocidadKBs), String.Empty)

            chkProxy.Checked = Config.UsarProxy
            txtProxyIP.Text = Config.ProxyIP
            txtProxyPort.Text = Config.ProxyPort.ToString
            txtProxyName.Text = Config.ProxyUser
            txtProxyPassword.Text = Config.ProxyPassword
            If Config.ProxyPort = 0 Then txtProxyPort.Text = ""

            txtStreamingPassword.Text = Config.ServidorStreamingPassword
            chkStreamingServer.Checked = Config.ServidorStreamingActivo
            txtStreamingPort.Text = Config.ServidorStreamingPuerto.ToString
            If Config.ServidorStreamingPuerto = 0 Then txtStreamingPort.Text = ""

            chkServidorWeb.Checked = Config.ServidorWebActivo
            chkServidorWebLAN.Checked = Config.ServidorWebPermitirLAN
            txtServidorWebBindIP.Text = Config.ServidorWebBindIP
            txtServidorWebNombre.Text = Config.ServidorWebNombre
            txtServidorWebPassword.Text = Config.ServidorWebPassword
            txtServidorWebPort.Text = Config.ServidorWebPuerto.ToString
            txtServidorWebTemplate.Text = Config.ServidorWebRutaPlantilla
            txtServidorWebTimeout.Text = Config.ServidorWebTimeout.ToString
            If Config.ServidorWebPuerto = 0 Then txtServidorWebPort.Text = ""
            ' 与保存逻辑(0-99)保持同一边界:此前载入侧 >60 就清空,导致保存 61-99 后重开被静默改回 5
            If Config.ServidorWebTimeout < 0 Or Config.ServidorWebTimeout > 99 Then txtServidorWebTimeout.Text = ""

            comboPrioridad.Enabled = chkUnZip.Checked


            Dim keys As New System.Text.StringBuilder()
            If Config.ListaPreSharedKeys IsNot Nothing Then
                For Each key As Security.SecureString In Config.ListaPreSharedKeys
                    If key IsNot Nothing Then keys.AppendLine(Criptografia.ToInsecureString(key))
                Next
            End If
            txtKeyList.Text = keys.ToString()

            chkProxy_CheckedChanged(Nothing, Nothing)
            chkServidorWeb_CheckedChanged(Nothing, Nothing)
            chkServidorStreaming_CheckedChanged(Nothing, Nothing)
            chkReintentarError_CheckedChanged(Nothing, Nothing)

            ' 应用主题到设置窗体本身
            Try
                ThemeManager.ApplyTheme(Me, Config.ConfigUI.Tema)
            Catch ex As Exception
                Log.WriteError("Failed to apply theme to Configuration form: " & ex.ToString)
            End Try
            themeApplied = True
    End Sub

    Private Sub ConfigurationShown(sender As Object, e As EventArgs)
        ' 隐藏期间就构建好、且正好是当前页的懒建页面，在这里补一次布局。
        If settingsLayoutReady Then ForceSettingsPageLayout(TabControl1.SelectedTab)
        ' Show warnings only after the settings window has painted, with a real
        ' owner, instead of blocking Load behind an otherwise blank window.
        If Config IsNot Nothing AndAlso ((Config.ProxyPasswordNeedsReentry AndAlso Config.UsarProxy) OrElse
            (Config.ServidorStreamingPasswordNeedsReentry AndAlso Config.ServidorStreamingActivo) OrElse
            (Config.ServidorWebPasswordNeedsReentry AndAlso Config.ServidorWebActivo)) Then
            BeginInvoke(New MethodInvoker(AddressOf ShowCredentialWarning))
        End If
    End Sub

    Private Sub ShowCredentialWarning()
        If IsDisposed OrElse Disposing Then Return
        ' P0-4：DPAPI 口令换机/换账户恢复后解密失败，需用户重填。仅所用功能启用时弹窗，
        ' 否则只留日志（Configuracion 读盘时已记 Warning），避免打扰未用该功能的用户。
        Try
            Dim needReentry As New Generic.List(Of String)
            If Config.ProxyPasswordNeedsReentry AndAlso Config.UsarProxy Then needReentry.Add(Language.GetText("Config_ProxyPassword"))
            If Config.ServidorStreamingPasswordNeedsReentry AndAlso Config.ServidorStreamingActivo Then needReentry.Add(Language.GetText("Config_StreamingPassword"))
            If Config.ServidorWebPasswordNeedsReentry AndAlso Config.ServidorWebActivo Then needReentry.Add(Language.GetText("Config_WebPassword"))
            If needReentry.Count > 0 Then
                WorkspacePrompt.Ask(Me, Language.GetText("Config_PasswordReentryWarning") & vbCrLf & _
                    " * " & String.Join(vbCrLf & " * ", needReentry.ToArray()), _
                    Language.GetText("Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End If
        Catch ex As Exception
            Log.WriteError("Password re-entry prompt failed: " & ex.ToString)
        End Try

    End Sub

    Private Sub SettingsTabChanged(sender As Object, e As EventArgs)
        If settingsLayoutReady Then
            Dim page As TabPage = TabControl1.SelectedTab
            EnsureSettingsPage(page)
            ' 已构建但从未显示过的页(例如设置搜索提前建好的页)也要补一次布局。
            ForceSettingsPageLayout(page)
        End If
        If configurationLoaded Then EnsureElcAccounts()
    End Sub

    Private Sub EnsureElcControl()
        If ElcAccountControl IsNot Nothing Then
            ElcAccountControl.Config = Config
            Return
        End If
        ' 账号页的 DataGridView/表格控件是设置窗体里最重的一棵子树；
        ' 只有在第一次打开 ELC 页时才付出这部分构造和 JIT 成本。
        ElcAccountControl = New ELCAccountControl()
        ElcAccountControl.Config = Config
        ElcAccountControl.Dock = DockStyle.Fill
        TabPage5.Padding = New Padding(12)
        UiStyles.SetRole(TabPage5, UiStyles.Role.Surface)
        TabPage5.Controls.Add(ElcAccountControl)
    End Sub

    Private Sub EnsureElcAccounts()
        If elcAccountsLoaded OrElse Not configurationLoaded OrElse TabControl1.SelectedTab IsNot TabPage5 Then Return
        EnsureSettingsPage(TabPage5)
        EnsureElcControl()
        ElcAccountControl.CargarDatos()
        elcAccountsLoaded = True
    End Sub

    ''' <summary>
    ''' 复用同一个设置窗口时的重开准备：丢弃上一次打开留下的临时编辑，
    ''' 按当前 Config 重新填充全部字段，并把窗口状态复位到“一般”页。
    ''' 第一次打开时 configurationLoaded 仍为 False，真正的填充由 Load 事件完成。
    ''' </summary>
    Friend Sub PrepareForReopen()
        DialogResult = DialogResult.None
        StartupConfigurationSaved = False
        If Not configurationLoaded Then Return

        ' ELC 的编辑副本属于一次打开；关闭时已释放，这里再保证一次幂等清理。
        If ElcAccountControl IsNot Nothing Then ElcAccountControl.Cerrar()
        elcAccountsLoaded = False
        If TabControl1.TabPages.Count > 0 Then TabControl1.SelectedIndex = 0
        For Each page As TabPage In TabControl1.TabPages
            page.AutoScrollPosition = Point.Empty
        Next
        txtSearchConfig.Clear()
        chkShowPassword.Checked = False
        ' WinForms 的 Load 只在首次 ShowDialog 触发，复用重开不会重跑。
        ' 上次以"取消"关窗的编辑值仍留在控件里，必须按当前 Config 重填，
        ' 否则用户会看到已放弃的修改，再点保存就把它落盘。
        ReloadConfigurationValues()
        DialogResult = DialogResult.None
    End Sub

    Friend Sub SelectSection(section As SettingsDestination)
        Select Case section
            Case SettingsDestination.Subscriptions
                SelectSubscriptionPage()
            Case SettingsDestination.Streaming, SettingsDestination.ElcAccounts
                Dim page = If(section = SettingsDestination.Streaming, TabPage4, TabPage5)
                EnsureSettingsPage(page)
                TabControl1.SelectedTab = page
        End Select
    End Sub

    Friend Sub SelectSubscriptionPage()
        ' 窗口尚未 ShowDialog 时修改 SelectedTab 不会触发 SelectedIndexChanged；
        ' 必须先把订阅页懒建出来，否则首开就是一张空 TabPage（Load 也只在已建时填值）。
        EnsureSettingsPage(subscriptionPage)
        TabControl1.SelectedTab = subscriptionPage
    End Sub

    Private Sub Configuration_FormClosed(sender As Object, e As System.Windows.Forms.FormClosedEventArgs) Handles Me.FormClosed
        If elcAccountControl IsNot Nothing Then elcAccountControl.Cerrar()
    End Sub

    Private Sub Translate()
        Me.Text = Language.GetText("Configuration")
        Me.btnCancel.Text = Language.GetText("Cancel")
        Me.btnGuardar.Text = Language.GetText("Save")
        Me.GroupBox1.Text = Language.GetText("User data")
        Me.chkShowPassword.Text = Language.GetText("Show password")
        Me.Label3.Text = Language.GetText("Password") & ":"
        Me.Label24.Text = Language.GetText("Language") & ":"
        Me.Label25.Text = Language.GetText("Theme") & ":"
        Me.Label2.Text = Language.GetText("E-mail") & ":"
        Me.chkComenzarPlay.Text = Language.GetText("Start downloading when application starts")
        Me.chkApagarPC.Text = Language.GetText("Turn off computer when finished")
        Me.Label12.Text = Language.GetText("minutes")
        Me.Label19.Text = Language.GetText("minutes")
        Me.chkReintentarError.Text = Language.GetText("In case of error, retry the download each")
        Me.chkQuotaBreak.Text = Language.GetText("Quota breakthrough mode (legacy persistent retry)")
        Me.LinkLabel1.Text = Language.GetText("Important note about connections")
        Me.Label10.Text = Language.GetText("Number of parallel downloads") & ":"
        Me.Label9.Text = Language.GetText("Number of connections per file") & ":"
        Me.chkAnalisisPortapapeles.Text = Language.GetText("Capture links from clipboard")
        Me.chkUnZip.Text = Language.GetText("Automatic extraction") & ". " & Language.GetText("Priority") & ":"
        Me.chkCheckUpdates.Text = Language.GetText("Check for updates")
        Me.chkUpdateManualOnly.Text = Language.GetText("Manual check only")
        Me.chkCrearDirectorio.Text = Language.GetText("Create folder per package")
        Me.btnExaminar.Text = Language.GetText("Browse")
        Me.Label1.Text = Language.GetText("Download path") & ":"
        Me.GroupBox3.Text = Language.GetText("Advanced options")
        Me.Label11.Text = Language.GetText("Log level") & ":"
        Me.Label8.Text = Language.GetText("Note: for advanced users only. Dont touch anything if you arent sure")
        Me.Label6.Text = Language.GetText("Disk buffer size") & ":"
        Me.Label4.Text = Language.GetText("Package size") & ":"
        Me.Label14.Text = Language.GetText("Port") & ":"
        Me.Label16.Text = Language.GetText("Port") & ":"
        Me.Label13.Text = Language.GetText("Proxy address/IP") & ":"
        Me.chkProxy.Text = Language.GetText("Use proxy")
        Me.ConexionGroup.Text = Language.GetText("Connection")
        Me.chkLimitarVelocidad.Text = Language.GetText("Limit speed to")
        Me.GroupBox4.Text = Language.GetText("General options")
        Me.chkUltimaConfig.Text = Language.GetText("Save / use last used configuration")
        Me.chkStartWindows.Text = Language.GetText("Start with Windows")
        Me.chkMegaProtocol.Text = Language.GetText("MegaProtocol_SettingsLabel")
        Me.TabPage1.Text = Language.GetText("General")
        subscriptionPage.Text = Language.GetText("DriveSubscription_Title")
        Me.TabPage2.Text = Language.GetText("Advanced")
        Me.GroupBox5.Text = Language.GetText("Web server")
        Me.btnExaminarTemplate.Text = Language.GetText("Browse")
        Me.Label21.Text = Language.GetText("Template path") & ":"
        Me.Label20.Text = Language.GetText("Name (optional)") & ":"
        Me.Label18.Text = Language.GetText("Interrupt session") & ":"
        Me.Label17.Text = Language.GetText("Password") & ":"

        Me.chkServidorWeb.Text = Language.GetText("Use web server")
        Me.chkServidorWebLAN.Text = Language.GetText("Allow LAN access")
        Me.lblServidorWebBindIP.Text = Language.GetText("Bind IP (empty = all)") & ":"
        Me.GroupBox2.Text = Language.GetText("Proxy")
        Me.Label23.Text = Language.GetText("User (optional)") & ":"
        Me.Label22.Text = Language.GetText("Password (optional)") & ":"
        Me.TabPage3.Text = Language.GetText("Pre-Shared Keys")
        Me.TabPage4.Text = Language.GetText("Streaming")
        Me.TabPage5.Text = Language.GetText("ELC Accounts")
        Me.lblDesc.Text = Language.GetText("Pre-Shared Key Manager Description")
        Me.GroupBox.Text = Language.GetText("Pre-Shared Key list")


        Me.GroupBox6.Text = Language.GetText("Streaming configuration")
        Me.GroupBox7.Text = Language.GetText("Information")
        Me.lblStreamingPort.Text = Language.GetText("Port") & ":"
        Me.chkStreamingServer.Text = Language.GetText("Use streaming server")
        Me.GroupBox8.Text = Language.GetText("VLC Configuration")
        Me.Label26.Text = Language.GetText("VLC Path") & ":"
        Me.btnExaminarVLCPath.Text = Language.GetText("Browse")
        Me.linkDownloadVLC.Text = Language.GetText("Download VLC")
        Me.lblInfoStreaming.Text = Language.GetText("Streaming configuration text")
        Me.lblStreamingPassword.Text = Language.GetText("Password") & " (" & Language.GetText("optional") & "):"
    End Sub

    Private Sub btnExaminar_Click(sender As System.Object, e As System.EventArgs) Handles btnExaminar.Click

        Dim ExaminarDirectorio As New FolderBrowserDialog
        ExaminarDirectorio.Description = Language.GetText("Select directory")

        If ExaminarDirectorio.ShowDialog(Me) = Windows.Forms.DialogResult.OK Then
            txtRuta.Text = ExaminarDirectorio.SelectedPath
        End If

        ExaminarDirectorio.Dispose()
    End Sub


    Private Sub btnCancel_Click(sender As System.Object, e As System.EventArgs) Handles btnCancel.Click
        Me.Close()
    End Sub

    ''' <summary>保存失败回滚用快照：对话框在调用 GuardarXML 前会把 30+ 字段直接写进共享的
    ''' Config，一旦写盘失败必须整体还原，否则 5 秒后台存盘会把用户被告知"未保存"的
    ''' 修改静默落盘，而代理/限速/服务器等运行时动作并未应用。</summary>
    Private Class ConfigRollback
        Public Password As String
        Public VLCPath As String
        Public Usuario As String
        Public RutaDefecto As String
        Public ExtraerAutomaticamente As Boolean
        Public AnalizarPortapapeles As Boolean
        Public CrearDirectorioPaquete As Boolean
        Public ComenzarDescargando As Boolean
        Public TamanoBufferKB As Integer
        Public TamanoPaqueteKB As Integer
        Public ConexionesPorFichero As Integer
        Public DescargasSimultaneas As Integer
        Public ResetearErrores As Boolean
        Public QuotaBreakthroughMode As Boolean
        Public ApagarPC As Boolean
        Public CheckUpdates As Boolean
        Public UpdateManualOnly As Boolean
        Public UpdateCheckIntervalHours As Integer
        Public SubscriptionChecksPaused As Boolean
        Public NewSubscriptionCheckMinutes As Integer?
        Public NewSubscriptionAutoQueue As Boolean?
        Public MantenerUltimaConfiguracion As Boolean
        Public IniciarConWindows As Boolean
        Public ResetearErroresPeriodoMinutos As Integer
        Public UsarProxy As Boolean
        Public ProxyPassword As String
        Public ProxyPasswordNeedsReentry As Boolean
        Public ProxyUser As String
        Public ProxyPort As Integer
        Public ProxyIP As String
        Public LimiteVelocidadKBs As Integer
        Public ServidorStreamingActivo As Boolean
        Public ServidorStreamingPuerto As Integer
        Public ServidorStreamingPassword As String
        Public ServidorStreamingPasswordNeedsReentry As Boolean
        Public ServidorWebPasswordNeedsReentry As Boolean
        Public ServidorWebActivo As Boolean
        Public ServidorWebPermitirLAN As Boolean
        Public ServidorWebBindIP As String
        Public ServidorWebNombre As String
        Public ServidorWebPassword As String
        Public ServidorWebRutaPlantilla As String
        Public ServidorWebPuerto As Integer
        Public ServidorWebTimeout As Integer
        Public Idioma As String
        Public NivelLog As Log.LevelLogType
        Public PrioridadDescompresion As DescompresionPriority
        Public Tema As ConfiguracionUI.ThemeModeType
        Public Accent As String
        Public ListaPreSharedKeys As List(Of Security.SecureString)
        Public NoMostrarAvisoURI As Boolean
        Public ELCAccounts As List(Of Tuple(Of String, String, String, String, Boolean))
    End Class

    Private Shared Function SafeSecretText(value As Security.SecureString) As String
        If value Is Nothing Then Return String.Empty
        Try
            Return Criptografia.ToInsecureString(value)
        Catch
            Return String.Empty
        End Try
    End Function

    Private Shared Function CaptureConfigRollback(c As Configuracion) As ConfigRollback
        Dim elc As List(Of Tuple(Of String, String, String, String, Boolean)) = Nothing
        If c.ELCAccounts IsNot Nothing Then
            elc = New List(Of Tuple(Of String, String, String, String, Boolean))
            SyncLock ELCAccountHelper.ELCAccountsLock
                For Each a As ELCAccountHelper.Account In c.ELCAccounts
                    elc.Add(Tuple.Create(a.Alias, a.URL, SafeSecretText(a.User),
                                         SafeSecretText(a.Key), a.DefaultAccount))
                Next
            End SyncLock
        End If
        Dim oldPassword As String = ""
        Dim oldUsuario As String = ""
        Try
            oldPassword = c.Password
        Catch
        End Try
        Try
            oldUsuario = c.Usuario
        Catch
        End Try
        Dim oldTema As ConfiguracionUI.ThemeModeType = ConfiguracionUI.ThemeModeType.Light
        If c.ConfigUI IsNot Nothing Then oldTema = c.ConfigUI.Tema
        Return New ConfigRollback With {
            .Password = oldPassword, .VLCPath = c.VLCPath, .Usuario = oldUsuario, .RutaDefecto = c.RutaDefecto,
            .ExtraerAutomaticamente = c.ExtraerAutomaticamente, .AnalizarPortapapeles = c.AnalizarPortapapeles,
            .CrearDirectorioPaquete = c.CrearDirectorioPaquete, .ComenzarDescargando = c.ComenzarDescargando,
            .TamanoBufferKB = c.TamanoBufferKB, .TamanoPaqueteKB = c.TamanoPaqueteKB,
            .ConexionesPorFichero = c.ConexionesPorFichero, .DescargasSimultaneas = c.DescargasSimultaneas,
            .ResetearErrores = c.ResetearErrores, .QuotaBreakthroughMode = c.QuotaBreakthroughMode,
            .ApagarPC = c.ApagarPC, .CheckUpdates = c.CheckUpdates, .UpdateManualOnly = c.UpdateManualOnly,
            .UpdateCheckIntervalHours = c.UpdateCheckIntervalHours,
            .SubscriptionChecksPaused = c.SubscriptionChecksPaused,
            .NewSubscriptionCheckMinutes = c.NewSubscriptionCheckMinutes,
            .NewSubscriptionAutoQueue = c.NewSubscriptionAutoQueue,
            .MantenerUltimaConfiguracion = c.MantenerUltimaConfiguracion, .IniciarConWindows = c.IniciarConWindows,
            .ResetearErroresPeriodoMinutos = c.ResetearErroresPeriodoMinutos,
            .UsarProxy = c.UsarProxy, .ProxyPassword = c.ProxyPassword,
            .ProxyPasswordNeedsReentry = c.ProxyPasswordNeedsReentry, .ProxyUser = c.ProxyUser,
            .ProxyPort = c.ProxyPort, .ProxyIP = c.ProxyIP, .LimiteVelocidadKBs = c.LimiteVelocidadKBs,
            .ServidorStreamingActivo = c.ServidorStreamingActivo, .ServidorStreamingPuerto = c.ServidorStreamingPuerto,
            .ServidorStreamingPassword = c.ServidorStreamingPassword,
            .ServidorStreamingPasswordNeedsReentry = c.ServidorStreamingPasswordNeedsReentry,
            .ServidorWebPasswordNeedsReentry = c.ServidorWebPasswordNeedsReentry,
            .ServidorWebActivo = c.ServidorWebActivo, .ServidorWebPermitirLAN = c.ServidorWebPermitirLAN,
            .ServidorWebBindIP = c.ServidorWebBindIP, .ServidorWebNombre = c.ServidorWebNombre,
            .ServidorWebPassword = c.ServidorWebPassword, .ServidorWebRutaPlantilla = c.ServidorWebRutaPlantilla,
            .ServidorWebPuerto = c.ServidorWebPuerto, .ServidorWebTimeout = c.ServidorWebTimeout,
            .Idioma = c.Idioma, .NivelLog = c.NivelLog, .PrioridadDescompresion = c.PrioridadDescompresion,
            .Tema = oldTema, .Accent = c.ConfigUI?.Accent, .ListaPreSharedKeys = c.ListaPreSharedKeys,
            .NoMostrarAvisoURI = c.NoMostrarAvisoURI, .ELCAccounts = elc}
    End Function

    Private Shared Sub RestoreConfigAfterFailedSave(c As Configuracion, r As ConfigRollback)
        c.Password = r.Password
        c.VLCPath = r.VLCPath
        c.Usuario = r.Usuario
        c.RutaDefecto = r.RutaDefecto
        c.ExtraerAutomaticamente = r.ExtraerAutomaticamente
        c.AnalizarPortapapeles = r.AnalizarPortapapeles
        c.CrearDirectorioPaquete = r.CrearDirectorioPaquete
        c.ComenzarDescargando = r.ComenzarDescargando
        c.TamanoBufferKB = r.TamanoBufferKB
        c.TamanoPaqueteKB = r.TamanoPaqueteKB
        c.ConexionesPorFichero = r.ConexionesPorFichero
        c.DescargasSimultaneas = r.DescargasSimultaneas
        c.ResetearErrores = r.ResetearErrores
        c.QuotaBreakthroughMode = r.QuotaBreakthroughMode
        c.ApagarPC = r.ApagarPC
        c.CheckUpdates = r.CheckUpdates
        c.UpdateManualOnly = r.UpdateManualOnly
        c.UpdateCheckIntervalHours = r.UpdateCheckIntervalHours
        c.SubscriptionChecksPaused = r.SubscriptionChecksPaused
        c.NewSubscriptionCheckMinutes = r.NewSubscriptionCheckMinutes
        c.NewSubscriptionAutoQueue = r.NewSubscriptionAutoQueue
        c.MantenerUltimaConfiguracion = r.MantenerUltimaConfiguracion
        c.IniciarConWindows = r.IniciarConWindows
        c.ResetearErroresPeriodoMinutos = r.ResetearErroresPeriodoMinutos
        c.UsarProxy = r.UsarProxy
        c.ProxyPassword = r.ProxyPassword
        c.ProxyPasswordNeedsReentry = r.ProxyPasswordNeedsReentry
        c.ProxyUser = r.ProxyUser
        c.ProxyPort = r.ProxyPort
        c.ProxyIP = r.ProxyIP
        c.LimiteVelocidadKBs = r.LimiteVelocidadKBs
        c.ServidorStreamingActivo = r.ServidorStreamingActivo
        c.ServidorStreamingPuerto = r.ServidorStreamingPuerto
        c.ServidorStreamingPassword = r.ServidorStreamingPassword
        c.ServidorStreamingPasswordNeedsReentry = r.ServidorStreamingPasswordNeedsReentry
        c.ServidorWebPasswordNeedsReentry = r.ServidorWebPasswordNeedsReentry
        c.ServidorWebActivo = r.ServidorWebActivo
        c.ServidorWebPermitirLAN = r.ServidorWebPermitirLAN
        c.ServidorWebBindIP = r.ServidorWebBindIP
        c.ServidorWebNombre = r.ServidorWebNombre
        c.ServidorWebPassword = r.ServidorWebPassword
        c.ServidorWebRutaPlantilla = r.ServidorWebRutaPlantilla
        c.ServidorWebPuerto = r.ServidorWebPuerto
        c.ServidorWebTimeout = r.ServidorWebTimeout
        c.Idioma = r.Idioma
        c.NivelLog = r.NivelLog
        c.PrioridadDescompresion = r.PrioridadDescompresion
        If c.ConfigUI IsNot Nothing Then
            c.ConfigUI.Tema = r.Tema
            c.ConfigUI.Accent = r.Accent
        End If
        c.ListaPreSharedKeys = r.ListaPreSharedKeys
        c.NoMostrarAvisoURI = r.NoMostrarAvisoURI
        If r.ELCAccounts IsNot Nothing Then
            Dim list As New List(Of ELCAccountHelper.Account)
            For Each savedAccount In r.ELCAccounts
                Dim a As New ELCAccountHelper.Account
                a.Alias = savedAccount.Item1
                a.URL = savedAccount.Item2
                a.User = Criptografia.ToSecureString(savedAccount.Item3)
                a.Key = Criptografia.ToSecureString(savedAccount.Item4)
                a.DefaultAccount = savedAccount.Item5
                list.Add(a)
            Next
            SyncLock ELCAccountHelper.ELCAccountsLock
                If c.ELCAccounts IsNot Nothing Then
                    For Each oldAccount As ELCAccountHelper.Account In c.ELCAccounts
                        Try
                            oldAccount.User.Dispose()
                            oldAccount.Key.Dispose()
                        Catch
                        End Try
                    Next
                End If
                c.ELCAccounts = list
            End SyncLock
        End If
        Log.SetLogLevel = c.NivelLog
        DescompresionThrottle.DecompressionPriority = c.PrioridadDescompresion
    End Sub

    Private Sub btnGuardar_Click(sender As System.Object, e As System.EventArgs) Handles btnGuardar.Click

        ' Final review: while a data file is locked, GuardarXML(True) is rejected
        ' and this dialog stays open. Writing 30+ fields into Config before that
        ' rejection left an in-memory state that the recovery timer would silently
        ' roll back when the lock was released (and then persist). Refuse the edit
        ' up front: the user's values stay in the controls and can be saved again
        ' once recovery completes, with no silent loss.
        If Config.LoadTransientError Then
            WorkspacePrompt.Ask(Me, Language.GetText("Config_LockedByAnotherProcess"), _
                Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Exit Sub
        End If

        If String.IsNullOrEmpty(Config.Password) And txtPassword.Text = PASSWORDDEFECTO Then
            txtPassword.Text = ""
        End If

        If String.IsNullOrEmpty(txtRuta.Text) Then
            If WorkspacePrompt.Ask(Me, Language.GetText("Do you want to leave the default path empty?"), Language.GetText("Save"), MessageBoxButtons.YesNo) = DialogResult.No Then
                Exit Sub
            End If
        End If

        Dim TamanoPaquete As Integer = 0
        Dim TamanoBuffer As Integer = 0
        Integer.TryParse(txtTamanoPaquete.Text, TamanoPaquete)
        Integer.TryParse(txtTamanoBuffer.Text, TamanoBuffer)

        If TamanoPaquete <= 0 Or TamanoBuffer <= 0 Then
            FocusSetting(TabPage2, If(TamanoPaquete <= 0, txtTamanoPaquete, txtTamanoBuffer))
            WorkspacePrompt.Ask(Me, Language.GetText("Disk buffer or package size values are not correct"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        ElseIf TamanoPaquete >= TamanoBuffer Then
            FocusSetting(TabPage2, txtTamanoBuffer)
            WorkspacePrompt.Ask(Me, Language.GetText("Disk buffer size must be greater than package size"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If

        Dim DescSim As Integer = 0
        Dim ConFic As Integer = 0
        Integer.TryParse(txtDescSimult.Text, DescSim)
        Integer.TryParse(txtConFic.Text, ConFic)

        If DescSim <= 0 Or ConFic <= 0 OrElse CLng(DescSim) * ConFic > 100 Then
            FocusSetting(connectionPage, If(DescSim <= 0, txtDescSimult, txtConFic))
            WorkspacePrompt.Ask(Me, Language.GetText("Connection number values are incorrect or too high"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If

        Dim PeriodoReintentosError As Integer = 0
        Integer.TryParse(txtPeriodoReintento.Text, PeriodoReintentosError)

        If (PeriodoReintentosError < 1 Or PeriodoReintentosError > 999) Then
            If chkReintentarError.Checked Then
                FocusSetting(connectionPage, txtPeriodoReintento)
                WorkspacePrompt.Ask(Me, Language.GetText("Must specify the retry period, and this value must be between %A and %B").Replace("%A", "1").Replace("%B", "999"), _
                                Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                Exit Sub
            Else
                PeriodoReintentosError = 15
            End If
        End If

        Dim updateInterval As Integer
        If Not Integer.TryParse(txtUpdateCheckInterval.Text, updateInterval) OrElse updateInterval <= 0 Then
            If chkCheckUpdates.Checked AndAlso Not chkUpdateManualOnly.Checked Then
                FocusSetting(TabPage1, txtUpdateCheckInterval)
                WorkspacePrompt.Ask(Me, Language.GetText("Must specify the update check interval, and this value must be a positive number of hours."),
                                Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                txtUpdateCheckInterval.Focus()
                Exit Sub
            End If
            updateInterval = Config.UpdateCheckIntervalHours
        End If

        Dim ProxyPort As Integer = 0
        Integer.TryParse(txtProxyPort.Text, ProxyPort)

        Dim proxyHost As String = Conexion.NormalizeProxyHost(txtProxyIP.Text)
        If chkProxy.Checked AndAlso (ProxyPort < 1 OrElse ProxyPort > 65535 OrElse proxyHost Is Nothing) Then
            FocusSetting(connectionPage, If(proxyHost Is Nothing, txtProxyIP, txtProxyPort))
            WorkspacePrompt.Ask(Me, Language.GetText("Invalid proxy configuration"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If

        Dim LimiteVelocidad As Integer = 0
        If chkLimitarVelocidad.Checked AndAlso Not Utils.TryParseSpeedLimit(txtLimiteVelocidadKBs.Text, LimiteVelocidad) Then
            FocusSetting(connectionPage, txtLimiteVelocidadKBs)
            WorkspacePrompt.Ask(Me, Language.GetText("Invalid speed limit"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If

        Dim servidorWebPuerto As Integer = 0
        Integer.TryParse(txtServidorWebPort.Text, servidorWebPuerto)

        Dim servidorStreamingPuerto As Integer = 0
        Integer.TryParse(txtStreamingPort.Text, servidorStreamingPuerto)

        Dim servidorWebTimeout As Integer
        Dim validWebTimeout As Boolean = Integer.TryParse(txtServidorWebTimeout.Text, servidorWebTimeout) AndAlso
                                         servidorWebTimeout >= 0 AndAlso servidorWebTimeout <= 99

        If Not chkServidorWeb.Checked Then
            If servidorWebPuerto < 1024 Or servidorWebPuerto > 65535 Then
                servidorWebPuerto = 0
            End If
            If Not validWebTimeout Then servidorWebTimeout = 5
        ElseIf servidorWebPuerto < 1024 Or servidorWebPuerto > 65535 Or String.IsNullOrEmpty(txtServidorWebPort.Text) Then
            FocusSetting(TabPage2, txtServidorWebPort)
            WorkspacePrompt.Ask(Me, Language.GetText("Invalid server port"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        ElseIf Not validWebTimeout Then
            FocusSetting(TabPage2, txtServidorWebTimeout)
            WorkspacePrompt.Ask(Me, Language.GetText("The value for interrumpting the session must be between 0 and %A. A value of 0 means that session is not interrupted").Replace("%A", "99"), _
                            Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        ElseIf Not String.IsNullOrEmpty(txtServidorWebTemplate.Text) AndAlso Not IO.File.Exists(txtServidorWebTemplate.Text) Then
            FocusSetting(TabPage2, txtServidorWebTemplate)
            WorkspacePrompt.Ask(Me, Language.GetText("The template path is not valid"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        ElseIf Not String.IsNullOrEmpty(txtServidorWebPassword.Text) AndAlso txtServidorWebPassword.Text.Length < 8 Then
            FocusSetting(TabPage2, txtServidorWebPassword)
            WorkspacePrompt.Ask(Me, Language.GetText("The web server password must have at least %A characters").Replace("%A", "8"), _
                            Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        ElseIf chkServidorWebLAN.Checked AndAlso String.IsNullOrEmpty(txtServidorWebPassword.Text) Then
            FocusSetting(TabPage2, txtServidorWebPassword)
            WorkspacePrompt.Ask(Me, Language.GetText("A web server password is required to allow LAN access"), _
                            Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        ElseIf chkServidorWebLAN.Checked AndAlso Not String.IsNullOrEmpty(txtServidorWebBindIP.Text.Trim) Then
            Try
                System.Net.IPAddress.Parse(txtServidorWebBindIP.Text.Trim)
            Catch
                FocusSetting(TabPage2, txtServidorWebBindIP)
                WorkspacePrompt.Ask(Me, Language.GetText("Invalid IP address format"), _
                                Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                Exit Sub
            End Try
        End If

        If Not chkStreamingServer.Checked Then
            If servidorStreamingPuerto < 1024 Or servidorStreamingPuerto > 65535 Then
                servidorStreamingPuerto = 0
            End If
        ElseIf servidorStreamingPuerto < 1024 Or servidorStreamingPuerto > 65535 Or String.IsNullOrEmpty(txtStreamingPort.Text) Then
            FocusSetting(TabPage4, txtStreamingPort)
            WorkspacePrompt.Ask(Me, Language.GetText("Invalid server port"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If


        If chkServidorWeb.Checked And chkStreamingServer.Checked And servidorWebPuerto = servidorStreamingPuerto Then
            FocusSetting(TabPage4, txtStreamingPort)
            WorkspacePrompt.Ask(Me, Language.GetText("Web server and streaming server ports must be different"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If


        ' 保存失败时要把已写入共享 Config 的全部字段还原（快照必须在任何字段赋值前取）。
        Dim rollback As ConfigRollback = CaptureConfigRollback(Config)
        Dim previousNoMostrarAvisoURI As Boolean = Config.NoMostrarAvisoURI
        Dim AvisoReiniciarAppParaIdioma As Boolean = False
        Try
        If txtPassword.Text <> PASSWORDDEFECTO Then
            Config.Password = txtPassword.Text
        End If

        Dim vlcPath As String = txtVLCPath.Text.Trim()
        If Not String.IsNullOrEmpty(vlcPath) Then
            If System.IO.File.Exists(vlcPath) AndAlso vlcPath.ToLowerInvariant().EndsWith(".exe") Then
                vlcPath = System.IO.Path.GetDirectoryName(vlcPath)
            ElseIf Not System.IO.Directory.Exists(vlcPath) Then
                RestoreConfigAfterFailedSave(Config, rollback)
                FocusSetting(TabPage4, txtVLCPath)
                WorkspacePrompt.Ask(Me, Language.GetText("VLC path is not valid"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                Exit Sub
            End If
        End If
        Config.VLCPath = vlcPath
        Config.Usuario = txtUsuario.Text
        Config.RutaDefecto = txtRuta.Text
        Config.ExtraerAutomaticamente = chkUnZip.Checked
        Config.AnalizarPortapapeles = chkAnalisisPortapapeles.Checked
        Config.CrearDirectorioPaquete = chkCrearDirectorio.Checked
        Config.ComenzarDescargando = chkComenzarPlay.Checked
        Config.TamanoBufferKB = TamanoBuffer
        Config.TamanoPaqueteKB = TamanoPaquete
        Config.ConexionesPorFichero = ConFic
        Config.DescargasSimultaneas = DescSim
        Config.ResetearErrores = chkReintentarError.Checked
        Config.QuotaBreakthroughMode = chkQuotaBreak.Checked
        Config.ApagarPC = chkApagarPC.Checked
        Config.CheckUpdates = chkCheckUpdates.Checked
        Config.UpdateManualOnly = chkUpdateManualOnly.Checked
        Config.UpdateCheckIntervalHours = updateInterval
        If settingsPagesBuilt.Contains(subscriptionPage) Then SaveSubscriptionSettings()
        Config.MantenerUltimaConfiguracion = chkUltimaConfig.Checked
        Config.IniciarConWindows = chkStartWindows.Checked
        ' F5:注册表才是"是否已注册"的真值,NoMostrarAvisoURI 只是"不要再问"。
        ' 保存前快照旧值:GuardXML 失败时回滚;成功后按注册表实际结果回算
        ' (见下方注册表操作块),不能拿勾选框反推——勾选但注册失败时把失败写成
        ' "不再提示"会让启动弹窗永远不再出现。
        Config.ResetearErroresPeriodoMinutos = PeriodoReintentosError
        Config.UsarProxy = chkProxy.Checked
        Config.ProxyPassword = txtProxyPassword.Text
        Config.ProxyPasswordNeedsReentry = False
        Config.ProxyUser = txtProxyName.Text
        Config.ProxyPort = ProxyPort
        Config.ProxyIP = If(proxyHost, "")
        Config.LimiteVelocidadKBs = LimiteVelocidad

        Config.ServidorStreamingActivo = chkStreamingServer.Checked
        Config.ServidorStreamingPuerto = servidorStreamingPuerto
        Config.ServidorStreamingPassword = txtStreamingPassword.Text
        Config.ServidorStreamingPasswordNeedsReentry = False


        Config.ServidorWebActivo = chkServidorWeb.Checked
        Config.ServidorWebPermitirLAN = chkServidorWebLAN.Checked
        Config.ServidorWebBindIP = txtServidorWebBindIP.Text.Trim
        Config.ServidorWebNombre = txtServidorWebNombre.Text
        Config.ServidorWebPassword = txtServidorWebPassword.Text
        Config.ServidorWebPasswordNeedsReentry = False
        Config.ServidorWebPuerto = servidorWebPuerto
        Config.ServidorWebRutaPlantilla = txtServidorWebTemplate.Text
        Config.ServidorWebTimeout = servidorWebTimeout
        If ElcAccountControl IsNot Nothing Then ElcAccountControl.SaveToConfig(Config)

        If CStr(comboIdiomas.SelectedValue) = Language.FollowSystemLanguageCode OrElse Language.IsValidLanguageCode(CStr(comboIdiomas.SelectedValue)) Then
            AvisoReiniciarAppParaIdioma = Config.Idioma <> CStr(comboIdiomas.SelectedValue)
            Config.Idioma = CStr(comboIdiomas.SelectedValue)
        End If


        ' P2-9:Enum.IsDefined(type, value) 在 value 为 Nothing 时抛 ArgumentNullException
        ' (实测:"Value cannot be null. (Parameter 'value')")。ComboBox.SelectedValue 在
        ' "当前值无法与列表项匹配"时返回 Nothing —— 例如存量 Configuration.xml 里的
        ' PrioridadDescompresion="VeryLow",而本下拉只有 Normal/Low,绑定失败后
        ' SelectedIndex=-1、SelectedValue=Nothing。
        ' 此处异常会一路冒出 btnGuardar_Click(该 Sub 无整体 Try/Catch),而
        ' ApplicationEvents.UnhandledException 设了 ExitApplication=False → 进程不崩,
        ' 但 Config.GuardarXML(True) 被跳过 → 用户刚改的全部配置静默丢失且无任何提示。
        ' 故:先判空,再判是否已定义。三处(comboLog/comboPrioridad/comboTheme)同样处理。
        Dim selLog As String = CStr(comboLog.SelectedValue)
        If Not String.IsNullOrEmpty(selLog) AndAlso [Enum].IsDefined(GetType(Log.LevelLogType), selLog) Then
            Config.NivelLog = CType([Enum].Parse(GetType(Log.LevelLogType), CType(comboLog.SelectedItem, KeyValuePair(Of String, String)).Key), Log.LevelLogType)
            Log.SetLogLevel = Config.NivelLog
        End If

        Dim selPrioridad As String = CStr(comboPrioridad.SelectedValue)
        If Not String.IsNullOrEmpty(selPrioridad) AndAlso [Enum].IsDefined(GetType(DescompresionPriority), selPrioridad) Then
            Config.PrioridadDescompresion = CType([Enum].Parse(GetType(DescompresionPriority), CType(comboPrioridad.SelectedItem, KeyValuePair(Of String, String)).Key), DescompresionPriority)
            DescompresionThrottle.DecompressionPriority = Config.PrioridadDescompresion
        End If

        If appearanceAccent IsNot Nothing AndAlso appearanceAccent.SelectedIndex >= 0 Then Config.ConfigUI.Accent = accents(appearanceAccent.SelectedIndex)
        Dim selTema As String = CStr(comboTheme.SelectedValue)
        If Not String.IsNullOrEmpty(selTema) AndAlso [Enum].IsDefined(GetType(ConfiguracionUI.ThemeModeType), selTema) Then
            Config.ConfigUI.Tema = CType([Enum].Parse(GetType(ConfiguracionUI.ThemeModeType), selTema), ConfiguracionUI.ThemeModeType)
        End If

        Dim ListaSharedKeys As New List(Of Security.SecureString)
        Dim ListadoSharedKeysStr As String = Me.txtKeyList.Text
        If Not String.IsNullOrEmpty(ListadoSharedKeysStr) Then
            For Each Key As String In ListadoSharedKeysStr.Split(New String() {Environment.NewLine}, StringSplitOptions.None)
                If Not String.IsNullOrEmpty(Key) Then
                    ListaSharedKeys.Add(Criptografia.ToSecureString(Key))
                End If
            Next
        End If
        Config.ListaPreSharedKeys = ListaSharedKeys

        Catch ex As Exception
            RestoreConfigAfterFailedSave(Config, rollback)
            Log.WriteError("Configuration save failed before it could be persisted: " & Log.SafeException(ex))
            WorkspacePrompt.Ask(Me, Language.GetText("Configuration could not be saved. Check disk space and permissions.") & _
                vbNewLine & " * " & ex.Message, Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End Try

        Config.GuardarXML(True)
        If Config.ErrorConfig <> Configuracion.ErrorConfigClass.SinErrores Then
            ' 保存失败:把共享 Config 整体还原到对话框打开前的状态，避免内存里的半成品
            ' 被后续周期保存(5s 磁盘 worker)静默落盘、而代理/限速/服务器等运行时动作
            ' 又没生效。控件值保留在窗体内,用户可直接重试保存（重试会重新覆盖全部字段）。
            RestoreConfigAfterFailedSave(Config, rollback)
            If Config.ErrorConfig = Configuracion.ErrorConfigClass.Fichero_Bloqueado Then
                ' B1: 真因是文件被其它进程占用,不是磁盘空间/权限不足。
                WorkspacePrompt.Ask(Me, Language.GetText("Config_LockedByAnotherProcess"), _
                    Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Else
                WorkspacePrompt.Ask(Me, Language.GetText("Configuration could not be saved. Check disk space and permissions.") & _
                    vbNewLine & " * " & Config.ErrorConfig.ToString(), _
                    Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            End If
            ' B1: 保存失败时不能让 StartupConfigurationSaved 保持 False ——
            ' CompleteStartup 会据此 _ForzarCierre 直接退出程序。降级状态下
            ' 配置会在占用解除后由主窗体计时器自动恢复,向导到此结束即可。
            If Config.LoadTransientError Then
                StartupConfigurationSaved = True
                Me.Close()
            End If
            Exit Sub
        End If

        ' F5:mega:// 协议只在用户显式勾选/取消时写注册表;随后按注册表实际结果
        ' 回算"是否不再询问"并补一次落盘:
        '  - 已注册(或勾选且注册已落地)→ 不再询问;
        '  - 用户刚取消勾选且已成功移除 → 不再询问;
        '  - 未注册但已勾选且注册失败 → 仍询问,下次启动再问,不把失败写成沉默。
        ' 关键:未触碰复选框(Checked 与载入初值一致)时绝不改写 NoMostrarAvisoURI ——
        ' 否则启动弹窗里选的"否/Skip"会因为随后任何一次保存设置(含首次向导)被永久变成"不再提示"。
        Dim avisoMegaProtocolo As String = ""
        If chkMegaProtocol.Checked <> initialMegaProtocolRegistered Then
            If chkMegaProtocol.Checked Then
                If Not MegaURIProtocol.IsRegisteredForCurrentExe() Then
                    Dim megaProtocolError As Exception = MegaURIProtocol.RegisterUrlProtocol()
                    If megaProtocolError IsNot Nothing Then
                        Log.WriteWarning("mega:// protocol registration failed: " & Log.SafeException(megaProtocolError))
                        avisoMegaProtocolo = vbNewLine & vbNewLine & Language.GetText("MegaProtocol_RegisterFailed")
                    End If
                End If
            Else
                If MegaURIProtocol.IsRegisteredForCurrentExe() Then
                    Dim megaProtocolError As Exception = MegaURIProtocol.UnregisterUrlProtocol()
                    If megaProtocolError IsNot Nothing Then
                        Log.WriteWarning("mega:// protocol removal failed: " & Log.SafeException(megaProtocolError))
                        avisoMegaProtocolo = vbNewLine & vbNewLine & Language.GetText("MegaProtocol_UnregisterFailed")
                    End If
                End If
            End If

            Dim resolvedNoMostrarAvisoURI As Boolean = MegaURIProtocol.ResolveNoMostrarAfterSave(
                MegaURIProtocol.IsRegisteredForCurrentExe(), chkMegaProtocol.Checked)
            If resolvedNoMostrarAvisoURI <> Config.NoMostrarAvisoURI Then
                Config.NoMostrarAvisoURI = resolvedNoMostrarAvisoURI
                Config.GuardarXML(True)
                If Config.ErrorConfig <> Configuracion.ErrorConfigClass.SinErrores Then
                    ' 第二次落盘失败:恢复快照并提示。下次启动会按磁盘上的旧值再问一次;
                    ' 本次会话内控件保持勾选原样,用户可重开设置重试。
                    Config.NoMostrarAvisoURI = previousNoMostrarAvisoURI
                    Log.WriteWarning("mega:// prompt preference could not be persisted: " & Config.ErrorConfig.ToString())
                    avisoMegaProtocolo &= vbNewLine & vbNewLine & Language.GetText("Configuration could not be saved. Check disk space and permissions.")
                End If
            End If
        End If

        Conexion.SetProxy(Config)
        MegaQuotaManager.SetBreakthroughMode(Config.QuotaBreakthroughMode)
        Configuracion.RegisterInStartup(Config.IniciarConWindows)

        ' ③:同 Configuracion,全局限速 KB→B。
        ThrottledStreamController.GetController.SetMaxGlobalSpeed(CLng(Config.LimiteVelocidadKBs) * 1024L)

        Main.Config = Config
        Main.NecesitaCambiarUsuarioYPassword = False

        ' 主题变更后立即刷新主窗体(无需重启)
        Try
            If MainForm IsNot Nothing Then
                MainForm.ApplyCurrentTheme()
            Else
                Main.ApplyCurrentTheme()
            End If
        Catch ex As Exception
            Log.WriteError("Failed to re-apply theme after config save: " & ex.ToString)
        End Try

        ' Reiniciamos el servidor
        Dim avisoServidorWeb As String = ""
        If Not RequiereConfiguracion Then
            ServidorWebController.StopWebServer()
            Dim strErrServidorWeb As String = ServidorWebController.StartWebServer(Main, Me.Config)
            If Not String.IsNullOrEmpty(strErrServidorWeb) Then
                ' 设置此时已存盘,不能 Exit Sub:那会跳过"保存成功"提示与关窗,
                ' 让用户以为设置没保存、反复重填。把服务器错误并入最终提示。
                avisoServidorWeb = vbNewLine & vbNewLine & Language.GetText("Error starting web server") & ": " & strErrServidorWeb
            End If
        End If

        Dim avisos As String = ""
        If AvisoReiniciarAppParaIdioma Then
            avisos &= vbNewLine & " * " & Language.GetText("You have to restart the application for the language change to take effect")
        End If

        If Not String.IsNullOrEmpty(avisos) Then
            avisos = vbNewLine & vbNewLine & Language.GetText("Please take into consideration the following") & ": " & avisos
        End If

        Dim iconoAviso As MessageBoxIcon = If(String.IsNullOrEmpty(avisoServidorWeb) AndAlso String.IsNullOrEmpty(avisoMegaProtocolo), MessageBoxIcon.Information, MessageBoxIcon.Warning)
        WorkspacePrompt.Ask(Me, Language.GetText("Data saved successfully") & avisos & avisoServidorWeb & avisoMegaProtocolo, Language.GetText("Save"), MessageBoxButtons.OK, iconoAviso)


        StartupConfigurationSaved = True
        Me.Close()

    End Sub

    Private t As ToolTip
    Private Function MsgMaxConexiones() As String
        Return Language.GetText("Number of connection explanation")
    End Function


    Private Sub LinkLabel1_MouseHover(sender As Object, e As System.EventArgs) Handles LinkLabel1.MouseHover
        If t Is Nothing Then t = New ToolTip ' 复用同一实例,避免每次悬停泄漏一个 ToolTip
        ThemeManager.ApplyThemeToToolTip(t)
        t.SetToolTip(LinkLabel1, MsgMaxConexiones)
    End Sub

    Private Sub LinkLabel1_MouseLeave(sender As Object, e As System.EventArgs) Handles LinkLabel1.MouseLeave
        If t IsNot Nothing Then t.Hide(LinkLabel1)
    End Sub

    Private Sub LinkLabel1_Click(sender As Object, e As System.EventArgs) Handles LinkLabel1.Click
        WorkspacePrompt.Ask(Me, MsgMaxConexiones, Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub


    Private Sub chkShowPassword_CheckedChanged(sender As System.Object, e As System.EventArgs) Handles chkShowPassword.CheckedChanged
        txtPassword.UseSystemPasswordChar = Not chkShowPassword.Checked
    End Sub

    Private Sub chkProxy_CheckedChanged(sender As System.Object, e As System.EventArgs) Handles chkProxy.CheckedChanged
        txtProxyIP.Enabled = chkProxy.Checked
        txtProxyPort.Enabled = chkProxy.Checked
        txtProxyName.Enabled = chkProxy.Checked
        txtProxyPassword.Enabled = chkProxy.Checked
    End Sub

    Private Sub chkServidorWeb_CheckedChanged(sender As System.Object, e As System.EventArgs) Handles chkServidorWeb.CheckedChanged
        txtServidorWebNombre.Enabled = chkServidorWeb.Checked
        txtServidorWebPassword.Enabled = chkServidorWeb.Checked
        txtServidorWebPort.Enabled = chkServidorWeb.Checked
        txtServidorWebTemplate.Enabled = chkServidorWeb.Checked
        txtServidorWebTimeout.Enabled = chkServidorWeb.Checked
        btnExaminarTemplate.Enabled = chkServidorWeb.Checked
        chkServidorWebLAN.Enabled = chkServidorWeb.Checked
        ActualizarEstadoBindIP()
    End Sub

    Private Sub chkServidorWebLAN_CheckedChanged(sender As System.Object, e As System.EventArgs) Handles chkServidorWebLAN.CheckedChanged
        ActualizarEstadoBindIP()
    End Sub

    Private Sub ActualizarEstadoBindIP()
        txtServidorWebBindIP.Enabled = chkServidorWeb.Checked AndAlso chkServidorWebLAN.Checked
    End Sub

    Private Sub chkServidorStreaming_CheckedChanged(sender As System.Object, e As System.EventArgs) Handles chkStreamingServer.CheckedChanged
        txtStreamingPort.Enabled = chkStreamingServer.Checked
        txtStreamingPassword.Enabled = chkStreamingServer.Checked
    End Sub

    Private Function MsgApagarPC() As String
        Return Language.GetText("Turn off PC explanation")
    End Function


    Private Sub linkApagarPC_MouseHover(sender As Object, e As System.EventArgs) Handles linkApagarPC.MouseHover
        If t Is Nothing Then t = New ToolTip ' 复用同一实例,避免每次悬停泄漏一个 ToolTip
        ThemeManager.ApplyThemeToToolTip(t)
        t.SetToolTip(linkApagarPC, MsgApagarPC)
    End Sub

    Private Sub linkApagarPC_MouseLeave(sender As Object, e As System.EventArgs) Handles linkApagarPC.MouseLeave
        If t IsNot Nothing Then t.Hide(linkApagarPC)
    End Sub

    Private Sub linkApagarPC_Click(sender As Object, e As System.EventArgs) Handles linkApagarPC.Click
        WorkspacePrompt.Ask(Me, MsgApagarPC, Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

    Private Sub chkLimitarVelocidad_CheckedChanged(sender As System.Object, e As System.EventArgs) Handles chkLimitarVelocidad.CheckedChanged
        txtLimiteVelocidadKBs.Enabled = chkLimitarVelocidad.Checked
    End Sub

    Private Sub chkUnZip_CheckedChanged(sender As System.Object, e As System.EventArgs) Handles chkUnZip.CheckedChanged
        comboPrioridad.Enabled = chkUnZip.Checked
    End Sub




    Private Function MsgUltConfig() As String
        Return Language.GetText("Save and use last conf explanation")
    End Function

    Private Sub linkUltConfig_MouseHover(sender As Object, e As System.EventArgs) Handles linkUltConfig.MouseHover
        If t Is Nothing Then t = New ToolTip ' 复用同一实例,避免每次悬停泄漏一个 ToolTip
        ThemeManager.ApplyThemeToToolTip(t)
        t.SetToolTip(linkUltConfig, MsgUltConfig)
    End Sub

    Private Sub linkUltConfig_MouseLeave(sender As Object, e As System.EventArgs) Handles linkUltConfig.MouseLeave
        If t IsNot Nothing Then t.Hide(linkUltConfig)
    End Sub

    Private Sub linkUltConfig_Click(sender As Object, e As System.EventArgs) Handles linkUltConfig.Click
        WorkspacePrompt.Ask(Me, MsgUltConfig, Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

    Private Sub btnExaminarTemplate_Click(sender As System.Object, e As System.EventArgs) Handles btnExaminarTemplate.Click
        Dim Examinar As New OpenFileDialog
        Examinar.CheckFileExists = True
        Examinar.DefaultExt = "xml"
        Examinar.Filter = Language.GetText("Templates") & " (*.xml)|*.xml"
        Examinar.Multiselect = False

        If Examinar.ShowDialog(Me) = Windows.Forms.DialogResult.OK Then
            txtServidorWebTemplate.Text = Examinar.FileName
        End If

        Examinar.Dispose()
    End Sub

    Private Sub txtServidorWebTemplate_DragDrop(sender As Object, e As System.Windows.Forms.DragEventArgs) Handles txtServidorWebTemplate.DragDrop
        Dim ficheros() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
        For Each Fichero As String In ficheros
            If Fichero.ToUpper.EndsWith(".XML") Then
                txtServidorWebTemplate.Text = Fichero
            End If
        Next
    End Sub

    Private Sub txtServidorWebTemplate_DragEnter(sender As Object, e As System.Windows.Forms.DragEventArgs) Handles txtServidorWebTemplate.DragEnter
        If e.Data.GetDataPresent(DataFormats.FileDrop) Then
            Dim ficheros() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
            For Each Fichero As String In ficheros
                If Fichero.ToUpper.EndsWith(".XML") Then
                    e.Effect = DragDropEffects.Copy
                End If
            Next
        End If
    End Sub

    Private Sub HelpButtonPressed() Handles Me.HelpButtonClicked
        Main.FAQ_Click(Nothing, Nothing)
    End Sub

    Private Sub linkDownloadVLC_LinkClicked(sender As System.Object, e As System.Windows.Forms.LinkLabelLinkClickedEventArgs) Handles linkDownloadVLC.LinkClicked
        System.Diagnostics.Process.Start("http://www.videolan.org/vlc/")
    End Sub

    Private Sub btnExaminarVLCPath_Click(sender As System.Object, e As System.EventArgs) Handles btnExaminarVLCPath.Click

        Dim ExaminarDirectorio As New FolderBrowserDialog
        ExaminarDirectorio.Description = Language.GetText("Select directory")

        If ExaminarDirectorio.ShowDialog(Me) = Windows.Forms.DialogResult.OK Then
            txtVLCPath.Text = ExaminarDirectorio.SelectedPath
        End If

        ExaminarDirectorio.Dispose()
    End Sub

    Private Sub chkReintentarError_CheckedChanged(sender As Object, e As EventArgs) Handles chkReintentarError.CheckedChanged
        txtPeriodoReintento.Enabled = chkReintentarError.Checked
    End Sub

End Class
