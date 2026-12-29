Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls

Partial Public Class AddLinks
    Implements IWorkspacePage

    Private inputView As WorkspaceDialog
    Private linkEditor As WC.TextBox
    Private inputProgress As WC.ProgressBar
    Private editorOffset As Integer = -1
    Private editorUndo As Boolean
    Private editorVersion As Integer

    Private Sub BuildInput(p As WorkspaceDialog) Implements IWorkspacePage.Build
        inputView = p
        AddHandler p.Ui.ThemeUpdated, Sub() preflightView?.SyncBrowserTheme(p.Options)
        p.Configure("Link", 1040, 734, 640, 480)
        p.Subheading(Language.GetText("AddLinks_StepInput"))
        p.Head.Children.Add(p.ActionButton(linkStegano.Text, Sub() linkStegano_LinkClicked(linkStegano, Nothing), "Outline", "Images", "OpenImage"))
        linkEditor = p.Identify(New WC.TextBox With {.Text = txtLinks.Text, .AcceptsReturn = True, .MaxLength = txtLinks.MaxLength,
            .VerticalContentAlignment = W.VerticalAlignment.Top, .TextWrapping = W.TextWrapping.Wrap, .Height = 166,
            .Padding = New W.Thickness(12, 10, 10, 8), .VerticalScrollBarVisibility = WC.ScrollBarVisibility.Auto}, "LinkEditor", Language.GetText("AddLinks_CueBanner"))
        Dim box As New WC.Grid()
        Dim hint = p.Note(Language.GetText("AddLinks_CueBanner"))
        hint.Margin = New W.Thickness(13, 11, 13, 0)
        hint.VerticalAlignment = W.VerticalAlignment.Top
        hint.IsHitTestVisible = False
        box.Children.Add(linkEditor)
        box.Children.Add(hint)
        Dim syncing As Boolean
        Dim updateHint As Action = Sub() hint.Visibility = If(linkEditor.Text.Length = 0, W.Visibility.Visible, W.Visibility.Collapsed)
        updateHint()
        AddHandler linkEditor.TextChanged, Sub(sender, args)
                                               updateHint()
                                               If syncing Then Return
                                               syncing = True
                                               Try
                                                   ' RichEdit normalizes line breaks. Preserve the position of the
                                                   ' actual WPF edit when adjacent masked rows look identical.
                                                   Dim offset = If(args.Changes.Count = 0, linkEditor.CaretIndex, args.Changes.Min(Function(c) c.Offset))
                                                   editorOffset = linkEditor.Text.Substring(0, Math.Min(offset, linkEditor.Text.Length)).Replace(vbCr, "").Length
                                                   editorUndo = args.UndoAction = WC.UndoAction.Undo OrElse args.UndoAction = WC.UndoAction.Redo
                                                   Select Case args.UndoAction
                                                       Case WC.UndoAction.Undo : editorVersion = Math.Max(0, editorVersion - 1)
                                                       Case WC.UndoAction.Merge
                                                       Case Else : editorVersion += 1
                                                   End Select
                                                   txtLinks.Text = linkEditor.Text
                                               Finally
                                                   editorOffset = -1
                                                   editorUndo = False
                                                   syncing = False
                                               End Try
                                           End Sub
        AddHandler txtLinks.TextChanged, Sub()
                                             If syncing OrElse linkEditor.Text.Replace(vbCr, "") = txtLinks.Text.Replace(vbCr, "") Then Return
                                             syncing = True
                                             Try
                                                 linkEditor.Text = txtLinks.Text
                                                 linkEditor.CaretIndex = linkEditor.Text.Length
                                                 linkEditor.ScrollToEnd()
                                                 editorVersion = 0
                                                 _hiddenHistory.Clear()
                                                 RememberHiddenState()
                                             Finally
                                                 syncing = False
                                             End Try
                                         End Sub
        AddHandler txtLinks.ReadOnlyChanged, Sub() linkEditor.IsReadOnly = txtLinks.ReadOnly
        _hiddenHistory.Clear()
        RememberHiddenState()
        inputProgress = p.Identify(New WC.ProgressBar With {.Height = 4}, "InspectionMeter")
        Dim count = p.BoundNote(lblLinkCount, "LinkCount")
        Dim caption = p.Note(Language.GetText("AddLinks_InputHint"))
        p.Stack.Children.Add(p.Card("", caption, box, count, inputProgress))
        Dim identities = p.Choice(downloadIdentity)
        AddHandler identities.DropDownOpened, Sub() LoadDownloadIdentities(previewMegaAccountEmail)
        Dim path = p.Entry(txtRuta)
        Dim browse = p.BoundButton(btnExaminar, Sub() btnExaminar_Click(btnExaminar, EventArgs.Empty))
        Dim flags = p.Inline(p.Toggle(chkStartDownload), p.Toggle(chkCrearDirectorio), p.Toggle(chkUnZip))
        Dim password = p.Secret(txtPassword)
        password.ToolTip = MsgPasswordZip()
        Dim passwordRow = p.Pair(p.Note(lblPassword.Text.TrimEnd(":"c), False), password, 0.22)
        Dim toggle As Action = Sub() passwordRow.Visibility = If(chkUnZip.Checked, W.Visibility.Visible, W.Visibility.Collapsed)
        AddHandler chkUnZip.CheckedChanged, Sub() toggle()
        toggle()
        p.Stack.Children.Add(p.Card(OpcionesPaquete.Text,
            p.Pair(p.Note(Label2.Text.TrimEnd(":"c), False), p.Entry(txtNombre), 0.22),
            p.Pair(p.Note(Label1.Text.TrimEnd(":"c), False), p.Trailing(path, browse), 0.22),
            p.Pair(p.Note(Language.GetText("DownloadIdentity"), False), identities, 0.22), flags, passwordRow))
        p.EscapeCommand = Sub() Close()
        p.EnterCommand = Sub() ShowSelectionPage()
        Dim watch = p.FooterButton(btnWatchOnline.Text, Sub() btnWatchOnline_Click(btnWatchOnline, EventArgs.Empty), name:="Watch")
        watch.ToolTip = MsgVerOnline()
        p.FooterButton(addLinksCancel.Text, p.EscapeCommand, name:="CancelInput")
        Dim submit = p.FooterButton(btnAgregar.Text, p.EnterCommand, True, "SelectFiles")
        AddHandler btnWatchOnline.EnabledChanged, Sub() watch.IsEnabled = btnWatchOnline.Enabled
        AddHandler btnAgregar.EnabledChanged, Sub() submit.IsEnabled = btnAgregar.Enabled
        AddHandler p.Ui.Root.SizeChanged, Sub()
                                             linkEditor.Height = Math.Max(105, Math.Min(288, p.Ui.Root.ActualHeight - 521))
                                             p.Head.Children(0).SetValue(W.FrameworkElement.MaxWidthProperty, Math.Max(145.0, p.Ui.Root.ActualWidth * 0.37))
                                         End Sub
        SyncInputMeter()
        ShowIdentityNotice()
    End Sub

    Private Sub SyncInputMeter()
        If inputProgress Is Nothing Then Return
        inputProgress.Visibility = If(String.IsNullOrWhiteSpace(txtLinks.Text), W.Visibility.Collapsed, W.Visibility.Visible)
        inputProgress.Maximum = Math.Max(1, preflightProgressBar.Maximum)
        inputProgress.Value = preflightProgressBar.Value
        inputProgress.IsIndeterminate = preflightProgressBar.Style = ProgressBarStyle.Marquee
    End Sub

    Private Sub FocusInput(Optional targetPath As Boolean = False)
        If inputView Is Nothing Then
            If targetPath Then txtRuta.Focus() Else txtLinks.Focus()
        ElseIf targetPath Then
            DirectCast(inputView.Ui.Root.FindName("txtRuta"), WC.TextBox).Focus()
        Else
            linkEditor.Focus()
        End If
    End Sub
End Class
