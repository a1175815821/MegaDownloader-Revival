Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms.Integration
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WI = System.Windows.Input
Imports Op = MegaDownloader.PreflightSelection.SelectionOperation
Imports SortField = MegaDownloader.PreflightQuery.SortField
Imports PreviewNode = MegaDownloader.PreflightTree.Node

Partial Public NotInheritable Class BatchPreflightView
    Private browser As WorkspaceUi
    Friend Property UseComparisonFolder As Action(Of String)
    Private fileList As WC.ListBox
    Private ReadOnly query As New PreflightQuery()
    Private history As PreflightUndo
    Private browserModel As PreflightSelection
    Private comparison As LocalComparison
    Private scan As CancellationTokenSource
    Private browserMenu As WorkspaceMenu
    Private invalidLimits As Boolean
    Private adjustingFilters As Boolean
    Private narrow As Boolean
    Private hidePath As Boolean
    Private visibleEligible As Integer
    Private visibleSelected As Integer
    Private previewVersion As Integer
    Private previewEnabled As Boolean
    Private ReadOnly kindLabels As New Dictionary(Of String, String)()
    Private ReadOnly matchLabels As New Dictionary(Of LocalComparison.Match, String)()
    Private Shared ReadOnly filterNames As String() = {"Search", "Minimum", "Maximum", "Extensions", "Exclude"}
    Private Shared ReadOnly headerKeys As String() = {"", "Name", "Size", "MegaDrive_FileType", "Detail_Path", "Status"}
    Private Shared ReadOnly categoryNames As String() = {"", "Video", "Audio", "Images", "Archives", "Documents", "Other"}

    Private Shared Function CategoryKey(name As String) As String
        If name = "Images" Then Return "MegaDrive_Images"
        Return "Preflight_" & If(name.Length = 0, "All", name)
    End Function

    Friend Sub EnableBrowser(options As ConfiguracionUI)
        If browser IsNot Nothing OrElse disposeRequested Then Return
        Dim host As ElementHost = Nothing
        Dim original As Control = Controls(0)
        Try
            browser = New WorkspaceUi("Preflight", options)
            fileList = browser.Find(Of WC.ListBox)("Files")
            host = New ElementHost With {.Name = "PreflightBrowser", .Dock = DockStyle.Fill, .Child = browser.Root, .TabIndex = 0}
            For Each name As String In categoryNames
                kindLabels(name) = Language.GetText(CategoryKey(name))
            Next
            For Each state As LocalComparison.Match In [Enum].GetValues(GetType(LocalComparison.Match))
                matchLabels(state) = Language.GetText(LocalComparison.LabelKey(state))
            Next
            WireBrowser()
            WireThumbnails()
            SyncBrowser()
            original.Visible = False
            Controls.Add(host)
            host.BringToFront()
            If selection IsNot Nothing Then BindRows()
        Catch ex As Exception
            Log.WriteWarning("Preflight browser unavailable: " & Log.SafeException(ex))
            browser = Nothing
            fileList = Nothing
            If host IsNot Nothing Then host.Dispose()
            original.Visible = True
        End Try
    End Sub

    Friend Sub SyncBrowserTheme(options As ConfiguracionUI)
        If browser Is Nothing OrElse disposeRequested Then Return
        browser.SyncTheme(options)
        RefreshVisibleItems()
    End Sub

    Private reviewOptionsChanged As Action(Of Boolean, Boolean, Boolean)

    Friend Sub SetReviewOptions(identity As String, makeFolder As Boolean, start As Boolean, unpack As Boolean,
                                changed As Action(Of Boolean, Boolean, Boolean))
        If browser Is Nothing Then Return
        reviewOptionsChanged = changed
        browser.Label("DownloadIdentity", identity)
        browser.Find(Of WC.CheckBox)("MakeFolder").IsChecked = makeFolder
        browser.Find(Of WC.CheckBox)("StartAfterAdd").IsChecked = start
        browser.Find(Of WC.CheckBox)("ExtractAfterAdd").IsChecked = unpack
        browser.Display("ReviewOptions", True)
        FitBrowser()
    End Sub

    Private Sub WireBrowser()
        Dim options = browser.Find(Of WC.WrapPanel)("ReviewOptions")
        AddHandler options.SizeChanged, Sub() FitBrowser()
        options.AddHandler(WC.Primitives.ButtonBase.ClickEvent, New W.RoutedEventHandler(
            Sub(sender, e)
                If Not SelectionLocked Then reviewOptionsChanged?.Invoke(IsOn("MakeFolder"), IsOn("StartAfterAdd"), IsOn("ExtractAfterAdd"))
            End Sub))
        For Each name As String In filterNames
            AddHandler browser.Find(Of WC.TextBox)(name).TextChanged, AddressOf FilterChanged
        Next
        For Each name As String In {"SelectedOnly", "ReadyOnly", "Differences"}
            AddHandler browser.Find(Of WC.CheckBox)(name).Click, Sub() FlushFilters(True)
        Next
        For Each field In {SortField.Name, SortField.Kind, SortField.Size, SortField.Status, SortField.Location}
            Dim target = field
            browser.Click("By" & target.ToString(), Sub() SortPreview(target))
        Next
        browser.Click("FilterToggle", Sub() browser.Display("Advanced", Not Shown("Advanced")))
        browser.Click("Reset", AddressOf ResetFilters)
        browser.Click("Category", AddressOf ShowCategories)
        browser.Click("Layout", Sub()
                                    query.Flat = Not query.Flat
                                    FlushFilters(True)
                                End Sub)
        browser.Click("Only", Sub() ChangeSelection(Op.SelectAll, onlyResults:=True))
        browser.Click("Undo", AddressOf UndoSelection)
        browser.Click("Compare", AddressOf PickComparison)
        browser.Click("ClearComparison", AddressOf ClearComparison)
        browser.Click("MissingOnly", AddressOf ChooseMissing)
        browser.Click("UseFolder", AddressOf ApplyComparisonFolder)
        browser.Click("Menu", Sub() ShowActions(False))
        browser.Click("Subscribe", Sub() ManageSelectedSubscription(Me, EventArgs.Empty))
        browser.Click("Stop", Sub()
                                  If scan Is Nothing Then
                                      StopInspection()
                                  Else
                                      scan.Cancel()
                                      SyncBrowser()
                                  End If
                              End Sub)
        browser.Click("Back", Sub() RaiseEvent BackRequested(Me, EventArgs.Empty))
        browser.Click("Dismiss", Sub() RaiseEvent CancelRequested(Me, EventArgs.Empty))
        browser.Click("Retry", Sub() BeginInspection(True))
        browser.Click("Confirm", Sub() ConfirmSelection(Me, EventArgs.Empty))
        AddHandler browser.Find(Of WC.CheckBox)("SelectResults").Click,
            Sub() ChangeSelection(If(visibleEligible = visibleSelected, Op.Clear, Op.SelectAll))
        AddHandler browser.Root.PreviewKeyDown, AddressOf BrowserKeyDown
        AddHandler browser.Root.PreviewDragOver, AddressOf CompareDragOver
        AddHandler browser.Root.PreviewDrop, AddressOf CompareDrop
        AddHandler browser.Root.SizeChanged, Sub() FitBrowser()
        AddHandler fileList.SizeChanged, Sub() FitBrowser()
        AddHandler fileList.SelectionChanged, Sub()
                                                  If binding OrElse disposeRequested Then Return
                                                  UpdateSubscriptionAction()
                                                  UpdatePreview()
                                              End Sub
        AddHandler fileList.PreviewMouseRightButtonDown, Sub(sender, e)
                                                             Dim row = WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(e.OriginalSource)
                                                             If row Is Nothing OrElse SelectionLocked Then Return
                                                             If Not row.IsSelected Then fileList.SelectedItem = row.DataContext
                                                             e.Handled = True
                                                             ShowActions(True)
                                                         End Sub
        AddHandler fileList.MouseDoubleClick, Sub(sender, e)
                                                  If WorkspaceUi.FindAncestor(Of WC.Primitives.ButtonBase)(e.OriginalSource) IsNot Nothing Then Return
                                                  Dim row = WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(e.OriginalSource)
                                                  If row IsNot Nothing Then TogglePreview(DirectCast(row.DataContext, BrowserRow).Node)
                                              End Sub
        fileList.AddHandler(WC.Primitives.ButtonBase.ClickEvent, New W.RoutedEventHandler(AddressOf BrowserRowClick))
    End Sub

    Private Function Shown(name As String) As Boolean
        Return browser.Find(Of W.FrameworkElement)(name).Visibility = W.Visibility.Visible
    End Function

    Private Function IsOn(name As String) As Boolean
        Return browser.Find(Of WC.CheckBox)(name).IsChecked.GetValueOrDefault()
    End Function

    Private Function FilterValue(name As String) As String
        Return browser.Find(Of WC.TextBox)(name).Text.Trim()
    End Function

    Private Sub FilterChanged(sender As Object, e As WC.TextChangedEventArgs)
        If adjustingFilters OrElse disposeRequested Then Return
        filterTimer.Stop()
        browser.Display("SearchHint", FilterValue("Search").Length = 0)
        filterTimer.Start()
    End Sub

    Private Sub FlushFilters(Optional force As Boolean = False)
        If SelectionLocked OrElse (Not force AndAlso Not filterTimer.Enabled) Then Return
        filterTimer.Stop()
        BindRows()
    End Sub

    Private Sub ResetFilters()
        adjustingFilters = True
        Try
            For Each name As String In filterNames
                browser.Find(Of WC.TextBox)(name).Clear()
            Next
            For Each name As String In {"SelectedOnly", "ReadyOnly", "Differences"}
                browser.Find(Of WC.CheckBox)(name).IsChecked = False
            Next
            query.Category = ""
        Finally
            adjustingFilters = False
        End Try
        FlushFilters(True)
    End Sub

    Private Sub SortPreview(field As SortField)
        If SelectionLocked Then Return
        If field <> query.Sort Then
            query.Sort = field
            query.Descending = field = SortField.Size
        ElseIf query.Descending = (field = SortField.Size) Then
            query.Descending = Not query.Descending
        Else
            query.Sort = SortField.Original
            query.Descending = False
        End If
        FlushFilters(True)
    End Sub

    Private Sub ProjectBrowser(preserve As Boolean)
        If browserModel IsNot selection Then
            browserModel = selection
            history = New PreflightUndo(selection)
            comparison = Nothing
            browser.Find(Of WC.CheckBox)("Differences").IsChecked = False
        End If
        query.Text = FilterValue("Search")
        query.ReadyOnly = IsOn("ReadyOnly")
        query.SelectedOnly = IsOn("SelectedOnly")
        query.DifferencesOnly = comparison IsNot Nothing AndAlso IsOn("Differences")
        invalidLimits = Not query.SetLimits(FilterValue("Minimum"), FilterValue("Maximum"), FilterValue("Extensions"), FilterValue("Exclude"))
        browser.Display("InvalidLimits", invalidLimits)
        browser.Display("SearchHint", query.Text.Length = 0)
        browser.Display("Reset", query.IsFiltered OrElse invalidLimits)
        browser.Button("FilterToggle").SetResourceReference(WC.Button.ForegroundProperty, If(filterNames.Skip(1).Any(Function(n) FilterValue(n).Length > 0), "Accent", "Ink"))
        browser.Button("Category").Content = kindLabels(query.Category) & "  ▾"
        browser.Label("LayoutLabel", Language.GetText(If(query.Flat, "Studio_Tree", "Studio_Flat")))
        browser.Icon("LayoutGlyph", If(query.Flat, "Tree", "List"))
        For i = 1 To headerKeys.Length - 1
            Dim field = CType(i, SortField)
            Dim header = browser.Button("By" & field.ToString())
            header.Content = Language.GetText(headerKeys(i)) & If(query.Sort = field, If(query.Descending, "  ↓", "  ↑"), "")
            header.SetResourceReference(WC.Button.ForegroundProperty, If(query.Sort = field, "Accent", "Muted"))
            header.ToolTip = header.Content
        Next
        query.Project(selection, comparison)
        If invalidLimits Then selection.Visible.Clear()
        Dim rows = tree.Project(query, preserve, comparison)
        BindBrowserRows(rows, preserve)
        UpdateSummary()
    End Sub

    Private Sub BindBrowserRows(nodes As List(Of PreviewNode), preserve As Boolean)
        Dim selected As New HashSet(Of PreviewNode)(HighlightedNodes())
        Dim scroll = WorkspaceUi.ChildVisual(Of WC.ScrollViewer)(fileList)
        Dim offset = If(preserve AndAlso scroll IsNot Nothing, scroll.VerticalOffset, 0)
        Dim result As New List(Of BrowserRow)(nodes.Count)
        Dim highlights As New List(Of BrowserRow)()
        If selected.Count = 0 AndAlso tree.InitialPublicFolder IsNot Nothing Then selected.Add(tree.InitialPublicFolder)
        For Each node In nodes
            Dim projected As New BrowserRow(Me, node)
            result.Add(projected)
            If selected.Contains(node) Then highlights.Add(projected)
        Next
        binding = True
        Try
            fileList.ItemsSource = result
            For Each row In highlights
                fileList.SelectedItems.Add(row)
            Next
            If scroll IsNot Nothing Then scroll.ScrollToVerticalOffset(offset)
        Finally
            binding = False
        End Try
        browser.Display("Empty", result.Count = 0 AndAlso Not loading AndAlso Not invalidLimits)
        UpdateSubscriptionAction()
        UpdatePreview()
    End Sub

    Private Sub FitBrowser()
        If browser Is Nothing OrElse disposeRequested Then Return
        Dim width = browser.Root.ActualWidth
        Dim height = browser.Root.ActualHeight
        Dim shortWindow = height < 475
        browser.Find(Of WC.DockPanel)("BrowserBody").Margin = If(shortWindow, New W.Thickness(10, 4, 10, 5), New W.Thickness(15, 10, 15, 12))
        browser.Find(Of WC.ScrollViewer)("OptionsArea").MaxHeight = Math.Max(86, height - 260 - browser.Find(Of WC.WrapPanel)("ReviewOptions").ActualHeight)
        browser.Display("ResultsRow", Not shortWindow OrElse visibleSelected < If(selection Is Nothing, 0, selection.SelectedCount))
        browser.Display("CompareCaption", width >= 615)
        browser.Display("PreviewToggle", comparison IsNot Nothing AndAlso width >= 785)
        browser.Display("UseFolder", comparison IsNot Nothing AndAlso UseComparisonFolder IsNot Nothing AndAlso width >= 960)
        browser.Display("FilterCaption", width >= 820)
        browser.Display("LayoutLabel", width >= 720)
        browser.Button("Layout").ToolTip = browser.Find(Of WC.TextBlock)("LayoutLabel").Text
        browser.Display("Keys", width >= 825 AndAlso visibleSelected = If(selection Is Nothing, 0, selection.SelectedCount))
        browser.Display("Retry", width >= 680 OrElse loading OrElse (selection IsNot Nothing AndAlso entries.Count = 0))
        browser.Display("Subscribe", width >= 980 AndAlso subscriptionButton.Available)
        browser.Display("PreviewBox", width >= 825 AndAlso previewEnabled AndAlso comparison IsNot Nothing)
        Dim small = fileList.ActualWidth < 740
        Dim tiny = fileList.ActualWidth < 590
        If small = narrow AndAlso tiny = hidePath Then Return
        narrow = small
        hidePath = tiny
        Dim columns = browser.Find(Of WC.Grid)("Columns").ColumnDefinitions
        columns(2).Width = KindColumn()
        columns(5).Width = LocationColumn()
        RefreshVisibleItems()
    End Sub

    Private Function KindColumn() As W.GridLength
        Return New W.GridLength(If(narrow, 0, 80))
    End Function

    Private Function LocationColumn() As W.GridLength
        Return If(hidePath, New W.GridLength(0), New W.GridLength(0.55, W.GridUnitType.Star))
    End Function

    Private Sub RefreshVisibleItems()
        Dim panel = WorkspaceUi.ChildVisual(Of WC.VirtualizingStackPanel)(fileList)
        If panel Is Nothing Then Return
        For Each container As WC.ListBoxItem In panel.Children.OfType(Of WC.ListBoxItem)().ToList()
            Dim row = TryCast(container.DataContext, BrowserRow)
            If row IsNot Nothing Then row.Refresh()
        Next
    End Sub

    Private Function SelectedFolder() As PreviewNode
        If fileList.SelectedItems.Count <> 1 Then Return Nothing
        Dim row = TryCast(fileList.SelectedItem, BrowserRow)
        If row Is Nothing OrElse row.Node.FolderListing Is Nothing Then Return Nothing
        Return row.Node
    End Function

    Private Sub TogglePreview(node As PreviewNode)
        If SelectionLocked OrElse Not node.IsFolder OrElse Not node.HasVisibleChildren OrElse query.Flat Then Return
        FlushFilters()
        tree.Toggle(node)
        BindBrowserRows(tree.Rows, True)
    End Sub

    Private Sub BrowserRowClick(sender As Object, e As W.RoutedEventArgs)
        Dim source = TryCast(e.OriginalSource, WC.Primitives.ButtonBase)
        If source Is Nothing OrElse SelectionLocked Then Return
        Dim row = TryCast(source.DataContext, BrowserRow)
        If row Is Nothing Then Return
        e.Handled = True
        If TypeOf source Is WC.CheckBox Then
            Dim targets = If(fileList.SelectedItems.Count > 1 AndAlso fileList.SelectedItems.Contains(row), HighlightedNodes(), New PreviewNode() {row.Node})
            ChangeSelection(If(row.Node.CheckState = CheckState.Checked, Op.Clear, Op.SelectAll), targets:=targets)
        Else
            TogglePreview(row.Node)
        End If
    End Sub

    Private Function HighlightedNodes() As PreviewNode()
        Return fileList.SelectedItems.OfType(Of BrowserRow)().Select(Function(row) row.Node).ToArray()
    End Function

    Private Sub ChangeSelection(operation As Op, Optional all As Boolean = False, Optional onlyResults As Boolean = False, Optional targets As PreviewNode() = Nothing)
        If selection Is Nothing OrElse SelectionLocked Then Return
        FlushFilters()
        If invalidLimits OrElse (targets IsNot Nothing AndAlso targets.Length = 0) OrElse (onlyResults AndAlso visibleEligible = 0) Then Return
        history.Capture()
        If targets IsNot Nothing Then
            tree.Apply(targets, operation)
        Else
            If onlyResults Then selection.Apply(Op.Clear, False)
            selection.Apply(operation, Not all)
        End If
        SelectionUpdated()
    End Sub

    Private Sub UndoSelection()
        If SelectionLocked OrElse history Is Nothing OrElse Not history.Available Then Return
        FlushFilters()
        history.Restore()
        SelectionUpdated()
    End Sub

    Private Sub SelectionUpdated()
        If query.SelectedOnly Then
            ProjectBrowser(True)
        Else
            RefreshVisibleItems()
            UpdateSummary()
        End If
    End Sub

    Private Sub BrowserKeyDown(sender As Object, e As WI.KeyEventArgs)
        If e.Key = WI.Key.Escape Then
            e.Handled = True
            If scan IsNot Nothing Then
                scan.Cancel()
                SyncBrowser()
            ElseIf cancelButton.Enabled Then
                RaiseEvent CancelRequested(Me, EventArgs.Empty)
            End If
            Return
        End If
        If SelectionLocked Then Return
        Dim typing = TypeOf e.OriginalSource Is WC.TextBox
        If WI.Keyboard.Modifiers = WI.ModifierKeys.Control Then
            Select Case e.Key
                Case WI.Key.F
                    Dim field = browser.Find(Of WC.TextBox)("Search")
                    field.Focus()
                    field.SelectAll()
                Case WI.Key.I
                    ChangeSelection(Op.Invert)
                Case WI.Key.Z
                    If typing Then Return
                    UndoSelection()
                Case Else
                    Return
            End Select
        ElseIf e.Key = WI.Key.Enter AndAlso typing Then
            FlushFilters()
        ElseIf fileList.IsKeyboardFocusWithin AndAlso e.Key = WI.Key.Space Then
            ChangeSelection(Op.Invert, targets:=HighlightedNodes())
        ElseIf fileList.IsKeyboardFocusWithin AndAlso e.Key = WI.Key.Enter AndAlso fileList.SelectedItems.Count = 1 Then
            TogglePreview(DirectCast(fileList.SelectedItem, BrowserRow).Node)
        Else
            Return
        End If
        e.Handled = True
    End Sub

    Private Sub StartBrowserMenu()
        If browserMenu IsNot Nothing Then browserMenu.Dispose()
        browserMenu = New WorkspaceMenu(browser, 284)
    End Sub

    Private Sub BrowserCommand(key As String, action As Action, Optional active As Boolean = False)
        browserMenu.Add(Language.GetText(key), action, active:=active)
    End Sub

    Private Sub OpenBrowserMenu(anchor As String)
        If anchor Is Nothing Then
            browserMenu.Show(location:=System.Windows.Forms.Cursor.Position)
        Else
            browserMenu.Show(browser.Button(anchor))
        End If
    End Sub

    Private Sub ShowCategories()
        StartBrowserMenu()
        For Each kind In categoryNames
            Dim chosen = kind
            BrowserCommand(CategoryKey(kind), Sub()
                                                  query.Category = chosen
                                                  FlushFilters(True)
                                              End Sub, chosen = query.Category)
        Next
        OpenBrowserMenu("Category")
    End Sub

    Private Sub ShowActions(context As Boolean)
        If SelectionLocked Then Return
        FlushFilters()
        StartBrowserMenu()
        If fileList.SelectedItems.Count > 0 Then
            BrowserCommand("Preflight_CheckHighlighted", Sub() ChangeSelection(Op.SelectAll, targets:=HighlightedNodes()))
            BrowserCommand("Preflight_UncheckHighlighted", Sub() ChangeSelection(Op.Clear, targets:=HighlightedNodes()))
            BrowserCommand("Preflight_InvertHighlighted", Sub() ChangeSelection(Op.Invert, targets:=HighlightedNodes()))
            If SelectedFolder() IsNot Nothing AndAlso subscriptionButton.Enabled Then
                BrowserCommand(If(IsSubscribed(SelectedFolder()), "Preflight_ViewSubscription", "Preflight_SubscribeDirectory"), Sub() ManageSelectedSubscription(Me, EventArgs.Empty))
            End If
            browserMenu.Divider()
        End If
        BrowserCommand("Preflight_SelectVisible", Sub() ChangeSelection(Op.SelectAll))
        BrowserCommand("Preflight_InvertVisible", Sub() ChangeSelection(Op.Invert))
        BrowserCommand("Preflight_ClearVisible", Sub() ChangeSelection(Op.Clear))
        browserMenu.Divider()
        BrowserCommand("Preflight_SelectAll", Sub() ChangeSelection(Op.SelectAll, True))
        BrowserCommand("Preflight_ClearAll", Sub() ChangeSelection(Op.Clear, True))
        If Not query.Flat Then
            browserMenu.Divider()
            BrowserCommand("Preflight_ExpandAll", Sub() ExpandPreview(True))
            BrowserCommand("Preflight_CollapseAll", Sub() ExpandPreview(False))
        End If
        If comparison IsNot Nothing Then
            browserMenu.Divider()
            If UseComparisonFolder IsNot Nothing Then BrowserCommand("Studio_UseFolder", AddressOf ApplyComparisonFolder)
            BrowserCommand("Studio_Preview", AddressOf ToggleLocalPreview, previewEnabled)
        End If
        If Not Shown("Retry") Then BrowserCommand("Preflight_Retry", Sub() BeginInspection(True))
        OpenBrowserMenu(If(context, Nothing, "Menu"))
    End Sub

    Private Sub ExpandPreview(expand As Boolean)
        If SelectionLocked OrElse tree Is Nothing Then Return
        tree.ExpandAll(expand)
        BindBrowserRows(tree.Rows, True)
    End Sub

    Private Sub PickComparison()
        If SelectionLocked Then Return
        Using picker As New FolderBrowserDialog With {.Description = Language.GetText("Studio_CompareHint"), .ShowNewFolderButton = False}
            picker.SelectedPath = If(comparison Is Nothing, destination, comparison.Root)
            If picker.ShowDialog(Me) = DialogResult.OK Then BeginComparison(picker.SelectedPath)
        End Using
    End Sub

    Private Sub CompareDragOver(sender As Object, e As W.DragEventArgs)
        e.Effects = If(Not SelectionLocked AndAlso selection IsNot Nothing AndAlso e.Data.GetDataPresent(W.DataFormats.FileDrop), W.DragDropEffects.Copy, W.DragDropEffects.None)
        e.Handled = True
    End Sub

    Private Sub CompareDrop(sender As Object, e As W.DragEventArgs)
        If SelectionLocked OrElse selection Is Nothing OrElse Not e.Data.GetDataPresent(W.DataFormats.FileDrop) Then Return
        e.Handled = True
        Dim paths = TryCast(e.Data.GetData(W.DataFormats.FileDrop), String())
        If paths Is Nothing OrElse paths.Length <> 1 Then
            ShowNotice(Language.GetText("Studio_CompareHint"))
            Return
        End If
        BeginComparison(paths(0))
    End Sub

    Private Async Sub BeginComparison(folder As String)
        If SelectionLocked OrElse selection Is Nothing OrElse browser Is Nothing Then Return
        FlushFilters()
        If invalidLimits Then Return
        Dim snapshot = entries
        Dim source As New CancellationTokenSource()
        scan = source
        ShowNotice("")
        SyncBrowser()
        Dim dispatcher = browser.Root.Dispatcher
        Dim result As LocalComparison = Nothing
        Try
            result = Await Task.Run(Function() LocalComparison.Scan(folder, snapshot, source.Token), source.Token).ConfigureAwait(False)
        Catch ex As OperationCanceledException
            ' A partial inventory cannot safely decide which files are missing.
        Catch ex As Exception
            Log.WriteWarning("Reading comparison directory failed: " & ex.GetType().Name)
        End Try
        Dim cancelled = source.IsCancellationRequested
        If dispatcher.HasShutdownStarted Then
            source.Dispose()
            Return
        End If
        Await dispatcher.InvokeAsync(Sub()
                                         Try
                                             If disposeRequested OrElse entries IsNot snapshot OrElse scan IsNot source Then Return
                                             scan = Nothing
                                             If Not cancelled AndAlso Not source.IsCancellationRequested Then
                                                 If result Is Nothing Then
                                                     ShowNotice(Language.GetText("Studio_ScanError"), True)
                                                 Else
                                                     comparison = result
                                                     ChooseMissing()
                                                 End If
                                             End If
                                             SyncBrowser()
                                         Finally
                                             source.Dispose()
                                         End Try
                                     End Sub).Task.ConfigureAwait(False)
    End Sub

    Private Sub ChooseMissing()
        If SelectionLocked OrElse comparison Is Nothing Then Return
        FlushFilters()
        If invalidLimits Then Return
        history.Capture()
        ' Respect active filters, including the previously checked subset. Never
        ' select a hidden download or silently resolve a conflicting version.
        comparison.SelectMissing(selection, True)
        browser.Find(Of WC.CheckBox)("SelectedOnly").IsChecked = False
        ProjectBrowser(True)
    End Sub

    Private Sub ApplyComparisonFolder()
        If SelectionLocked OrElse comparison Is Nothing OrElse UseComparisonFolder Is Nothing Then Return
        UseComparisonFolder.Invoke(comparison.Root)
    End Sub

    Private Sub ClearComparison()
        If SelectionLocked Then Return
        comparison = Nothing
        browser.Find(Of WC.CheckBox)("Differences").IsChecked = False
        FlushFilters(True)
    End Sub

    Private Sub ToggleLocalPreview()
        previewEnabled = Not previewEnabled
        FitBrowser()
        UpdatePreview()
    End Sub

    Private Sub SyncBrowser()
        If browser Is Nothing OrElse disposeRequested Then Return
        Dim scanning = scan IsNot Nothing
        browser.Find(Of WC.DockPanel)("ControlsPanel").IsEnabled = Not SelectionLocked
        browser.Find(Of WC.WrapPanel)("ReviewOptions").IsEnabled = Not SelectionLocked
        browser.Label("Summary", If(scanning, Language.GetText("Studio_Scanning"), summary.Text))
        browser.Label("Destination", targetLabel.Text)
        browser.Label("Space", If(loading, "", spaceLabel.Text))
        Dim lowSpace = freeSpace.HasValue AndAlso selection IsNot Nothing AndAlso selection.SelectedBytes > CDec(freeSpace.Value)
        browser.Find(Of WC.TextBlock)("Space").SetResourceReference(WC.TextBlock.ForegroundProperty, If(lowSpace, "Danger", "Ink"))
        Dim progress = browser.Find(Of WC.ProgressBar)("Progress")
        progress.IsIndeterminate = scanning OrElse progressBar.Style = ProgressBarStyle.Marquee
        progress.Value = 1000.0 * progressBar.Value / Math.Max(progressBar.Maximum, 1)
        browser.Display("Stop", loading OrElse scanning)
        browser.Button("Stop").IsEnabled = If(scanning, Not scan.IsCancellationRequested, stopButton.Enabled)
        browser.Button("Back").IsEnabled = Not scanning AndAlso backButton.Enabled
        browser.Button("Retry").IsEnabled = Not SelectionLocked AndAlso retryButton.Enabled
        browser.Button("Dismiss").IsEnabled = cancelButton.Enabled
        browser.Button("Dismiss").Content = cancelButton.Text
        browser.Button("Confirm").Content = addButton.Text
        browser.Button("Confirm").IsEnabled = Not SelectionLocked AndAlso Not invalidLimits AndAlso addButton.Enabled
        browser.Button("Undo").IsEnabled = history IsNot Nothing AndAlso history.Available
        browser.Button("Compare").IsEnabled = selection IsNot Nothing AndAlso entries.Count > 0 AndAlso Not invalidLimits
        browser.Display("Comparison", comparison IsNot Nothing)
        If comparison IsNot Nothing Then
            browser.Label("ComparisonRoot", comparison.Root)
            browser.Label("ComparisonSummary", comparison.SummaryText())
        End If
        FitBrowser()
    End Sub

    Private Sub BrowserSummary()
        If browser Is Nothing Then Return
        visibleEligible = 0
        visibleSelected = 0
        For Each item In selection.Visible
            If item.CanAdd Then visibleEligible += 1
            If item.Selected Then visibleSelected += 1
        Next
        Dim header = browser.Find(Of WC.CheckBox)("SelectResults")
        header.IsEnabled = visibleEligible > 0
        header.IsChecked = If(visibleSelected > 0 AndAlso visibleSelected < visibleEligible, Nothing, CType(visibleSelected > 0, Boolean?))
        browser.Button("Only").IsEnabled = visibleEligible > 0
        browser.Label("ResultCount", Language.GetText("Studio_Results").Replace("%N%", selection.Visible.Count.ToString()))
        Dim outside = selection.SelectedCount - visibleSelected
        browser.Label("Hidden", If(outside > 0, Language.GetText("Studio_Hidden").Replace("%N%", outside.ToString()), ""))
        SyncBrowser()
    End Sub
End Class
