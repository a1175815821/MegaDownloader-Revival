Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Media.Imaging
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports Entry = MegaDownloader.BatchLinkPreflight.Entry

Partial Public NotInheritable Class BatchPreflightView
    ' Scoped to this view. No per-file bitmap cache, network requests or disk cache.
    Private ReadOnly thumbnails As New Dictionary(Of Entry, BitmapSource)()
    Private ReadOnly thumbnailGate As New SemaphoreSlim(1, 1)
    Private previewTimer As W.Threading.DispatcherTimer
    Private previewInventory As LocalComparison

    Private Sub WireThumbnails()
        previewTimer = New W.Threading.DispatcherTimer(W.Threading.DispatcherPriority.Background, browser.Root.Dispatcher) With {
            .Interval = TimeSpan.FromMilliseconds(145)}
        AddHandler previewTimer.Tick, AddressOf LoadThumbnails
        fileList.AddHandler(WC.ScrollViewer.ScrollChangedEvent, New WC.ScrollChangedEventHandler(
            Sub(sender, args)
                If previewEnabled AndAlso comparison IsNot Nothing AndAlso Not disposeRequested Then ScheduleThumbnails()
            End Sub))
        AddHandler fileList.IsVisibleChanged, Sub() UpdatePreview()
        browser.Click("PreviewToggle", AddressOf ToggleLocalPreview)
        ApplyThumbnailLayout(False)
    End Sub

    Private Sub ApplyThumbnailLayout(active As Boolean)
        browser.Root.Resources("PreviewRowHeight") = If(active, 62.0, 37.0)
        browser.Root.Resources("PreviewIconWidth") = If(active, 54.0, 16.0)
        browser.Button("PreviewToggle").Foreground = browser.Brush(If(active, "Accent", "Muted"))
        browser.Button("PreviewToggle").Background = browser.Brush(If(active, "Surface", "Tint"))
    End Sub

    Private Sub ScheduleThumbnails()
        previewTimer.Stop()
        Interlocked.Increment(previewVersion)
        If fileList.IsVisible AndAlso Not disposeRequested Then previewTimer.Start()
    End Sub

    Private Sub ReleaseThumbnails()
        If previewTimer IsNot Nothing Then previewTimer.Stop()
        Interlocked.Increment(previewVersion)
        previewInventory = Nothing
        thumbnails.Clear()
        If browser IsNot Nothing Then browser.Find(Of WC.Image)("Thumbnail").Source = Nothing
    End Sub

    Private Function PreviewEntry(row As BrowserRow) As Entry
        If row Is Nothing OrElse row.Node.IsFolder OrElse comparison Is Nothing Then Return Nothing
        Dim item = row.Node.Entry
        If comparison.State(item) <> LocalComparison.Match.SamePathAndSize OrElse (item.Category <> "Images" AndAlso item.Category <> "Video") Then Return Nothing
        Return item
    End Function

    Private Function SelectedPreview() As Entry
        If fileList.SelectedItems.Count <> 1 Then Return Nothing
        Return PreviewEntry(TryCast(fileList.SelectedItem, BrowserRow))
    End Function

    Private Sub UpdatePreview()
        If disposeRequested OrElse browser Is Nothing OrElse previewTimer Is Nothing Then Return
        Dim active = previewEnabled AndAlso comparison IsNot Nothing
        If Not active OrElse Not fileList.IsVisible OrElse comparison IsNot previewInventory Then
            Dim changed = thumbnails.Count > 0
            ReleaseThumbnails()
            ApplyThumbnailLayout(active)
            If changed Then RefreshVisibleItems()
        End If
        If Not active OrElse Not fileList.IsVisible Then Return
        previewInventory = comparison
        Dim selected = SelectedPreview()
        Dim image = browser.Find(Of WC.Image)("Thumbnail")
        Dim bitmap As BitmapSource = Nothing
        Dim cached = selected IsNot Nothing AndAlso thumbnails.TryGetValue(selected, bitmap)
        image.Source = bitmap
        browser.Label("PreviewHint", If(selected Is Nothing, Language.GetText("Studio_PreviewHint"),
                      If(Not cached, Language.GetText("Loading..."), If(bitmap Is Nothing, Language.GetText("Studio_PreviewNone"), ""))))
        ScheduleThumbnails()
    End Sub

    Private Async Sub LoadThumbnails(sender As Object, e As EventArgs)
        previewTimer.Stop()
        If disposeRequested OrElse Not previewEnabled OrElse comparison Is Nothing OrElse Not fileList.IsVisible Then Return
        Dim version = Volatile.Read(previewVersion)
        Dim folder = comparison.Root
        Dim dispatcher = fileList.Dispatcher
        Dim selected = SelectedPreview()
        Dim wanted As New List(Of Entry)()
        If selected IsNot Nothing Then wanted.Add(selected)
        Dim panel = WorkspaceUi.ChildVisual(Of WC.VirtualizingStackPanel)(fileList)
        If panel IsNot Nothing Then
            For Each container As WC.ListBoxItem In panel.Children.OfType(Of WC.ListBoxItem)()
                Dim y = container.TranslatePoint(New W.Point(), fileList).Y
                If y + container.ActualHeight <= 0 OrElse y >= fileList.ActualHeight Then Continue For
                Dim item = PreviewEntry(TryCast(container.DataContext, BrowserRow))
                If item IsNot Nothing AndAlso item IsNot selected Then wanted.Add(item)
                If wanted.Count >= 40 Then Exit For
            Next
        End If
        For Each old In thumbnails.Keys.Except(wanted).ToArray()
            thumbnails.Remove(old)
        Next
        Dim missing = wanted.Where(Function(item) Not thumbnails.ContainsKey(item)).ToArray()
        If missing.Length = 0 Then Return
        ' Retire scrolling work before starting a new decode. The selected image goes first.
        Await thumbnailGate.WaitAsync().ConfigureAwait(False)
        Try
            For Each pending In missing
                If version <> Volatile.Read(previewVersion) OrElse dispatcher.HasShutdownStarted Then Return
                Dim item = pending
                Dim bitmap = Await Task.Run(Function() LocalThumbnail.Load(folder, item.Source.Path, item.Name, item.SizeBytes.Value)).ConfigureAwait(False)
                If version <> Volatile.Read(previewVersion) OrElse dispatcher.HasShutdownStarted Then Return
                Await dispatcher.InvokeAsync(Sub()
                                                 If disposeRequested OrElse version <> previewVersion Then Return
                                                 thumbnails(item) = bitmap
                                                 If item Is selected Then
                                                     browser.Find(Of WC.Image)("Thumbnail").Source = bitmap
                                                     browser.Label("PreviewHint", If(bitmap Is Nothing, Language.GetText("Studio_PreviewNone"), ""))
                                                 End If
                                                 RefreshVisibleItems()
                                             End Sub).Task.ConfigureAwait(False)
            Next
        Catch ex As OperationCanceledException When dispatcher.HasShutdownStarted OrElse version <> Volatile.Read(previewVersion)
            ' Closing the window aborts an outstanding UI delivery.
        Finally
            thumbnailGate.Release()
        End Try
    End Sub
End Class
