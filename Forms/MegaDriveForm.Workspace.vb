Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WI = System.Windows.Input

Partial Friend NotInheritable Class MegaDriveForm
    Implements IWorkspacePage

    Private driveView As WorkspaceDialog
    Private workspaceFiles As WorkspaceRows
    Private workspaceNodes As MegaDriveNode()
    Private workspaceCrumbs As WC.Button
    Private workspaceCheck As WC.Button
    Private workspaceSearch As WC.TextBox
    Private workspaceEmpty As WC.TextBlock
    Private workspaceSort As WC.Button

    Private Sub BuildDrive(p As WorkspaceDialog) Implements IWorkspacePage.Build
        driveView = p
        p.Configure("Cloud", 1080, 730, 695, 466)
        p.Head.Children.Add(p.Command(manage, "ManageAccounts"))
        Dim refresh = p.ActionButton(refreshButton.Text, AddressOf refreshButton.InvokeFromWorkspace, "Action", "Follow", "RefreshDrive")
        refresh.Margin = New W.Thickness(7, 0, 0, 0)
        refresh.IsEnabled = refreshButton.Enabled
        AddHandler refreshButton.EnabledChanged, Sub() refresh.IsEnabled = refreshButton.Enabled
        p.Head.Children.Add(refresh)
        Dim source = p.Choice(driveSource)
        Dim account = p.Choice(accounts)
        Dim favorite = p.Command(favorites, "Favorites")
        workspaceCheck = p.Command(checkNew, "CheckFolder")
        Dim bar = p.Toolbar(p.Pair(account, source, 0.54), p.Inline(workspaceCheck, favorite), 418)
        p.AddBand(bar)
        Dim back = p.ActionButton(up.Text, AddressOf up.InvokeFromWorkspace, "Action", "Back", "UpDirectory")
        back.IsEnabled = up.Enabled
        AddHandler up.EnabledChanged, Sub() back.IsEnabled = up.Enabled
        workspaceCrumbs = p.ActionButton(Language.GetText("MegaDrive_Title"), AddressOf ShowTrail, "", name:="DriveTrail")
        workspaceCrumbs.HorizontalContentAlignment = W.HorizontalAlignment.Left
        Dim breadcrumb As New WC.DockPanel With {.Margin = New W.Thickness(0, 7, 0, 7)}
        breadcrumb.Children.Add(back)
        breadcrumb.Children.Add(workspaceCrumbs)
        p.AddBand(breadcrumb)
        workspaceSearch = p.Entry(search)
        Dim find = p.Search(workspaceSearch, search.AccessibleName, Double.NaN)
        Dim filters = p.Pair(p.Choice(scope), p.Choice(typeFilter))
        workspaceSort = p.ActionButton(Language.GetText("Studio_Sort"), AddressOf ShowDriveSort, "Outline", "List", "SortDrive")
        Dim tools = p.Trailing(p.Pair(find, filters, 0.45), workspaceSort)
        tools.Margin = New W.Thickness(0, 0, 0, 12)
        p.AddBand(tools)
        workspaceFiles = New WorkspaceRows(p, "DriveFiles", Text, AddressOf DriveRow, AddressOf MarkDriveRow, Sub(i) OpenNode(shownNodes(i)))
        Dim content As New WC.Grid()
        content.Children.Add(workspaceFiles)
        workspaceEmpty = p.BoundNote(status, "DriveEmpty", False)
        workspaceEmpty.TextAlignment = W.TextAlignment.Center
        workspaceEmpty.Margin = New W.Thickness(25)
        workspaceEmpty.MaxWidth = 500
        workspaceEmpty.IsHitTestVisible = False
        content.Children.Add(workspaceEmpty)
        p.AddBand(p.TableFrame(content), 1)
        p.StatusFrom(status)
        p.EscapeCommand = Sub()
                              If workspaceSearch.IsKeyboardFocusWithin AndAlso search.TextLength > 0 Then
                                  search.Clear()
                              ElseIf Not submitting Then
                                  Close()
                              End If
                          End Sub
        p.FooterButton(dismiss.Text, Sub() Close(), name:="CloseDrive")
        Dim selection = p.FooterButton(bulk.Text, AddressOf ShowDriveSelection, name:="DriveSelection")
        selection.IsEnabled = bulk.Enabled
        AddHandler bulk.EnabledChanged, Sub() selection.IsEnabled = bulk.Enabled
        p.FooterCommand(review, "ReviewDrive")
        p.FooterCommand(add, "DownloadDrive", True)
        AddHandler p.Ui.Root.PreviewKeyDown, Sub(sender, args)
                                                If WI.Keyboard.Modifiers <> WI.ModifierKeys.Control Then Return
                                                If args.Key = WI.Key.F AndAlso search.Enabled Then
                                                    workspaceSearch.Focus()
                                                    workspaceSearch.SelectAll()
                                                    args.Handled = True
                                                ElseIf args.Key = WI.Key.A AndAlso workspaceFiles.IsKeyboardFocusWithin AndAlso bulk.Enabled AndAlso Not showingSelected Then
                                                    SelectVisible(True)
                                                    args.Handled = True
                                                End If
                                            End Sub
        AddHandler p.Ui.Root.SizeChanged, Sub()
                                             For Each command As WC.Button In p.Actions.Children
                                                 command.MaxWidth = Math.Max(94, Math.Min(190, p.Ui.Root.ActualWidth / 5.7))
                                             Next
                                         End Sub
        RefreshDriveHeader(False)
        RefreshDriveList()
    End Sub

    Private Function DriveRow(index As Integer) As WorkspaceRows.Row
        Dim node = shownNodes(index)
        Dim row As New WorkspaceRows.Row With {.Title = node.Name, .Icon = WorkspaceUi.FileIcon(node.Name, node.IsFolder),
            .Metric = If(node.IsFolder, "", FileDownloader.FormatSizeBinary(node.Bytes, 1)), .Checked = drive.Selected.Contains(node.Id)}
        row.Detail = FormatModified(node.Modified)
        If scope.SelectedIndex = 1 OrElse showingSelected Then
            row.Subtitle = FolderPath(node.ParentId)
            row.Jump = Sub() Navigate(node.ParentId, node.Id)
        End If
        Return row
    End Function

    Private Sub MarkDriveRow(index As Integer, value As Boolean)
        If Not bulk.Enabled OrElse index < 0 OrElse index >= shownNodes.Length Then Return
        Dim change As New DataGridViewCellValueEventArgs(0, index) With {.Value = value}
        UpdateSelection(grid, change)
    End Sub

    Private Sub RefreshDriveList()
        If workspaceFiles Is Nothing Then Return
        If workspaceNodes IsNot shownNodes Then
            workspaceNodes = shownNodes
            workspaceFiles.Reset(shownNodes.Length)
        Else
            workspaceFiles.RefreshChecks()
        End If
        workspaceEmpty.Visibility = If(shownNodes.Length = 0, W.Visibility.Visible, W.Visibility.Collapsed)
    End Sub

    Private Sub RefreshDriveHeader(ready As Boolean)
        If driveView Is Nothing Then Return
        workspaceCheck.Visibility = If(ready AndAlso drive.Preferences.FolderDestinations.ContainsKey(drive.Folder), W.Visibility.Visible, W.Visibility.Collapsed)
        workspaceSort.IsEnabled = ready
        workspaceSort.ToolTip = Language.GetText(If(sortByTime, "MegaDrive_Modified", "Name")) & If(descending, " ↓", " ↑")
        workspaceCrumbs.IsEnabled = ready
        Dim path = If(ready, FolderPath(drive.Folder), Language.GetText("MegaDrive_Title"))
        DirectCast(workspaceCrumbs.Content, WC.TextBlock).Text = path.Replace(" / ", "    ›    ")
        workspaceCrumbs.ToolTip = path
    End Sub

    Private Sub ShowTrail()
        Dim menu = driveView.Popup()
        For Each node In drive.Snapshot.Breadcrumbs(drive.Folder)
            Dim id = node.Id
            menu.Add(If(id = drive.Snapshot.Root, driveSource.Text, node.Name), Sub() Navigate(id), "Folder", id = drive.Folder)
        Next
        menu.Show(workspaceCrumbs)
    End Sub

    Private Sub ShowDriveSelection()
        Dim menu = driveView.Popup()
        menu.Add(Language.GetText("MegaDrive_SelectAllVisible"), Sub() SelectVisible(True), enabled:=Not showingSelected)
        menu.Add(Language.GetText("MegaDrive_ClearVisible"), Sub() SelectVisible(False))
        menu.Show(driveView.Ui.Button("DriveSelection"))
    End Sub

    Private Sub ShowDriveSort()
        Dim menu = driveView.Popup()
        For Each byTime In {False, True}
            Dim kind = byTime
            menu.Add(Language.GetText(If(kind, "MegaDrive_Modified", "Name")) & If(kind = sortByTime, If(descending, " ↓", " ↑"), ""),
                Sub() SortDrive(kind), active:=kind = sortByTime)
        Next
        menu.Show(workspaceSort)
    End Sub
End Class

Partial Friend NotInheritable Class MegaDriveDownloadForm
    Implements IWorkspacePage

    Private previewTitle As String
    Private previewBrowse As CommandButton
    Private previewFiles As WorkspaceRows

    Private Sub BuildPreview(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Arrow", 838, 545, 570, 370)
        p.Subheading(previewTitle)
        Dim path = p.Entry(pathInput)
        p.AddBand(p.Card(Language.GetText("MegaDrive_SavePath"), p.Trailing(path, p.Command(previewBrowse, "Browse"))))
        previewFiles = New WorkspaceRows(p, "DrivePreview", Text, AddressOf PreviewRow)
        p.AddBand(p.TableFrame(previewFiles), 1)
        previewFiles.Reset(plan.Files.Count)
        If plan.Files.Any(Function(item) queued.Contains(item.Key.Id)) Then
            Dim skip = p.Toggle(checkDuplicates)
            skip.Margin = New W.Thickness(0, 8, 0, 0)
            p.AddBand(skip)
        End If
        p.StatusFrom(summary)
        p.EscapeCommand = Sub() Close()
        p.EnterCommand = AddressOf accept.InvokeFromWorkspace
        p.FooterButton(Language.GetText("Cancel"), p.EscapeCommand)
        p.FooterCommand(accept, "ConfirmDrive", True)
    End Sub

    Private Function PreviewRow(index As Integer) As WorkspaceRows.Row
        Dim item = plan.Files(index)
        Dim row As New WorkspaceRows.Row With {.Title = item.Key.Name, .Subtitle = If(item.Value = "", ".", item.Value),
            .Icon = WorkspaceUi.FileIcon(item.Key.Name, False), .Metric = FileDownloader.FormatSizeBinary(item.Key.Bytes, 1)}
        If queued.Contains(item.Key.Id) Then
            row.TagText = Language.GetText(If(checkDuplicates.Checked, "MegaDrive_SkippedQueued", "MegaDrive_AlreadyQueued"))
            row.Tone = "Gold"
        End If
        Return row
    End Function
End Class
