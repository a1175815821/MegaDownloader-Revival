Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WM = System.Windows.Media

''' <summary>One WPF message surface for the workspace and its nested dialogs.
''' A close or Escape always takes the non-destructive path. Native message
''' boxes remain available to the classic desktop and ownerless background work.</summary>
Friend NotInheritable Class WorkspacePrompt
    Inherits Form
    Implements IWorkspacePage

    Private ReadOnly message As String
    Private ReadOnly buttons As MessageBoxButtons
    Private ReadOnly symbol As MessageBoxIcon
    Private ReadOnly helpTarget As String
    Private ReadOnly acceptText As String
    Private ReadOnly cancelText As String
    Private ReadOnly updateReminder As Boolean
    Private ReadOnly dismiss As DialogResult

    Friend Sub New(content As String, caption As String, choices As MessageBoxButtons, symbol As MessageBoxIcon,
                   Optional helpTarget As String = Nothing, Optional accept As String = Nothing, Optional cancel As String = Nothing,
                   Optional reminder As Boolean = False)
        Text = caption
        ThemeManager.ApplyTheme(Me)
        Name = "WorkspacePrompt"
        StartPosition = FormStartPosition.CenterParent
        ShowInTaskbar = False
        MinimizeBox = False
        message = If(content, "")
        buttons = choices
        Me.symbol = symbol
        Me.helpTarget = helpTarget
        acceptText = accept
        cancelText = cancel
        updateReminder = reminder
        dismiss = If(buttons = MessageBoxButtons.OK, DialogResult.OK,
                     If(buttons = MessageBoxButtons.YesNo OrElse reminder, DialogResult.No, DialogResult.Cancel))
    End Sub

    Public Shared Function Ask(owner As IWin32Window, content As String, caption As String,
                               Optional choices As MessageBoxButtons = MessageBoxButtons.OK,
                               Optional symbol As MessageBoxIcon = MessageBoxIcon.None,
                               Optional defaultButton As MessageBoxDefaultButton = MessageBoxDefaultButton.Button1,
                               Optional options As MessageBoxOptions = 0, Optional helpTarget As String = Nothing,
                               Optional keyword As String = Nothing) As DialogResult
        Dim parent = TryCast(owner, Control)
        If parent IsNot Nothing AndAlso Not parent.InvokeRequired AndAlso Not parent.IsDisposed AndAlso WorkspaceDialog.OptionsFor(parent) IsNot Nothing Then
            Using prompt As New WorkspacePrompt(content, caption, choices, symbol, helpTarget)
                Return prompt.Present(parent.FindForm())
            End Using
        End If
        If helpTarget IsNot Nothing Then Return MessageBox.Show(content, caption, choices, symbol, defaultButton, options, helpTarget, keyword)
        If owner Is Nothing OrElse (parent IsNot Nothing AndAlso (parent.IsDisposed OrElse parent.InvokeRequired)) Then
            Return MessageBox.Show(content, caption, choices, symbol, defaultButton, options)
        End If
        Return MessageBox.Show(owner, content, caption, choices, symbol, defaultButton, options)
    End Function

    Public Shared Function UpdateChoice(owner As Main, content As String, caption As String) As DialogResult
        If Not owner.ModernDesktop Then Return MessageBox.Show(owner, content & vbNewLine & Language.GetText("Update prompt hint"), caption, MessageBoxButtons.YesNoCancel)
        Using prompt As New WorkspacePrompt(content, caption, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information, reminder:=True)
            Return prompt.Present(owner)
        End Using
    End Function

    Private Function Present(parent As Form) As DialogResult
        WorkspaceDialog.Prepare(Me, parent)
        If parent IsNot Nothing AndAlso parent.Visible Then Return ShowDialog(parent)
        Return ShowDialog()
    End Function

    Private Sub Finish(result As DialogResult)
        Me.DialogResult = result
        Close()
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        ' WinForms normally converts the caption X into Cancel. For a Yes/No
        ' prompt this could otherwise be mistaken for consent by older callers.
        If DialogResult = DialogResult.None OrElse (DialogResult = DialogResult.Cancel AndAlso Not explicitlyChosen) Then DialogResult = dismiss
        MyBase.OnFormClosing(e)
    End Sub

    Private explicitlyChosen As Boolean

    Private Sub AddChoice(p As WorkspaceDialog, caption As String, result As DialogResult, primary As Boolean)
        p.FooterButton(caption, Sub()
                                    explicitlyChosen = True
                                    Finish(result)
                                End Sub, primary, "Choose" & result.ToString())
    End Sub

    Private Sub BuildMessage(p As WorkspaceDialog) Implements IWorkspacePage.Build
        Dim warning = symbol = MessageBoxIcon.Warning OrElse symbol = MessageBoxIcon.Error
        Dim width = If(updateReminder, 650, If(message.Length > 425, 680, 542))
        Dim textBlock = p.Identify(New WC.TextBox With {.Text = message, .IsReadOnly = True, .IsUndoEnabled = False,
            .TextWrapping = W.TextWrapping.Wrap, .Height = Double.NaN, .FontSize = 14, .VerticalContentAlignment = W.VerticalAlignment.Center,
            .Padding = New W.Thickness(4, 5, 4, 5), .Background = WM.Brushes.Transparent, .BorderBrush = WM.Brushes.Transparent,
            .VerticalScrollBarVisibility = WC.ScrollBarVisibility.Auto}, "PromptText", Text)
        p.AddBand(textBlock, 1)
        textBlock.Measure(New W.Size(width - 92, Double.PositiveInfinity))
        p.Configure(If(warning, "Issue", "Info"), width, Math.Min(590, Math.Max(258, CInt(textBlock.DesiredSize.Height) + 211)), 416, 228)
        If warning Then p.Ui.Find(Of W.Shapes.Path)("PageGlyph").Stroke = p.Ui.Brush(If(symbol = MessageBoxIcon.Warning, "Gold", "Danger"))
        If Not String.IsNullOrEmpty(helpTarget) Then
            p.Head.Children.Add(p.ActionButton(Language.GetText("Terms of use"), Sub() Help.ShowHelp(Me, helpTarget), "Outline", "Link", "Terms"))
        End If
        Select Case buttons
            Case MessageBoxButtons.OK
                AddChoice(p, Language.GetText("Studio_OK"), DialogResult.OK, True)
            Case MessageBoxButtons.OKCancel
                AddChoice(p, If(cancelText, Language.GetText("Cancel")), DialogResult.Cancel, acceptText IsNot Nothing)
                AddChoice(p, If(acceptText, Language.GetText("Studio_OK")), DialogResult.OK, acceptText Is Nothing)
            Case Else
                If buttons = MessageBoxButtons.YesNoCancel Then AddChoice(p, Language.GetText(If(updateReminder, "Studio_SkipRelease", "Cancel")), DialogResult.Cancel, False)
                AddChoice(p, Language.GetText(If(updateReminder, "Studio_RemindLater", "MegaProtocol_No")), DialogResult.No, False)
                AddChoice(p, Language.GetText(If(updateReminder, "Update", "MegaProtocol_Yes")), DialogResult.Yes, True)
        End Select
        p.EscapeCommand = Sub() Finish(dismiss)
        p.EnterCommand = p.EscapeCommand
        AddHandler Shown, Sub() p.Ui.Button("Choose" & dismiss.ToString()).Focus()
    End Sub
End Class
