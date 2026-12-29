Imports System.Threading
Imports System.Threading.Tasks
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WM = System.Windows.Media

Partial Public Class Main
    Private inboxStore As LinkInbox
    Private inboxList As WC.ListBox
    Private inboxCancel As CancellationTokenSource
    Private inboxChecking As Boolean
    Private pendingSummaries As Integer
    Private ReadOnly inboxSaveClock As New Stopwatch()
    Private inboxFavorites As Boolean
    Private inboxMessage As String
    Private inboxStorePath As String
    Private inboxCurrent As LinkInbox.Item
    Private inboxRecheck As New HashSet(Of LinkInbox.Item)()

    Private NotInheritable Class ShareRow
        Public Property Name As String
        Public Property Description As String
        Public Property StateText As String
        Public Property Tone As WM.Brush
        Public Property Symbol As WM.Geometry
        Public Property Star As WM.Brush
        Public Property Fill As WM.Brush
        Public Record As LinkInbox.Item
    End Class

    Private Sub InitializeInbox()
        inboxList = desktop.Find(Of WC.ListBox)("Shares")
        inboxCancel = New CancellationTokenSource()
        inboxFavorites = False
        inboxMessage = ""
        inboxChecking = False
        pendingSummaries = 0
        inboxSaveClock.Restart()
        Try
            If String.IsNullOrEmpty(inboxStorePath) Then inboxStorePath = IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MegaDownloader", "inbox.xml")
            inboxStore = New LinkInbox(inboxStorePath)
        Catch ex As Exception
            inboxMessage = Language.GetText("Studio_InboxUnavailable")
            Log.WriteWarning("Inbox could not be opened: " & ex.GetType().Name)
        End Try
        Dim check = desktop.Find(Of WC.CheckBox)("Collect")
        check.IsChecked = Config.AnalizarPortapapeles AndAlso Config.ConfigUI.CollectToInbox
        check.IsEnabled = inboxStore IsNot Nothing AndAlso Config.AnalizarPortapapeles
        AddHandler check.Click, Sub()
                                    Config.ConfigUI.CollectToInbox = check.IsChecked.GetValueOrDefault()
                                    SaveWorkspacePreferences()
                                    RefreshInbox()
                                End Sub
        desktop.Click("InboxPaste", AddressOf PasteToWorkspace)
        desktop.Click("ImportShares", AddressOf ImportInboxSelection)
        desktop.Click("RemoveShares", AddressOf RemoveInboxSelection)
        desktop.Click("CheckShares", AddressOf RecheckInboxSelection)
        desktop.Click("FavoritesOnly", Sub()
                                           inboxFavorites = Not inboxFavorites
                                           RefreshInbox()
                                       End Sub)
        AddHandler inboxList.SelectionChanged, Sub() UpdateInboxSelection()
        AddHandler inboxList.MouseDoubleClick, Sub(sender, args)
                                                   If WorkspaceUi.FindAncestor(Of WC.Button)(args.OriginalSource) Is Nothing AndAlso
                                                      WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(args.OriginalSource) IsNot Nothing Then ImportInboxSelection()
                                               End Sub
        inboxList.AddHandler(WC.Primitives.ButtonBase.ClickEvent, New W.RoutedEventHandler(AddressOf ToggleFavorite))
        desktop.Label("InboxCount", If(inboxStore Is Nothing, "!", inboxStore.Items.Count.ToString()))
    End Sub

    Private Sub CloseInbox()
        If pendingSummaries > 0 AndAlso inboxStore IsNot Nothing Then SaveInbox()
        If inboxCancel IsNot Nothing Then
            inboxCancel.Cancel()
            inboxCancel.Dispose()
        End If
        inboxCancel = Nothing
        inboxStore = Nothing
        inboxCurrent = Nothing
        inboxList = Nothing
        inboxRecheck.Clear()
    End Sub

    Private Sub PasteToWorkspace()
        Try
            ReceiveWorkspaceText(Clipboard.GetText())
        Catch ex As Runtime.InteropServices.ExternalException
            ToastForm.ShowToast(Me, Language.GetText("Studio_PasteFailed"))
        End Try
    End Sub

    Private Sub ReceiveWorkspaceText(text As String)
        If desktopMode = WorkspaceMode.Inbox Then
            CollectInboxLinks(URLExtractor.ExtraerURLs(text), True)
        ElseIf Not String.IsNullOrWhiteSpace(text) Then
            ComprobarYAgregarLinks(text, True, False, False)
        End If
    End Sub

    Private Function CollectInboxLinks(urls As List(Of String), manual As Boolean) As Boolean
        If inboxStore Is Nothing OrElse desktop Is Nothing OrElse Not WorkspaceReady() Then Return False
        Try
            Dim count = inboxStore.CollectAndSave(urls)
            If count > 0 Then
                MarkInboxSaved()
                desktop.Label("InboxCount", inboxStore.Items.Count.ToString())
                For Each item In inboxStore.Items.Take(count)
                    inboxRecheck.Add(item)
                Next
                ProcessInboxQueue()
            End If
            If manual Then
                inboxMessage = Language.GetText("Studio_InboxAdded").Replace("%N%", count.ToString())
                inboxFavorites = False
                desktopSearch.Clear()
            End If
            If desktopMode = WorkspaceMode.Inbox Then RefreshInbox()
            Return True
        Catch ex As InvalidOperationException
            inboxMessage = Language.GetText("Studio_InboxFull")
            If desktopMode = WorkspaceMode.Inbox Then RefreshInbox()
            Return False
        Catch ex As Exception
            InboxSaveFailed(ex)
            Return False
        End Try
    End Function

    Private Sub MarkInboxSaved()
        pendingSummaries = 0
        inboxSaveClock.Restart()
        inboxMessage = ""
    End Sub

    Private Sub InboxSaveFailed(ex As Exception)
        Log.WriteWarning("Inbox save failed: " & ex.GetType().Name)
        inboxMessage = Language.GetText("Studio_InboxUnavailable")
        If Not Cerrando AndAlso Not IsDisposed Then
            ToastForm.ShowToast(Me, inboxMessage)
            If desktopMode = WorkspaceMode.Inbox Then RefreshInbox()
        End If
    End Sub

    Private Function SaveInbox() As Boolean
        Try
            inboxStore.Save()
            MarkInboxSaved()
            Return True
        Catch ex As Exception
            ' Keep the last valid file on failure and do not acknowledge a
            ' clipboard import as durable. A manual import can still proceed.
            InboxSaveFailed(ex)
            Return False
        End Try
    End Function

    Private Function InboxSelection() As List(Of LinkInbox.Item)
        Return inboxList.SelectedItems.Cast(Of ShareRow)().Select(Function(row) row.Record).ToList()
    End Function

    Private Sub UpdateInboxSelection()
        If desktop Is Nothing OrElse inboxList Is Nothing Then Return
        Dim count = inboxList.SelectedItems.Count
        desktop.Label("InboxTotal", Language.GetText("Studio_Selected").Replace("%N%", count.ToString()))
        desktop.Button("ImportShares").IsEnabled = count > 0 AndAlso WorkspaceReady()
        desktop.Button("RemoveShares").IsEnabled = count > 0
        desktop.Button("CheckShares").IsEnabled = count > 0 AndAlso WorkspaceReady()
    End Sub

    Private Sub ToggleFavorite(sender As Object, e As W.RoutedEventArgs)
        Dim button = TryCast(e.OriginalSource, WC.Button)
        If button Is Nothing OrElse TryCast(button.Tag, String) <> "Favorite" Then Return
        Dim item = DirectCast(button.DataContext, ShareRow).Record
        item.Favorite = Not item.Favorite
        If Not SaveInbox() Then item.Favorite = Not item.Favorite
        RefreshInbox()
        e.Handled = True
    End Sub

    Private Sub ImportInboxSelection()
        If Not WorkspaceReady() Then Return
        Dim urls = InboxSelection().Select(Function(item) item.Url).ToList()
        If urls.Count > 0 Then AgregarLink(String.Join(vbCrLf, urls), String.Empty, True, False, urls, reviewOnShown:=True)
    End Sub

    Private Sub RemoveInboxSelection()
        Dim selected = InboxSelection()
        If selected.Count = 0 Then Return
        If WorkspacePrompt.Ask(Me, Language.GetText("Studio_RemoveShares").Replace("%N%", selected.Count.ToString()), Language.GetText("Confirmation"),
                           MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) <> DialogResult.Yes Then Return
        Try
            inboxStore.RemoveAndSave(selected)
            inboxRecheck.ExceptWith(selected)
            MarkInboxSaved()
        Catch ex As Exception
            InboxSaveFailed(ex)
        End Try
        RefreshInbox()
    End Sub

    Private Sub RecheckInboxSelection()
        For Each item In InboxSelection()
            inboxRecheck.Add(item)
        Next
        ProcessInboxQueue()
    End Sub

    ' Process one public share at a time to keep background checks bounded.
    ' Reopening the program never sends stored links to the network automatically.
    Private Async Sub ProcessInboxQueue()
        If inboxChecking OrElse inboxCancel Is Nothing OrElse inboxRecheck.Count = 0 OrElse Not WorkspaceReady() Then Return
        inboxChecking = True
        Dim token = inboxCancel.Token
        Dim store = inboxStore
        Dim configuration = Config
        Dim dispatcher = desktop.Root.Dispatcher
        Dim item = inboxRecheck.First()
        inboxRecheck.Remove(item)
        inboxCurrent = item
        If desktopMode = WorkspaceMode.Inbox Then RefreshInbox()
        Dim result As New LinkInbox.Item With {.Url = item.Url, .Status = LinkInbox.LinkStatus.Unavailable}
        Try
            Await Task.Run(Sub()
                               Dim entries = BatchLinkPreflight.Resolve({item.Url}, configuration, New HashSet(Of String)(StringComparer.Ordinal),
                                                                        token, includeFileChildren:=True)
                               result.Inspect(entries)
                           End Sub, token).ConfigureAwait(False)
        Catch ex As OperationCanceledException
            If token.IsCancellationRequested Then Return
            result.Status = LinkInbox.LinkStatus.Unavailable
        Catch ex As Exception
            result.Status = LinkInbox.LinkStatus.Unavailable
            Log.WriteWarning("Inbox inspection failed: " & ex.GetType().Name)
        End Try
        If token.IsCancellationRequested OrElse dispatcher.HasShutdownStarted Then Return
        Try
            Await dispatcher.InvokeAsync(Sub() FinishInboxCheck(store, item, result, token)).Task.ConfigureAwait(False)
        Catch ex As OperationCanceledException When token.IsCancellationRequested OrElse dispatcher.HasShutdownStarted
            ' The desktop is being torn down.
        End Try
    End Sub

    Private Sub FinishInboxCheck(store As LinkInbox, item As LinkInbox.Item, result As LinkInbox.Item, token As CancellationToken)
        If token.IsCancellationRequested OrElse store IsNot inboxStore OrElse item IsNot inboxCurrent OrElse Cerrando Then Return
        inboxCurrent = Nothing
        inboxChecking = False
        If store.Items.Contains(item) Then
            item.Status = result.Status
            ' Keep the last good title and totals when a recheck is offline.
            If result.Status = LinkInbox.LinkStatus.Ready Then
                item.Title = result.Title
                item.Count = result.Count
                item.Unknown = result.Unknown
                item.Total = result.Total
            End If
            pendingSummaries += 1
        End If
        ' Links are already durable. Coalesce metadata writes for bursts.
        If pendingSummaries > 0 AndAlso (inboxRecheck.Count = 0 OrElse pendingSummaries >= 20 OrElse inboxSaveClock.ElapsedMilliseconds >= 3000) Then
            If Not SaveInbox() Then Return
        End If
        If desktopMode = WorkspaceMode.Inbox Then RefreshInbox()
        ProcessInboxQueue()
    End Sub

    Private Sub RefreshInbox()
        If desktop Is Nothing OrElse inboxList Is Nothing OrElse desktopMode <> WorkspaceMode.Inbox Then Return
        Dim selected As New HashSet(Of LinkInbox.Item)(InboxSelection())
        Dim rows As New List(Of ShareRow)()
        Dim term = desktopSearch.Text.Trim()
        Dim check = desktop.Find(Of WC.CheckBox)("Collect")
        check.IsEnabled = inboxStore IsNot Nothing AndAlso Config.AnalizarPortapapeles
        check.IsChecked = Config.AnalizarPortapapeles AndAlso Config.ConfigUI.CollectToInbox
        If inboxStore IsNot Nothing Then
            Dim groups = inboxStore.Items.GroupBy(Function(value) value.GroupKey(), StringComparer.Ordinal)
            For Each group In groups
                Dim ordinal = 0
                For Each item In group
                    ordinal += 1
                    If inboxFavorites AndAlso Not item.Favorite Then Continue For
                    Dim folder = PublicFolderListing.IsFolderLink(item.Url)
                    Dim title = If(String.IsNullOrWhiteSpace(item.Title) OrElse WorkspaceUi.IsLink(item.Title), Language.GetText(If(folder, "Studio_FolderLink", "Studio_FileLink")), item.Title)
                    If term.Length > 0 AndAlso title.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) < 0 Then Continue For
                    Dim desc = item.CollectedUtc.ToLocalTime().ToString("g")
                    If group.Count() > 1 Then desc = Language.GetText("Studio_Source") & "  " & ordinal.ToString() & "/" & group.Count().ToString() & "    ·    " & desc
                    If item.Count > 0 Then desc &= "    ·    " & Language.GetText("Studio_Files").Replace("%N%", item.Count.ToString()) & "    ·    " & WorkspaceUi.FormatSize(item.Total) & If(item.Unknown > 0, " + ?", "")
                    Dim stateKey = "Studio_Pending", tone = "Muted"
                    If item Is inboxCurrent Then
                        stateKey = "Verifying"
                    ElseIf item.Status = LinkInbox.LinkStatus.Invalid Then
                        stateKey = "Preflight_State_Invalid"
                        tone = "Danger"
                    ElseIf item.Status = LinkInbox.LinkStatus.Unavailable Then
                        stateKey = "Preflight_State_Unavailable"
                        tone = "Gold"
                    ElseIf item.Status = LinkInbox.LinkStatus.Ready Then
                        stateKey = "Preflight_State_Ready"
                        tone = "Green"
                    End If
                    rows.Add(New ShareRow With {.Name = title, .Record = item, .Description = desc, .StateText = Language.GetText(stateKey),
                        .Tone = desktop.Brush(tone), .Symbol = WorkspaceUi.FileSymbol(desktop, title, folder), .Star = desktop.Brush(If(item.Favorite, "Gold", "Muted")),
                        .Fill = If(item.Favorite, desktop.Brush("Gold"), DirectCast(WM.Brushes.Transparent, WM.Brush))})
                Next
            Next
        End If
        desktop.Label("InboxCount", If(inboxStore Is Nothing, "!", inboxStore.Items.Count.ToString()))
        desktop.Label("Subhead", rows.Count.ToString())
        desktop.Display("InboxEmpty", rows.Count = 0)
        desktop.Label("NoShares", Language.GetText(If(inboxStore Is Nothing, "Studio_InboxUnavailable", If(term.Length > 0 OrElse inboxFavorites, "UI_NoMatches", "Studio_InboxEmpty"))))
        desktop.Display("InboxHelp", desktop.Root.ActualHeight >= 514 OrElse Not String.IsNullOrEmpty(inboxMessage))
        desktop.Label("InboxHelp", If(String.IsNullOrEmpty(inboxMessage), Language.GetText(If(Config.AnalizarPortapapeles, "Studio_CollectHint", "Studio_TrackingOff")), inboxMessage))
        desktop.Button("InboxPaste").IsEnabled = inboxStore IsNot Nothing AndAlso WorkspaceReady()
        desktop.Button("FavoritesOnly").Foreground = desktop.Brush(If(inboxFavorites, "Gold", "Muted"))
        Dim scroll = WorkspaceUi.ChildVisual(Of WC.ScrollViewer)(inboxList)
        Dim offset = If(scroll Is Nothing, 0, scroll.VerticalOffset)
        inboxList.ItemsSource = rows
        For Each row In rows
            If selected.Contains(row.Record) Then inboxList.SelectedItems.Add(row)
        Next
        If scroll IsNot Nothing Then scroll.ScrollToVerticalOffset(offset)
        UpdateInboxSelection()
    End Sub
End Class
