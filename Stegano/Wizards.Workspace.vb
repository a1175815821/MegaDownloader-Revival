Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls

Namespace Stegano
    Friend Module WizardFields
        ' Text drags are handled by the editor. Only handle a file drop after
        ' checking its target, so dropping on the output never rewrites the input.
        Friend Sub BindDrop(p As WorkspaceDialog, input As TextBox, Optional output As TextBox = Nothing, Optional target As W.FrameworkElement = Nothing)
            p.Ui.Root.AllowDrop = True
            Dim drag As W.DragEventHandler = Sub(sender, args)
                                                  If Not args.Data.GetDataPresent(W.DataFormats.FileDrop) Then Return
                                                  args.Handled = True
                                                  args.Effects = W.DragDropEffects.None
                                                  Dim files = TryCast(args.Data.GetData(W.DataFormats.FileDrop), String())
                                                  If files Is Nothing OrElse files.Length = 0 OrElse (args.AllowedEffects And W.DragDropEffects.Copy) = 0 Then Return
                                                  Dim toOutput = target IsNot Nothing AndAlso target.IsAncestorOf(TryCast(args.OriginalSource, W.DependencyObject))
                                                  Dim allowed = If(output Is Nothing OrElse toOutput, {".jpg"}, {".jpg", ".png", ".bmp", ".gif"})
                                                  If Not files.All(Function(f) allowed.Contains(IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)) Then Return
                                                  args.Effects = W.DragDropEffects.Copy
                                                  If args.RoutedEvent Is W.DragDrop.PreviewDropEvent AndAlso files.All(Function(f) IO.File.Exists(f)) Then
                                                      Dim field = If(toOutput, output, input)
                                                      field.Text = files(0)
                                                  End If
                                              End Sub
            AddHandler p.Ui.Root.PreviewDragOver, drag
            AddHandler p.Ui.Root.PreviewDragEnter, drag
            AddHandler p.Ui.Root.PreviewDrop, drag
        End Sub
    End Module

    Partial Public Class SteganoWizardLoad
        Implements IWorkspacePage

        Private Sub BuildRead(p As WorkspaceDialog) Implements IWorkspacePage.Build
            p.Configure("Images", 742, 510, 520, 365)
            p.Subheading(gbImage.Text)
            p.HelpAction(AddressOf HelpButtonPressed)
            p.Stack.Children.Add(p.Card(gbImage.Text, p.Note(lbImage.Text),
                p.Trailing(p.Entry(txtImageInput), p.BoundButton(btImageInput, Sub() btImageInput_Click(btImageInput, EventArgs.Empty)))))
            p.Stack.Children.Add(p.Card(gbPassword.Text, p.Row(lbPasswordTxt.Text, p.Secret(txtPassword)), p.Note(lbPassword.Text)))
            p.Notice(lbIntro.Text)
            p.EscapeCommand = Sub()
                                  If btCancel.Enabled Then Close()
                              End Sub
            p.FooterBound(btCancel, p.EscapeCommand)
            p.FooterBound(btLoad, Sub() btLoad_Click(btLoad, EventArgs.Empty), True)
            BindDrop(p, txtImageInput)
        End Sub
    End Class

    Partial Public Class SteganoWizardSave
        Implements IWorkspacePage

        Private Sub BuildWrite(p As WorkspaceDialog) Implements IWorkspacePage.Build
            p.Configure("Images", 820, 760, 558, 400)
            p.HelpAction(AddressOf HelpButtonPressed)
            Dim visible = p.Toggle(chkVisibleLinks)
            visible.ToolTip = MsgVisibleLinksHelp()
            Dim explain = p.ActionButton(Language.GetText("Note"), Sub() helpVisibleLinks_Click(helpVisibleLinks, EventArgs.Empty), "Action", "Info")
            p.Stack.Children.Add(p.Card(lbLinks.Text, p.Entry(txtLinks, linesHeight:=100), p.Inline(visible, explain)))
            Dim input = p.Trailing(p.Entry(txtImageInput), p.BoundButton(btImageInput, Sub() btImageInput_Click(btImageInput, EventArgs.Empty)))
            Dim output = p.Trailing(p.Entry(txtImageOutput), p.BoundButton(btImageOutput, Sub() btImageOutput_Click(btImageOutput, EventArgs.Empty)))
            p.Stack.Children.Add(p.Card(Nothing, p.Note(lbImage.Text), p.Pair(p.Note(lbImageInput.Text.TrimEnd(":"c), False), input, 0.22),
                p.Pair(p.Note(lbImageOutput.Text.TrimEnd(":"c), False), output, 0.22)))
            p.Stack.Children.Add(p.Card(gbPassword.Text, p.Pair(p.Row(lbQuality.Text, p.Entry(txtQuality)), p.Row(lbPasswordTxt.Text, p.Secret(txtPassword))),
                p.Note(lbPassword.Text)))
            p.Notice(lbIntro.Text)
            p.EscapeCommand = Sub()
                                  If btCancel.Enabled Then Close()
                              End Sub
            p.FooterBound(btCancel, p.EscapeCommand)
            p.FooterBound(btSave, Sub() btSave_Click(btSave, EventArgs.Empty), True)
            BindDrop(p, txtImageInput, txtImageOutput, output)
        End Sub
    End Class
End Namespace
