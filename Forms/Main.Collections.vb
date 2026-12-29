Imports System.Threading
Imports System.Threading.Tasks
Imports WC = System.Windows.Controls

Partial Public Class Main
    Private collectionScan As CancellationTokenSource
    Private ReadOnly visibleGaps As New List(Of Fichero)()

    Private Sub WireCollection(view As WorkspaceUi)
        Dim hero = view.Find(Of WC.Border)("CollectionHero")
        AddHandler hero.SizeChanged, Sub()
                                         hero.Clip = New System.Windows.Media.RectangleGeometry(New System.Windows.Rect(hero.RenderSize), 12, 12)
                                     End Sub
        view.Click("CompareCollection", AddressOf ChooseCollectionFolder)
        view.Click("CloseReview", Sub()
                                      ClearReview()
                                      RefreshWorkspace(True)
                                  End Sub)
        view.Click("ReviewGaps", Sub()
                                     transfers.GapsOnly = Not transfers.GapsOnly
                                     RefreshWorkspace(True)
                                 End Sub)
        view.Click("FocusGaps", AddressOf PrioritizeGaps)
    End Sub

    Private Sub ClearReview()
        If collectionScan IsNot Nothing Then collectionScan.Cancel()
        collectionScan = Nothing
        visibleGaps.Clear()
        If transfers Is Nothing Then Return
        transfers.Review = Nothing
        transfers.GapsOnly = False
    End Sub

    Private Sub ChooseCollectionFolder()
        If Not WorkspaceReady() OrElse transfers.Collection Is Nothing Then Return
        Using picker As New FolderBrowserDialog With {.Description = Language.GetText("Studio_CompareHint"), .ShowNewFolderButton = False,
                                                      .SelectedPath = transfers.Collection.RutaLocal}
            If picker.ShowDialog(Me) = DialogResult.OK Then CompareCollectionFolder(picker.SelectedPath)
        End Using
    End Sub

    Private Async Sub CompareCollectionFolder(path As String)
        If Not WorkspaceReady() OrElse desktopMode <> WorkspaceMode.Collections OrElse transfers.Collection Is Nothing Then Return
        Dim group = transfers.Collection
        Dim review As New CollectionReview(group, GetQueueViewFiles(group))
        Dim view = desktop
        Dim dispatcher = view.Root.Dispatcher
        If collectionScan IsNot Nothing Then collectionScan.Cancel()
        Dim source As New CancellationTokenSource()
        collectionScan = source
        UpdateCollectionHeader()
        Dim succeeded = False
        Try
            Await Task.Run(Sub() review.Inspect(path, source.Token), source.Token).ConfigureAwait(False)
            succeeded = True
        Catch ex As OperationCanceledException
            ' Switching packages or desktops retires this inventory.
        Catch ex As Exception
            Log.WriteWarning("Collection scan failed: " & ex.GetType().Name)
        End Try
        If dispatcher.HasShutdownStarted Then
            source.Dispose()
            Return
        End If
        Await dispatcher.InvokeAsync(Sub()
                                         Try
                                             If source IsNot collectionScan Then Return
                                             collectionScan = Nothing
                                             If source.IsCancellationRequested OrElse desktop IsNot view OrElse Cerrando OrElse IsDisposed OrElse
                                                desktopMode <> WorkspaceMode.Collections OrElse transfers.Collection IsNot group Then Return
                                             If succeeded Then
                                                 transfers.Review = review
                                                 transfers.GapsOnly = False
                                             Else
                                                 ToastForm.ShowToast(Me, Language.GetText("Studio_ScanError"))
                                             End If
                                             RefreshWorkspace(True)
                                         Finally
                                             source.Dispose()
                                         End Try
                                     End Sub).Task.ConfigureAwait(False)
    End Sub

    Private Sub CollectVisibleGaps()
        visibleGaps.Clear()
        If transfers.Review Is Nothing Then Return
        For Each row In desktopRows
            Dim file = TryCast(row.Item, Fichero)
            If file IsNot Nothing AndAlso transfers.Review.State(file) = LocalComparison.Match.Missing Then visibleGaps.Add(file)
        Next
    End Sub

    Private Sub PrioritizeGaps()
        If Not WorkspaceReady() OrElse transfers.Review Is Nothing OrElse transfers.Collection IsNot transfers.Review.Package Then Return
        ' Focus the queued gaps in the visible results only. Never reset a completed
        ' task, discard a partial, change the output directory or duplicate a link.
        Dim visible = desktopRows.Select(Function(row) row.Item).OfType(Of Fichero)()
        Dim files = transfers.Review.MissingCandidates(visible)
        Dim result = FocusFiles(WorkspaceUi.DisplayName(transfers.Collection.DescargaNombre()), files)
        If result.Length > 0 Then ToastForm.ShowToast(Me, result)
        RefreshWorkspace(False)
    End Sub

    Private Sub UpdateReviewControls()
        Dim scanning = collectionScan IsNot Nothing
        Dim ready = Not scanning AndAlso transfers.Review IsNot Nothing
        desktop.Display("CloseReview", ready OrElse scanning)
        desktop.Display("ReviewGaps", ready)
        desktop.Display("FocusGaps", ready)
        desktop.Display("CompareCollection", Not scanning AndAlso Not ready)
        desktop.Button("CompareCollection").IsEnabled = WorkspaceReady()
        If scanning Then
            desktop.Label("CollectionInfo", Language.GetText("Studio_Scanning"))
        ElseIf ready Then
            Dim result = transfers.Review.Inventory
            desktop.Label("CollectionInfo", result.SummaryText())
            desktop.Find(Of WC.TextBlock)("CollectionInfo").ToolTip = result.Root & vbCrLf & result.SummaryText()
            desktop.Button("ReviewGaps").Content = Language.GetText(If(transfers.GapsOnly, "UI_AllFiles", "Studio_Missing")) & If(transfers.GapsOnly, "", "  " & result.MissingCount.ToString())
            Dim running = EstadoAplicacion = TipoEstadoAplicacion.Descargando
            Dim eligible = running AndAlso WorkspaceReady() AndAlso visibleGaps.Any(Function(file) DownloadFocus.IsCandidate(file) AndAlso transfers.Review.State(file) = LocalComparison.Match.Missing)
            desktop.Button("FocusGaps").IsEnabled = eligible
            desktop.Button("FocusGaps").ToolTip = Language.GetText(If(Not running, "Studio_FocusStart", If(eligible, "Studio_GapHint", "Studio_FocusUnavailable")))
        Else
            desktop.Find(Of WC.TextBlock)("CollectionInfo").ToolTip = Language.GetText("Studio_CompareHint")
        End If
    End Sub
End Class
