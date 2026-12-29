Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls

Partial Friend NotInheritable Class MegaDriveSubscriptionSettingsForm
    Implements IWorkspacePage

    Private Sub BuildSubscription(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Follow", 790, If(isPublic, 660, 535), 555, 390)
        p.Subheading(original.Caption)
        Dim browse = p.ActionButton(Language.GetText("Browse"), Sub() BrowseDestination(Me, EventArgs.Empty), "Outline", "Folder", "Browse")
        p.Stack.Children.Add(p.Card(destination.AccessibleName, p.Trailing(p.Entry(destination, "SubscriptionDestination"), browse),
            If(isPublic, p.Note(Language.GetText("DriveSubscription_IncludesSubfolders")), Nothing),
            p.Row(extensions.AccessibleName, p.Entry(extensions, "SubscriptionExtensions"))))
        Dim inputs As New List(Of W.FrameworkElement) From {
            p.Pair(p.Toggle(daily, "Daily"), p.TimeField(checkTime, "CheckTime"), 0.6),
            p.Row(Language.GetText("DriveSubscription_QueueMode"), ModeChoice(p, review, automatic, "QueueMode"))}
        If isPublic Then
            inputs.Add(p.Row(identity.AccessibleName, p.Choice(identity, "DownloadIdentity")))
            If preview IsNot Nothing Then
                Dim future = includeExisting.Parent.Controls.OfType(Of RadioButton)().First(Function(item) item IsNot includeExisting)
                inputs.Add(p.Row(Language.GetText("DriveSubscription_InitialHandling"), ModeChoice(p, future, includeExisting, "InitialHandling")))
                inputs.Add(p.BoundNote(summary, "PreviewSummary"))
            Else
                inputs.Add(p.Note(Language.GetText("DriveSubscription_IdentityChangeHint")))
            End If
        End If
        p.Stack.Children.Add(p.Card(Nothing, inputs.ToArray()))
        p.FooterButton(Language.GetText("Cancel"), Sub() Close(), name:="Cancel")
        p.FooterCommand(save, "SaveSubscription", True)
        p.EscapeCommand = Sub() Close()
        p.EnterCommand = AddressOf save.InvokeFromWorkspace
    End Sub

    Private Shared Function ModeChoice(p As WorkspaceDialog, first As RadioButton, second As RadioButton, id As String) As WC.ComboBox
        Dim field = p.Identify(New WC.ComboBox With {.ItemsSource = {first.Text, second.Text}, .SelectedIndex = If(second.Checked, 1, 0)}, id)
        field.ToolTip = field.SelectedItem
        AddHandler field.SelectionChanged, Sub()
                                               If field.SelectedIndex < 0 Then Return
                                               Dim target = If(field.SelectedIndex = 0, first, second)
                                               target.Checked = True
                                               field.ToolTip = field.SelectedItem
                                           End Sub
        Return field
    End Function
End Class

Partial Friend NotInheritable Class MegaDriveSubscriptionsForm
    Implements IWorkspacePage

    Private workspaceFolders As WorkspaceRows
    Private workspaceReports As WorkspaceRows
    Private workspaceRemove As WC.Button
    Private workspaceOpenLocal As WC.Button
    Private workspaceFolderHint As WC.TextBlock

    Private Sub BuildReports(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Follow", 1030, 740, 720, 475)
        p.Head.Children.Add(p.Command(defaults, "SubscriptionDefaults"))
        workspaceRemove = p.Command(remove, "Unsubscribe")
        workspaceOpenLocal = p.Command(openLocal, "OpenLocal")
        Dim source = p.Trailing(p.Choice(accounts, "SubscriptionSource"), p.Command(refreshButton, "RefreshSubscriptions"))
        p.AddBand(p.Toolbar(source, p.Inline(p.Command(edit, "EditSubscription"), workspaceRemove,
            p.Command(checkFolder, "CheckFolder"), p.Command(checkAll, "CheckAll")), 244))
        workspaceFolders = New WorkspaceRows(p, "SubscriptionFolders", folders.AccessibleName, AddressOf FolderRow,
            activate:=Sub(i) edit.InvokeFromWorkspace())
        workspaceFolders.CurrentChanged = Sub(i)
                                              If Not loadingRows AndAlso i < folders.Rows.Count Then folders.CurrentCell = folders.Rows(i).Cells(0)
                                          End Sub
        Dim folderPanel As New WC.Grid With {.Margin = New W.Thickness(0, 8, 0, 0)}
        folderPanel.Children.Add(p.TableFrame(workspaceFolders))
        workspaceFolderHint = p.BoundNote(status, "EmptySubscriptions")
        workspaceFolderHint.MaxWidth = 520
        workspaceFolderHint.TextAlignment = W.TextAlignment.Center
        workspaceFolderHint.Margin = New W.Thickness(14)
        workspaceFolderHint.IsHitTestVisible = False
        folderPanel.Children.Add(workspaceFolderHint)
        p.AddBand(folderPanel, 0.44)
        Dim heading = p.Note(report.AccessibleName, False)
        heading.FontSize = 15
        heading.MaxHeight = 42
        heading.TextTrimming = W.TextTrimming.CharacterEllipsis
        heading.ToolTip = heading.Text
        heading.FontWeight = W.FontWeights.SemiBold
        Dim identityLabel = p.BoundNote(identityDetail, "SubscriptionIdentity")
        identityLabel.TextWrapping = W.TextWrapping.NoWrap
        identityLabel.TextTrimming = W.TextTrimming.CharacterEllipsis
        AddHandler identityDetail.TextChanged, Sub() identityLabel.ToolTip = identityDetail.Text
        Dim bar = p.Toolbar(p.Pair(heading, identityLabel, 0.43), p.Inline(workspaceOpenLocal,
            p.Command(selectPending, "SelectPending"), p.Command(clear, "ClearSelection")), 302)
        bar.Margin = New W.Thickness(1, 9, 0, 7)
        p.AddBand(bar)
        workspaceReports = New WorkspaceRows(p, "SubscriptionFiles", report.AccessibleName, AddressOf FileRow,
            Sub(i, value) SetReportCheck(report, New DataGridViewCellValueEventArgs(0, i) With {.Value = value}))
        workspaceReports.CurrentChanged = Sub(i)
                                              If Not loadingRows AndAlso i < report.RowCount Then report.CurrentCell = report.Rows(i).Cells(2)
                                          End Sub
        p.AddBand(p.TableFrame(workspaceReports), 0.56)
        p.StatusFrom(status)
        p.EscapeCommand = Sub() Close()
        p.FooterButton(dismiss.Text, p.EscapeCommand, name:="CloseSubscriptions")
        p.FooterCommand(queue, "QueueReport", True)
        workspaceFolders.Reset(folders.Rows.Count, folders.CurrentCellAddress.Y)
        workspaceReports.Reset(reportRows.Count, report.CurrentCellAddress.Y)
        RefreshSubscriptionPage()
    End Sub

    Private Function FolderRow(index As Integer) As WorkspaceRows.Row
        Dim source = folders.Rows(index)
        Dim subInfo = DirectCast(source.Tag, MegaDriveSubscription)
        Return New WorkspaceRows.Row With {.Title = subInfo.Caption, .Subtitle = subInfo.Destination, .Icon = "Folder",
            .Metric = folders.Columns(3).HeaderText & "  " & CStr(source.Cells(3).Value),
            .Detail = folders.Columns(2).HeaderText & "  " & CStr(source.Cells(2).Value),
            .TagText = CStr(source.Cells(4).Value), .Tone = If(subInfo.LastError = 0, "Muted", "Danger"),
            .Hint = source.Cells(4).ToolTipText}
    End Function

    Private Function FileRow(index As Integer) As WorkspaceRows.Row
        Dim item = reportRows(index)
        Dim file = item.File
        Dim row As New WorkspaceRows.Row With {.Title = ReportPath(file), .Subtitle = If(PublicSource, "", item.Subscription.Caption),
            .Icon = WorkspaceUi.FileIcon(file.Name, False), .Metric = FileDownloader.FormatSizeBinary(file.Bytes, 1),
            .Detail = If(file.Updated, updatedText, newText), .Hint = item.Subscription.Destination}
        Select Case file.Status
            Case MegaDriveSubscriptionFileState.PendingReview
                row.Checked = checkedFiles.Contains((item.Subscription.Folder, file.Handle))
                row.TagText = pendingText
                row.Tone = "Gold"
            Case MegaDriveSubscriptionFileState.Queued
                row.TagText = queuedText
                row.Tone = "Blue"
            Case MegaDriveSubscriptionFileState.Downloaded
                row.TagText = downloadedText
                row.Tone = "Green"
        End Select
        Return row
    End Function

    Private Sub RefreshSubscriptionPage()
        If workspaceReports Is Nothing OrElse loadingRows Then Return
        workspaceFolders.IsEnabled = Not busy
        workspaceReports.IsEnabled = Not busy
        workspaceRemove.Visibility = If(PublicSource, W.Visibility.Visible, W.Visibility.Collapsed)
        workspaceOpenLocal.Visibility = workspaceRemove.Visibility
        workspaceFolderHint.Visibility = If(folders.Rows.Count = 0, W.Visibility.Visible, W.Visibility.Collapsed)
        workspaceFolders.SelectIndex(folders.CurrentCellAddress.Y)
        workspaceReports.SelectIndex(report.CurrentCellAddress.Y)
        workspaceReports.RefreshChecks()
    End Sub
End Class
