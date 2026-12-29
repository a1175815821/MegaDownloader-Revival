Imports System.Windows.Forms.Integration
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports Scope = MegaDownloader.DownloadEstadoFilter.NavScope

Partial Public Class Main
    Private desktop As WorkspaceUi
    Private desktopHost As ElementHost
    Private transfers As TransferProjection
    Private taskList As WC.ListBox
    Private desktopSearch As WC.TextBox
    Private desktopSearchTimer As System.Windows.Forms.Timer
    Private layoutSwitch As ToolStripMenuItem
    Private desktopMode As WorkspaceMode
    Private desktopRows As List(Of TransferRow)
    Private desktopScopeVersion As Long = -1
    Private desktopSearchVersion As Long = -1
    Private bindingRows As Boolean
    Private selectFirstTransfer As Boolean
    Private detailsOpen As Boolean = True
    Private narrowDetails As Boolean
    Private desktopLayoutKey As (Width As Integer, Height As Integer, Slim As Boolean, Compact As Boolean, Details As Boolean, Mode As WorkspaceMode)
    Private bannerCommand As Action
    Private savedDesktopSelection As List(Of IDescarga)
    Private currentMenu As WorkspaceMenu
    Private narrowRailOpen As Boolean
    Private ReadOnly samples As New Queue(Of KeyValuePair(Of Double, Double))()
    Private ReadOnly plotClock As Stopwatch = Stopwatch.StartNew()

    Private Enum WorkspaceMode
        Transfers
        Collections
        Inbox
    End Enum

    Friend ReadOnly Property ModernDesktop As Boolean
        Get
            Return desktop IsNot Nothing
        End Get
    End Property

    Private Shared Function ClassicRequested() As Boolean
        Return Environment.GetCommandLineArgs().Any(Function(arg) String.Equals(arg, "--classic", StringComparison.OrdinalIgnoreCase))
    End Function

    Private Sub ChooseDesktop()
        If Config Is Nothing OrElse Config.ConfigUI Is Nothing OrElse ClassicRequested() OrElse Config.ConfigUI.ClassicDesktop Then Return
        EnableWorkspace(False)
    End Sub

    Private Sub InstallLayoutSwitch(options As ToolStripMenuItem)
        layoutSwitch = New ToolStripMenuItem(Language.GetText("Studio_Modern")) With {.Name = "ModernDesktopCommand"}
        AddHandler layoutSwitch.Click, Sub() EnableWorkspace(True)
        options.DropDownItems.Add(layoutSwitch)
    End Sub

    Private Sub EnableWorkspace(persist As Boolean)
        If desktop IsNot Nothing OrElse Cerrando OrElse Config Is Nothing Then Return
        Try
            desktop = New WorkspaceUi("Desktop", Config.ConfigUI)
            transfers = New TransferProjection(desktop) With {.Compact = Config.ConfigUI.CompactTransfers}
            taskList = desktop.Find(Of WC.ListBox)("QueueList")
            desktopSearch = desktop.Find(Of WC.TextBox)("Search")
            desktopSearchTimer = New System.Windows.Forms.Timer(Me.components) With {.Interval = 170}
            AddHandler desktopSearchTimer.Tick, Sub() ApplyDesktopSearch()
            desktopHost = New ElementHost With {.Name = "RevivalWorkspace", .Child = desktop.Root, .Bounds = ClientRectangle,
                .Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right Or AnchorStyles.Bottom, .TabIndex = 0}
            WireDesktop()
            InitializeInbox()
            SuspendLayout()
            Try
                Controls.Add(desktopHost)
                SetClassicVisibility(False)
                desktopHost.BringToFront()
                desktopHost.Bounds = ClientRectangle
            Finally
                ResumeLayout(True)
            End Try
            UpdateWorkspaceTheme()
            Navigate(WorkspaceMode.Transfers)
            If persist Then
                ClampMainWindowToWorkingArea(Screen.FromControl(Me).WorkingArea)
                Config.ConfigUI.ClassicDesktop = False
                SaveWorkspacePreferences()
            End If
            LogStartupStage("WPF workspace ready")
        Catch ex As Exception
            Log.WriteWarning("WPF workspace could not start: " & Log.SafeException(ex))
            DisableWorkspace(False)
            If persist Then MessageBox.Show(Me, Language.GetText("Studio_ClassicFallback"), "MegaDownloader", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
    End Sub

    Private Sub SetClassicVisibility(visible As Boolean)
        For Each control As Control In New Control() {MainMenuStrip, StatusStrip1, navPanel, workbenchHeader, ListaDescargas}
            If control IsNot Nothing Then control.Visible = visible
        Next
        If Not visible Then
            If detailPanel IsNot Nothing Then detailPanel.Visible = False
            If workbenchEmpty IsNot Nothing Then workbenchEmpty.Visible = False
        End If
    End Sub

    Private Sub DisableWorkspace(persist As Boolean)
        EndFocus()
        ClearReview()
        CloseInbox()
        desktop = Nothing
        If desktopSearchTimer IsNot Nothing Then desktopSearchTimer.Dispose()
        desktopSearchTimer = Nothing
        If currentMenu IsNot Nothing Then currentMenu.Dispose()
        currentMenu = Nothing
        If desktopHost IsNot Nothing Then
            Controls.Remove(desktopHost)
            desktopHost.Child = Nothing
            desktopHost.Dispose()
        End If
        desktopHost = Nothing
        desktopRows = Nothing
        desktopSearch = Nothing
        taskList = Nothing
        transfers = Nothing
        savedDesktopSelection = Nothing
        segmentFile = Nothing
        desktopLayoutKey = Nothing
        samples.Clear()
        If Cerrando OrElse IsDisposed Then Return
        SetClassicVisibility(True)
        If persist Then
            ClampMainWindowToWorkingArea(Screen.FromControl(Me).WorkingArea)
            Config.ConfigUI.ClassicDesktop = True
            SaveWorkspacePreferences()
        End If
        LayoutDownloadArea()
        RefreshListaDescargas(True)
        UpdateQuotaUI()
        RefreshFailureBanner()
        ListaDescargas.Focus()
    End Sub

    Private Sub SaveWorkspacePreferences()
        If Config Is Nothing OrElse Config.LoadTransientError OrElse Config.LoadForbiddenError OrElse Not Config.CondicionesAceptadas Then Return
        Config.GuardarXML(False)
    End Sub

    Private Sub WireDesktop()
        Dim view = desktop
        view.Click("AddButton", Sub() AgregarLink())
        view.Click("EmptyAdd", Sub() AgregarLink())
        view.Click("SettingsButton", Sub() OpenSettings(Me))
        view.Click("AccountButton", Sub() OpenMegaAccount(Me, EventArgs.Empty))
        view.Click("DriveButton", Sub() OpenMegaDrive(Me, EventArgs.Empty))
        view.Click("SubscriptionsButton", Sub() OpenDriveSubscriptions(Me, EventArgs.Empty))
        view.Click("ScheduleButton", Sub() OpenDownloadSchedule(Me, EventArgs.Empty))
        view.Click("CollectionsButton", Sub() Navigate(WorkspaceMode.Collections))
        view.Click("InboxButton", Sub() Navigate(WorkspaceMode.Inbox))
        WireCollection(view)
        AddHandler view.Find(Of WC.Grid)("Plot").SizeChanged, Sub() DrawPlot()
        view.Click("PrevCollection", Sub() CycleCollection(-1))
        view.Click("NextCollection", Sub() CycleCollection(1))
        For i As Integer = 0 To 4
            Dim scopeValue = CType(i, Scope)
            view.Click("Scope" & i.ToString(), Sub() Navigate(WorkspaceMode.Transfers, scopeValue))
        Next
        view.Click("RunButton", Sub()
                                     If EstadoAplicacion = TipoEstadoAplicacion.Descargando Then PauseDownload() Else StartDownload()
                                     RefreshWorkspace(False)
                                 End Sub)
        view.Click("StopButton", Sub()
                                      StopDownload()
                                      RefreshWorkspace(False)
                                  End Sub)
        view.Click("BannerAction", Sub() bannerCommand?.Invoke())
        view.Click("MenuButton", AddressOf ToggleRail)
        view.Click("ToolsButton", AddressOf OpenDesktopMenu)
        view.Click("QueueTools", AddressOf OpenQueueTools)
        view.Click("SortButton", AddressOf OpenDesktopSort)
        view.Click("ThemeButton", Sub() SetDesktopTheme(If(WorkspaceUi.Dark(Config.ConfigUI), ConfiguracionUI.ThemeModeType.Light, ConfiguracionUI.ThemeModeType.Dark)))
        view.Click("DetailButton", AddressOf ToggleDesktopDetails)
        view.Click("HideDetail", AddressOf ToggleDesktopDetails)
        view.Click("DirectoryButton", Sub() AbrirEnCarpetaToolStripMenuItem_Click(Me, EventArgs.Empty))
        view.Click("FocusButton", AddressOf ToggleDesktopFocus)
        view.Click("TaskAction", AddressOf SelectedTransferAction)
        view.Click("TaskMore", Sub() ShowTransferMenu(DesktopPoint(view.Button("TaskMore"))))
        view.Click("ClearSearch", Sub()
                                      desktopSearch.Clear()
                                      desktopSearch.Focus()
                                  End Sub)
        view.Click("DensityButton", Sub()
                                         Config.ConfigUI.CompactTransfers = Not Config.ConfigUI.CompactTransfers
                                         LayoutDesktop()
                                         SaveWorkspacePreferences()
                                     End Sub)
        view.Click("ExpandAll", Sub()
                                     Dim expand = transfers.Groups.Any(Function(group) Not transfers.IsExpanded(group))
                                     For Each group In transfers.Groups
                                         transfers.Expand(group, expand)
                                     Next
                                     RefreshWorkspace(True)
                                 End Sub)
        AddHandler desktopSearch.TextChanged, Sub()
                                                 desktopSearchTimer.Stop()
                                                 desktopSearchTimer.Start()
                                                 view.Display("Placeholder", desktopSearch.Text.Length = 0)
                                                 view.Display("ClearSearch", desktopSearch.Text.Length > 0)
                                             End Sub
        AddHandler view.Root.SizeChanged, Sub() LayoutDesktop()
        AddHandler view.Root.PreviewKeyDown, AddressOf DesktopKeyDown
        AddHandler taskList.SelectionChanged, Sub()
                                                 If bindingRows OrElse desktop Is Nothing Then Return
                                                 UpdateDesktopDetails()
                                             End Sub
        AddHandler taskList.MouseDoubleClick, AddressOf TransferDoubleClick
        AddHandler taskList.PreviewMouseRightButtonDown, AddressOf TransferRightMouseDown
        AddHandler taskList.PreviewMouseRightButtonUp, AddressOf TransferRightClick
        taskList.AddHandler(WC.Primitives.ButtonBase.ClickEvent, New W.RoutedEventHandler(AddressOf ToggleDesktopGroup))
        AddHandler taskList.PreviewMouseLeftButtonDown, AddressOf TransferMouseDown
        AddHandler taskList.PreviewMouseMove, AddressOf TransferMouseMove
        AddHandler view.Root.PreviewDragOver, AddressOf DesktopDragOver
        AddHandler view.Root.PreviewDrop, AddressOf DesktopDrop
        view.Label("VersionLabel", "Revival   " & InternalConfiguration.ObtenerValueFromInternalConfig("VERSION_MEGADOWNLOADER"))
    End Sub

    Private Sub ApplyDesktopSearch()
        If desktop Is Nothing Then Return
        desktopSearchTimer.Stop()
        If desktopMode = WorkspaceMode.Inbox Then
            RefreshInbox()
            Return
        End If
        transfers.Query = desktopSearch.Text.Trim()
        transfers.CollapsedMatches.Clear()
        RefreshWorkspace(True)
    End Sub

    Private Shared ReadOnly scopeKeys As String() = {"Nav_All", "Nav_Downloading", "Nav_Waiting", "Nav_Failed", "Nav_Completed"}

    Private Sub Navigate(mode As WorkspaceMode, Optional filter As Scope = Scope.All)
        If desktop Is Nothing Then Return
        Dim selected = TryCast(taskList.SelectedItem, TransferRow)
        If mode <> desktopMode Then
            ClearReview()
            desktopSearch.Clear()
        End If
        selectFirstTransfer = mode <> desktopMode OrElse transfers.Filter <> filter OrElse desktopRows Is Nothing
        desktopMode = mode
        desktopSearchTimer.Stop()
        narrowDetails = False
        transfers.Filter = filter
        transfers.Query = desktopSearch.Text.Trim()
        transfers.CollapsedMatches.Clear()
        transfers.Collection = If(mode = WorkspaceMode.Collections, If(selected?.Group, queueViewRoots.FirstOrDefault()), Nothing)
        Dim inboxOpen = mode = WorkspaceMode.Inbox
        Dim groups = mode = WorkspaceMode.Collections
        desktop.Display("Transfers", Not inboxOpen)
        desktop.Display("Dashboard", Not inboxOpen)
        desktop.Display("Inbox", inboxOpen)
        desktop.Display("Chart", Not groups OrElse transfers.Collection Is Nothing)
        desktop.Display("CollectionHero", groups AndAlso transfers.Collection IsNot Nothing)
        desktop.Display("ExpandAll", Not groups)
        For Each name As String In {"DetailButton", "DensityButton", "QueueTools"}
            desktop.Display(name, Not inboxOpen)
        Next
        For i As Integer = 0 To 4
            desktop.Button("Scope" & i.ToString()).SetResourceReference(W.FrameworkElement.StyleProperty, If(mode = WorkspaceMode.Transfers AndAlso CInt(filter) = i, "ActiveNav", "Nav"))
        Next
        desktop.Button("InboxButton").SetResourceReference(W.FrameworkElement.StyleProperty, If(inboxOpen, "ActiveNav", "Nav"))
        desktop.Button("CollectionsButton").SetResourceReference(W.FrameworkElement.StyleProperty, If(groups, "ActiveNav", "Nav"))
        desktop.Label("Headline", Language.GetText(If(inboxOpen, "Studio_Inbox", If(groups, "Studio_Collections", If(filter = Scope.All, "Studio_Transfers", scopeKeys(CInt(filter)))))))
        desktop.Label("Placeholder", Language.GetText(If(inboxOpen, "Preflight_Search", "UI_Search")))
        If inboxOpen Then RefreshInbox()
        LayoutDesktop()
        RefreshWorkspace(True)
        desktop.Fade(If(inboxOpen, "Inbox", "Transfers"))
    End Sub

    Private Sub CycleCollection(stepBy As Integer)
        If queueViewRoots.Length = 0 Then Return
        ClearReview()
        Dim index = Array.IndexOf(queueViewRoots, transfers.Collection)
        transfers.Collection = queueViewRoots((index + stepBy + queueViewRoots.Length) Mod queueViewRoots.Length)
        selectFirstTransfer = True
        desktopSearch.Clear()
        ApplyDesktopSearch()
        desktop.Fade("CollectionHero")
    End Sub

    Private Sub ToggleDesktopDetails()
        If desktop.Root.ActualWidth < 990 Then
            narrowDetails = Not narrowDetails
        Else
            detailsOpen = Not detailsOpen
        End If
        LayoutDesktop()
        UpdateDesktopDetails()
        desktop.Fade("Detail")
    End Sub

    Friend Shared Function RecommendedBounds(area As Rectangle, scale As Double) As Rectangle
        Dim targetWidth = Math.Min(CInt(1360 * scale), CInt(Math.Floor(area.Width * 0.92)))
        Dim targetHeight = Math.Min(CInt(800 * scale), CInt(Math.Floor(area.Height * 0.92)))
        Return New Rectangle(area.Left + (area.Width - targetWidth) \ 2, area.Top + (area.Height - targetHeight) \ 2, targetWidth, targetHeight)
    End Function

    Private Sub RestoreMainBounds(recommended As Boolean)
        Dim area = Screen.FromControl(Me).WorkingArea
        Dim target = RecommendedBounds(area, GetUiScale())
        Dim saved = Config.ConfigUI
        If Not recommended AndAlso saved.AnchoVentanaPrincipal > 0 AndAlso saved.AltoVentanaPrincipal > 0 Then
            target.Size = New Size(Math.Min(area.Width, saved.AnchoVentanaPrincipal), Math.Min(area.Height, saved.AltoVentanaPrincipal))
        End If
        If recommended Then WindowState = FormWindowState.Normal
        MinimumSize = Size.Empty
        StartPosition = FormStartPosition.Manual
        Bounds = target
        ClampMainWindowToWorkingArea(area)
        Location = New Point(area.Left + (area.Width - Width) \ 2, area.Top + (area.Height - Height) \ 2)
    End Sub

    Private Sub ToggleRail()
        If desktop.Root.ActualWidth < 890 Then
            narrowRailOpen = Not narrowRailOpen
        Else
            Config.ConfigUI.RailCollapsed = Not Config.ConfigUI.RailCollapsed
            SaveWorkspacePreferences()
        End If
        LayoutDesktop()
    End Sub

    Private Sub LayoutDesktop()
        If desktop Is Nothing Then Return
        Dim width = If(desktop.Root.ActualWidth > 0, desktop.Root.ActualWidth, CDbl(ClientSize.Width))
        Dim height = If(desktop.Root.ActualHeight > 0, desktop.Root.ActualHeight, CDbl(ClientSize.Height))
        Dim wide = width >= 990
        Dim slim = If(width < 890, Not narrowRailOpen, Config.ConfigUI.RailCollapsed)
        Dim tight = height < 655 OrElse width < 780
        Dim compact = Config.ConfigUI.CompactTransfers OrElse height < 535
        Dim showDetails = If(wide, detailsOpen, narrowDetails) AndAlso taskList.SelectedItems.Count > 0
        Dim layoutKey = (CInt(width), CInt(height), slim, compact, showDetails, desktopMode)
        If layoutKey.Equals(desktopLayoutKey) Then Return
        desktopLayoutKey = layoutKey
        transfers.Compact = compact

        ' Budget all ten destinations together, including both section dividers. Navigation
        ' never competes with the queue for the mouse wheel, even on a scaled display.
        Dim railWidth = If(slim, 64, If(width >= 890, 196, 166))
        Dim shortRail = height < 560
        Dim headings = height >= 580 AndAlso Not slim
        Dim inset = If(slim, 10, 12)
        Dim vInset = If(shortRail, 6, 14)
        Dim buttonHeight = If(shortRail, 32, 38)
        Dim buttonGap = If(shortRail, 5, 15)
        Dim dividerSpace = If(shortRail, 4, 12)
        Dim available = height - 82 - vInset * 2 - buttonHeight - buttonGap - 4 * dividerSpace - 2 - If(headings, 56, 0)
        Dim rowHeight = Math.Max(19, Math.Min(38, Math.Floor(available / 10) - 2))
        desktop.Find(Of WC.Border)("Rail").Width = railWidth
        desktop.Find(Of WC.DockPanel)("RailContent").Margin = New W.Thickness(inset, vInset, inset, vInset)
        desktop.Button("AddButton").Height = buttonHeight
        desktop.Button("AddButton").Margin = New W.Thickness(2, 0, 2, buttonGap)
        For Each divider In {"RailDivider", "ScheduleDivider"}
            desktop.Find(Of WC.Border)(divider).Margin = New W.Thickness(9, dividerSpace, 9, dividerSpace)
        Next
        desktop.Display("TransfersHeading", headings)
        desktop.Display("LibraryHeading", headings)
        desktop.Root.Resources("NavText") = If(slim, W.Visibility.Collapsed, W.Visibility.Visible)
        desktop.Root.Resources("NavHeight") = CDbl(rowHeight)
        desktop.Root.Resources("NavGap") = New W.Thickness(0, 0, If(slim, 0, 11), 0)
        desktop.Root.Resources("NavPad") = New W.Thickness(If(slim, 12, 10), 0, If(slim, 0, 10), 0)
        desktop.Display("Detail", showDetails)
        desktop.Display("VersionLabel", width >= 800)
        desktop.Display("AccountTitle", width >= 740)
        desktop.Display("ToolsLabel", width >= 790)
        desktop.Display("Subhead", width >= 1060)
        desktop.Display("EmptyLogo", height >= 585)
        desktop.Display("InboxHelp", height >= 514 OrElse Not String.IsNullOrEmpty(inboxMessage))
        desktop.Display("ResourcesText", width >= 820)
        Dim bodyWidth = width - railWidth - If(tight, 20, 40)
        desktop.Find(Of WC.Grid)("SearchBox").Width = Math.Min(250, Math.Max(112, bodyWidth * 0.26))
        desktop.Find(Of WC.TextBlock)("Headline").FontSize = If(tight, 18, 22)
        desktop.Find(Of WC.DockPanel)("Tools").Margin = New W.Thickness(0, 0, 0, If(tight, 7, 13))
        desktop.Find(Of WC.Grid)("Dashboard").Margin = New W.Thickness(0, 0, 0, If(tight, 8, 14))
        desktop.Find(Of WC.Border)("Chart").Height = If(tight, 73, 103)
        desktop.Find(Of WC.Border)("Chart").Padding = If(tight, New W.Thickness(13, 6, 10, 6), New W.Thickness(20, 11, 14, 11))
        desktop.Find(Of WC.StackPanel)("SpeedColumn").Width = If(tight, 135, 168)
        desktop.Find(Of WC.TextBlock)("Rate").FontSize = If(tight, 20, 25)
        desktop.Display("ActiveCount", Not tight)
        desktop.Display("Plot", bodyWidth >= 480)
        desktop.Display("Overall", bodyWidth >= 765)
        desktop.Display("EtaColumn", bodyWidth >= 970)
        desktop.Display("RunText", bodyWidth >= 525)
        desktop.Button("RunButton").ToolTip = desktop.Find(Of WC.TextBlock)("RunText").Text
        desktop.Find(Of WC.Border)("CollectionHero").Height = If(height < 575, 90, 126)
        desktop.Display("CollectionIndex", height >= 575)
        desktop.Display("CompareLabel", bodyWidth >= 620)
        desktop.Display("GapLabel", bodyWidth >= 790)
        Dim detailWidth = If(bodyWidth < 900, 236, 280)
        desktop.Find(Of WC.Border)("Detail").Width = detailWidth
        Dim queueWidth = bodyWidth - If(showDetails, detailWidth + 14, 0)
        desktop.Find(Of WC.Grid)("Body").Margin = If(tight, New W.Thickness(10, 6, 10, 6), New W.Thickness(20, 15, 20, 14))
        desktop.Root.Resources("RowHeight") = If(compact, 42.0, If(height < 655, 59.0, If(height < 705, 65.0, 73.0)))
        desktop.Root.Resources("DetailSpacing") = New W.Thickness(0, 0, 0, If(tight, 4, 8))
        desktop.Find(Of WC.TextBlock)("DetailName").Margin = If(tight, New W.Thickness(0, 1, 0, 4), New W.Thickness(0, 5, 0, 8))
        desktop.Find(Of WC.ProgressBar)("DetailProgress").Margin = If(tight, New W.Thickness(0, 5, 0, 6), New W.Thickness(0, 7, 0, 11))
        desktop.Root.Resources("StatusWidth") = New W.GridLength(If(queueWidth < 665, 90.0, 117.0))
        desktop.Root.Resources("RateWidth") = New W.GridLength(If(queueWidth < 510, 0.0, 89.0))
        desktop.Root.Resources("GlyphWidth") = If(compact, 25.0, 37.0)
        desktop.Root.Resources("GlyphSize") = If(compact, 14.0, 18.0)
        desktop.Root.Resources("MeterVisibility") = If(compact, W.Visibility.Collapsed, W.Visibility.Visible)
        desktop.Root.Resources("MetaVisibility") = If(compact, W.Visibility.Collapsed, W.Visibility.Visible)
        desktop.Icon("DensityGlyph", If(compact, "Grid", "List"))
        desktop.Button("DensityButton").ToolTip = Language.GetText(If(compact, "Studio_Cards", "Studio_Compact"))
        desktop.Button("DetailButton").ToolTip = Language.GetText(If(showDetails, "UI_HideDetails", "UI_ShowDetails"))
        desktop.Button("DetailButton").IsEnabled = taskList.SelectedItems.Count > 0
        RefreshVisibleRows()
    End Sub

    Private Sub SetDesktopTheme(mode As ConfiguracionUI.ThemeModeType)
        Config.ConfigUI.Tema = mode
        ApplyCurrentTheme()
        SaveWorkspacePreferences()
    End Sub

    Private Sub UpdateWorkspaceTheme()
        If desktop Is Nothing Then Return
        desktop.SyncTheme(Config.ConfigUI)
        For Each window In Application.OpenForms.OfType(Of Form)().ToArray()
            If window.InvokeRequired Then Continue For
            Dim page = WorkspaceDialog.Attached(window)
            If page IsNot Nothing AndAlso page.Options Is Config.ConfigUI Then ThemeManager.ApplyTheme(window, Config.ConfigUI.Tema)
        Next
        desktop.Icon("ThemeGlyph", If(WorkspaceUi.Dark(Config.ConfigUI), "Sun", "Moon"))
        RefreshVisibleRows()
        If desktopMode = WorkspaceMode.Inbox Then RefreshInbox()
        UpdateDesktopDetails()
    End Sub
End Class
