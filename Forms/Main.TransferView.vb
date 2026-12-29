Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WM = System.Windows.Media
Imports Shapes = System.Windows.Shapes
Imports Scope = MegaDownloader.DownloadEstadoFilter.NavScope

Partial Public Class Main
    ' Actions must always use model references from the visible selection, never
    ' indices from the hidden classic tree or from a previous search result.
    Private ReadOnly Property SelectedTransfers As Collections.IList
        Get
            If desktop Is Nothing Then Return ListaDescargas.SelectedObjects
            If savedDesktopSelection IsNot Nothing Then Return savedDesktopSelection
            Return taskList.SelectedItems.Cast(Of TransferRow)().Select(Function(row) row.Item).ToList()
        End Get
    End Property

    Private ReadOnly Property SelectedTransfer As IDescarga
        Get
            If desktop Is Nothing Then Return TryCast(ListaDescargas.SelectedObject, IDescarga)
            Return SelectedTransfers.Cast(Of IDescarga)().FirstOrDefault()
        End Get
    End Property

    Private Function WorkspaceReady() As Boolean
        Return Not Threading.Volatile.Read(_startupQueueLoading) AndAlso Config IsNot Nothing AndAlso Not Config.LoadTransientError AndAlso
            Not Config.LoadForbiddenError AndAlso Not StartupQueueUnavailable AndAlso Not Cerrando
    End Function

    Private Sub RefreshWorkspace(structureChanged As Boolean, Optional frame As UiTickFrame = Nothing)
        If desktop Is Nothing OrElse Cerrando OrElse IsDisposed OrElse bindingRows Then Return
        Dim overview = Threading.Volatile.Read(queueOverviewSnapshot)
        Dim focusRule = CurrentFocus
        transfers.Focus = focusRule
        If frame IsNot Nothing Then
            desktop.Label("ResourcesText", frame.StatusRam & "   ·   CPU " & frame.StatusProc)
            desktop.Label("StatusLine", StatusToolStripStatusLabel.Text)
            UpdatePlot(VelocidadGlobalDescarga.GetValueOrDefault())
        ElseIf samples.Count = 0 Then
            UpdatePlot(VelocidadGlobalDescarga.GetValueOrDefault())
        End If
        Dim running = EstadoAplicacion = TipoEstadoAplicacion.Descargando
        Dim status = If(running, "Downloading", If(EstadoAplicacion = TipoEstadoAplicacion.Pausa, "Paused", "Stopped"))
        If Not Config.DownloadSchedule.AllowsDownload(Date.Now) Then status = "Schedule_Waiting"
        Dim ready = WorkspaceReady()
        desktop.Label("TransferState", If(ready, Language.GetText(status), Language.GetText(If(StartupQueueUnavailable, "Queue_LoadFailed", "Loading please wait"))))
        If frame Is Nothing Then desktop.Label("StatusLine", Language.GetText(If(ready, status, "Loading please wait")))
        desktop.Find(Of Shapes.Ellipse)("StateDot").Fill = desktop.Brush(If(running, "Green", "Muted"))
        desktop.Label("RunText", Language.GetText(If(running, "Pause", "Start")))
        desktop.Button("RunButton").ToolTip = Language.GetText(If(running, "Pause", "Start"))
        desktop.Icon("RunGlyph", If(running, "Pause", "Play"))
        For Each name As String In {"RunButton", "StopButton", "AddButton", "EmptyAdd", "DriveButton", "ScheduleButton"}
            desktop.Button(name).IsEnabled = ready
        Next
        If megaAccountMenu IsNot Nothing Then desktop.Label("AccountTitle", megaAccountMenu.Text.Replace("&&", "&"))
        If overview IsNot Nothing Then
            UpdateQueueMetrics(overview)
        Else
            UpdateQueueMetrics(New QueueOverview())
        End If
        UpdateDesktopNotice()
        Dim rebuild = structureChanged OrElse desktopRows Is Nothing
        If overview IsNot Nothing Then
            rebuild = rebuild OrElse desktopSearchVersion <> overview.SearchVersion OrElse
                (desktopScopeVersion <> overview.ScopeVersion AndAlso transfers.Filter <> Scope.All)
            desktopScopeVersion = overview.ScopeVersion
            desktopSearchVersion = overview.SearchVersion
        End If
        If rebuild AndAlso desktopMode <> WorkspaceMode.Inbox Then
            Dim snapshot = BuildQueueSnapshot()
            If desktopMode = WorkspaceMode.Collections Then
                If transfers.Collection Is Nothing OrElse Not snapshot.Exists(Function(pair) pair.Key Is transfers.Collection) Then
                    ClearReview()
                    transfers.Collection = If(snapshot.Count > 0, snapshot(0).Key, Nothing)
                End If
                desktop.Display("Chart", transfers.Collection Is Nothing)
                desktop.Display("CollectionHero", transfers.Collection IsNot Nothing)
            End If
            BindDesktopRows(transfers.Build(snapshot))
            CollectVisibleGaps()
            desktop.Button("ExpandAll").Content = Language.GetText(If(transfers.Groups.Any(Function(group) Not transfers.IsExpanded(group)), "Preflight_ExpandAll", "Preflight_CollapseAll"))
            desktop.Button("ExpandAll").IsEnabled = transfers.Groups.Count > 0
        End If
        Dim counts = If(overview Is Nothing OrElse (structureChanged AndAlso desktopMode <> WorkspaceMode.Inbox), transfers.Counts, overview.Totals)
        For i As Integer = 0 To 4
            desktop.Label("Count" & i.ToString(), counts(i).ToString())
        Next
        If desktopMode <> WorkspaceMode.Inbox Then
            Dim inGroup = transfers.Collection IsNot Nothing
            desktop.Label("Subhead", Language.GetText(If(inGroup, "Studio_Files", "UI_PackageCount")).Replace("%N%", If(inGroup, desktopRows.Count, transfers.Groups.Count).ToString()))
            desktop.Label("QueueCaption", Language.GetText(If(inGroup, "UI_AllFiles", "Studio_Queue")))
            If inGroup Then UpdateCollectionHeader()
            Dim empty = desktopRows.Count = 0
            desktop.Display("Empty", empty)
            If empty Then
                Dim filtered = transfers.Query.Length > 0 OrElse transfers.Filter <> Scope.All OrElse transfers.GapsOnly
                Dim title = If(filtered, "UI_NoMatches", "UI_EmptyTitle")
                If Not ready Then title = If(StartupQueueUnavailable, "Queue_LoadFailed", "Loading please wait")
                desktop.Label("EmptyTitle", Language.GetText(title))
                desktop.Label("EmptyHint", If(ready, Language.GetText(If(filtered, "UI_EmptyFilter", "UI_EmptyHint")), ""))
                desktop.Display("EmptyAdd", ready AndAlso Not filtered)
            End If
            RefreshVisibleRows()
            UpdateDesktopDetails()
        End If
    End Sub

    Private Sub UpdateCollectionHeader()
        Dim package = transfers.Collection
        Dim index = Array.IndexOf(queueViewRoots, package)
        desktop.Label("CollectionIndex", Language.GetText("Studio_Collections") & "     " & (index + 1).ToString() & " / " & queueViewRoots.Length.ToString())
        desktop.Label("CollectionName", WorkspaceUi.DisplayName(package.DescargaNombre()))
        desktop.Label("CollectionInfo", Language.GetText("Studio_Files").Replace("%N%", GetQueueViewFiles(package).Length.ToString()) & "    ·    " &
            WorkspaceUi.FormatSize(package.DescargaTamanoBytes()) & "    ·    " & package.DescargaPorcentaje().ToString("0.#") & "%")
        desktop.Button("NextCollection").IsEnabled = queueViewRoots.Length > 1
        desktop.Button("PrevCollection").IsEnabled = queueViewRoots.Length > 1
        UpdateReviewControls()
    End Sub

    Private Sub UpdateDesktopNotice()
        Dim message As String = Nothing, caption As String = Nothing
        bannerCommand = Nothing
        If _recoveryStatusLabel IsNot Nothing Then
            message = _recoveryStatusLabel.Text
        ElseIf StartupQueueUnavailable Then
            message = Language.GetText("Queue_LoadFailed")
        ElseIf CurrentFocus IsNot Nothing Then
            Dim active = CurrentFocus
            If active IsNot Nothing Then message = Language.GetText("Studio_Focused") & "   ·   " & active.Title
            caption = Language.GetText("Studio_EndFocus")
            bannerCommand = Sub()
                                EndFocus()
                                RefreshWorkspace(False)
                            End Sub
        ElseIf MegaQuotaManager.GetRemaining().HasValue Then
            message = Language.GetText("Quota_Banner").Replace("%T%", FormatQuotaRemaining(MegaQuotaManager.GetRemaining().GetValueOrDefault()))
            caption = Language.GetText("Quota_RetryNow")
            bannerCommand = Sub() QuotaRetryNow_Click(Me, EventArgs.Empty)
        ElseIf failureBannerPanel IsNot Nothing AndAlso failureBannerPanel.Visible AndAlso transfers.Filter <> Scope.Failed Then
            message = failureBannerLabel.Text
            caption = Language.GetText("Nav_Failed")
            bannerCommand = Sub() Navigate(WorkspaceMode.Transfers, Scope.Failed)
        ElseIf Not String.IsNullOrEmpty(UrlNuevaVersionMegadownloader) AndAlso Not String.Equals(Config.UpdateSkipVersion, VersionNuevaVersionMegadownloader, StringComparison.Ordinal) Then
            message = Language.GetText("New version do you want to download it?")
            caption = Language.GetText("Update")
            bannerCommand = Sub() btnUpdate_Click(Me, EventArgs.Empty)
        End If
        desktop.Display("Banner", Not String.IsNullOrEmpty(message))
        desktop.Label("Notice", If(message, ""))
        desktop.Display("BannerAction", bannerCommand IsNot Nothing)
        desktop.Button("BannerAction").Content = caption
    End Sub

    Private Sub BindDesktopRows(rows As List(Of TransferRow))
        Dim selected As New HashSet(Of IDescarga)(taskList.SelectedItems.Cast(Of TransferRow)().Select(Function(row) row.Item))
        Dim viewer = WorkspaceUi.ChildVisual(Of WC.ScrollViewer)(taskList)
        Dim offset = If(viewer Is Nothing, 0, viewer.VerticalOffset)
        bindingRows = True
        Try
            Dim autoSelect = selectFirstTransfer OrElse desktopRows Is Nothing OrElse desktopRows.Count = 0
            selectFirstTransfer = False
            desktopRows = rows
            taskList.ItemsSource = rows
            If selected.Count > 0 Then
                For Each row In rows
                    If selected.Contains(row.Item) Then taskList.SelectedItems.Add(row)
                Next
            End If
            ' Never substitute an unrelated command target when a row disappears.
            If autoSelect AndAlso taskList.SelectedItems.Count = 0 AndAlso rows.Count > 0 Then taskList.SelectedIndex = 0
            If viewer IsNot Nothing Then viewer.ScrollToVerticalOffset(If(autoSelect OrElse (selected.Count > 0 AndAlso taskList.SelectedItems.Count = 0), 0, offset))
        Finally
            bindingRows = False
        End Try
    End Sub

    Private Sub RefreshVisibleRows()
        If desktop Is Nothing OrElse taskList Is Nothing OrElse desktopRows Is Nothing Then Return
        Dim panel = WorkspaceUi.ChildVisual(Of WC.VirtualizingStackPanel)(taskList)
        If panel Is Nothing Then Return
        ' Only realized rows receive notifications. Updating a 100k queue does not
        ' allocate a new ItemsSource per tick, reset scroll or clear selection.
        For index As Integer = 0 To WM.VisualTreeHelper.GetChildrenCount(panel) - 1
            Dim container = TryCast(WM.VisualTreeHelper.GetChild(panel, index), WC.ListBoxItem)
            Dim row = TryCast(container?.Content, TransferRow)
            If row IsNot Nothing Then row.Refresh()
        Next
    End Sub

    Private Sub UpdateQueueMetrics(overview As QueueOverview)
        Dim done = Math.Max(0D, Math.Min(overview.DoneBytes, overview.TotalBytes))
        Dim pct = If(overview.TotalBytes > 0, CDbl(100D * done / overview.TotalBytes), 0)
        desktop.Label("Volume", WorkspaceUi.FormatSize(done) & " / " & WorkspaceUi.FormatSize(overview.TotalBytes))
        desktop.Label("OverallPercent", pct.ToString("0.#") & "%")
        desktop.Find(Of WC.ProgressBar)("OverallBar").Value = pct
        desktop.Label("ActiveCount", Language.GetText("Overview_Active") & "   " & overview.ActiveFiles.ToString() & " / " & overview.FileCount.ToString())
        Dim speed = VelocidadGlobalDescarga.GetValueOrDefault()
        Dim remaining = "—"
        If speed > 0 AndAlso overview.TotalBytes > done AndAlso EstadoAplicacion = TipoEstadoAplicacion.Descargando Then
            remaining = WorkspaceUi.Remaining(overview.TotalBytes - done, speed)
        End If
        desktop.Label("OverallEta", remaining)
    End Sub

    Private Sub UpdatePlot(speed As Decimal)
        Dim time = plotClock.Elapsed.TotalSeconds
        samples.Enqueue(New KeyValuePair(Of Double, Double)(time, Math.Max(0, CDbl(speed))))
        While samples.Count > 1 AndAlso (samples.Peek().Key < time - 60 OrElse samples.Count > 180)
            samples.Dequeue()
        End While
        desktop.Label("Rate", PintarVelocidadDescarga(speed))
        DrawPlot()
    End Sub

    Private Sub DrawPlot()
        If desktop Is Nothing OrElse samples.Count = 0 Then Return
        Dim time = plotClock.Elapsed.TotalSeconds
        Dim plot = desktop.Find(Of WC.Grid)("Plot")
        Dim h = plot.ActualHeight - 3
        Dim width = plot.ActualWidth
        If h < 20 OrElse width < 12 Then Return
        Dim maximum = Math.Max(1, samples.Max(Function(sample) sample.Value))
        Dim line As New WM.PointCollection()
        Dim fill As New WM.PointCollection()
        For Each sample In samples
            Dim point = New W.Point(width * Math.Max(0, 1 - (time - sample.Key) / 60), h - (h - 19) * sample.Value / maximum)
            If line.Count = 0 Then fill.Add(New W.Point(point.X, h))
            line.Add(point)
            fill.Add(point)
        Next
        fill.Add(New W.Point(width, h))
        desktop.Find(Of Shapes.Polyline)("Curve").Points = line
        desktop.Find(Of Shapes.Polygon)("Area").Points = fill
    End Sub

    Private Sub UpdateDesktopDetails()
        If desktop Is Nothing OrElse taskList Is Nothing OrElse bindingRows Then Return
        LayoutDesktop()
        Dim row = TryCast(taskList.SelectedItem, TransferRow)
        desktop.Button("DetailButton").IsEnabled = row IsNot Nothing
        If row Is Nothing OrElse desktop.Find(Of WC.Border)("Detail").Visibility <> W.Visibility.Visible Then Return
        Dim singleItem = taskList.SelectedItems.Count = 1
        Dim file = TryCast(row.Item, Fichero)
        Dim message As String = ""
        Dim identity = "—", location = "—", rate = "—", eta = "—", action = ""
        Dim percentage As Double = 0
        Dim name As String, size As String, state As String
        If singleItem Then
            name = row.Name
            size = WorkspaceUi.FormatSize(row.Item.DescargaTamanoBytes())
            location = If(file Is Nothing, row.Group.RutaLocal, file.RutaLocal)
            percentage = row.Percent
            Dim speed = row.Item.DescargaVelocidadKBs()
            rate = If(row.Item.DescargaEstado() = Estado.Descargando AndAlso speed > 0, WorkspaceUi.FormatSize(speed * 1024D) & "/s", "—")
            eta = row.Eta
            If String.IsNullOrWhiteSpace(eta) Then eta = "—"
            identity = QueueDownloadIdentity(row.Item)
            state = row.StateText
            If file IsNot Nothing AndAlso file.DescargaEstado() = Estado.Erroneo Then message = DownloadAdvice.FirstLine(Log.Redact(file.DescripcionError))
            If file IsNot Nothing AndAlso file.PausaIndividual Then
                action = "QueueWait_UnpauseSelected"
            ElseIf row.Item.DescargaEstado() = Estado.Erroneo Then
                action = If(file IsNot Nothing AndAlso file.EsErrorPermanente, "See error", "Reset")
            ElseIf row.Item.DescargaEstado() = Estado.Descargando OrElse row.Item.DescargaEstado() = Estado.CreandoLocal Then
                action = "Pause"
            ElseIf row.Item.DescargaEstado() = Estado.EnCola OrElse row.Item.DescargaEstado() = Estado.Pausado Then
                action = If(file Is Nothing, "QueueWait_Actions", "Force download")
            Else
                action = "Properties"
            End If
        Else
            Dim summary = ReadQueueSelection(SelectedTransfers)
            name = Language.GetText("Studio_Selected").Replace("%N%", taskList.SelectedItems.Count.ToString())
            size = Language.GetText("Studio_Files").Replace("%N%", summary.Total.ToString())
            percentage = summary.Completed * 100.0 / Math.Max(1, summary.Total)
            state = Language.GetText("Completed") & "   " & summary.Completed.ToString() & " / " & summary.Total.ToString()
            If summary.Failed > 0 Then message = Language.GetText("WebRemote_FailedCount").Replace("%N%", summary.Failed.ToString())
        End If
        desktop.Label("DetailName", name)
        desktop.Label("DetailSize", size)
        desktop.Label("DetailPath", If(location, "—"))
        desktop.Label("DetailSpeed", rate)
        desktop.Label("DetailEta", eta)
        desktop.Label("DetailIdentity", If(identity, "—"))
        desktop.Label("DetailState", state)
        desktop.Label("DetailPercent", percentage.ToString("0.#") & "%")
        desktop.Label("DetailHint", message)
        desktop.Display("DetailHint", Not String.IsNullOrEmpty(message))
        Dim meter = desktop.Find(Of WC.ProgressBar)("DetailProgress")
        meter.Foreground = row.Bar
        meter.Value = percentage
        ShowSegments(If(singleItem, file, Nothing))
        Dim ending = transfers.Focus IsNot Nothing AndAlso row.IsFocused
        desktop.Label("FocusText", Language.GetText(If(ending, "Studio_EndFocus", "Studio_Focus")))
        desktop.Display("FocusButton", singleItem AndAlso (ending OrElse (row.Item.DescargaEstado() <> Estado.Completado AndAlso (file Is Nothing OrElse DownloadFocus.IsCandidate(file)))))
        desktop.Button("FocusButton").IsEnabled = WorkspaceReady() AndAlso (ending OrElse EstadoAplicacion = TipoEstadoAplicacion.Descargando)
        desktop.Button("FocusButton").ToolTip = Language.GetText(If(EstadoAplicacion = TipoEstadoAplicacion.Descargando, "Studio_FocusHint", "Studio_FocusStart"))
        desktop.Display("TaskAction", singleItem)
        desktop.Button("TaskAction").Tag = action
        desktop.Button("TaskAction").Content = If(action.Length > 0, Language.GetText(action), "")
        desktop.Button("DirectoryButton").IsEnabled = singleItem AndAlso Not String.IsNullOrEmpty(location)
    End Sub

    Private segmentFile As Fichero

    Private Sub ShowSegments(file As Fichero)
        Dim parts = If(file Is Nothing OrElse file.UsesMegaAccount, Nothing, file.DatosPartes)
        Dim values = parts?.DisplaySegments()
        If values Is Nothing OrElse values.Length < 2 Then
            If segmentFile IsNot file OrElse parts Is Nothing OrElse values IsNot Nothing Then
                desktop.Display("Segments", False)
                segmentFile = Nothing
            End If
            Return
        End If
        segmentFile = file
        desktop.Display("Segments", True)
        Dim grid = desktop.Find(Of WC.Primitives.UniformGrid)("SegmentMeters")
        If grid.Children.Count <> values.Length Then
            grid.Children.Clear()
            For i = 0 To values.Length - 1
                grid.Children.Add(New WC.ProgressBar With {.Height = 11, .Margin = New W.Thickness(0, 0, 2, 0)})
            Next
        End If
        For i = 0 To values.Length - 1
            Dim meter = DirectCast(grid.Children(i), WC.ProgressBar)
            meter.Value = values(i)
            meter.Foreground = desktop.Brush(If(values(i) >= 100, "Green", "Solid"))
            meter.ToolTip = (i + 1).ToString() & "   ·   " & values(i).ToString("0.#") & "%"
        Next
    End Sub

    Private Sub RevealDesktopItem(package As Paquete, file As Fichero)
        desktopSearch.Clear()
        transfers.Expand(package, True)
        Navigate(WorkspaceMode.Transfers)
        transfers.Expand(package, True)
        RefreshWorkspace(True)
        Dim target As IDescarga = If(file Is Nothing, DirectCast(package, IDescarga), file)
        Dim row = desktopRows.Find(Function(entry) entry.Item Is target)
        If row Is Nothing Then Return
        taskList.SelectedItem = row
        taskList.ScrollIntoView(row)
        taskList.Focus()
    End Sub
End Class
