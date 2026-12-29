Imports System.Drawing
Imports System.Windows.Forms

''' <summary>
''' F5:启动时询问是否注册 mega:// 协议。必须提供"是 / 否 / 不再提示"三个选项,
''' 系统 MessageBox 的三按钮文案无法满足,因此使用自定义小窗体。
''' </summary>
Public NotInheritable Class MegaProtocolPromptForm
    Inherits Form

    Public Enum PromptChoice
        Register
        Skip
        NeverAsk
    End Enum

    Private _choice As PromptChoice = PromptChoice.Skip

    Public ReadOnly Property Choice As PromptChoice
        Get
            Return _choice
        End Get
    End Property

    Public Sub New()
        Me.Text = Language.GetText("MegaProtocol_PromptTitle")
        Me.StartPosition = FormStartPosition.CenterParent
        Me.FormBorderStyle = FormBorderStyle.FixedDialog
        Me.MaximizeBox = False
        Me.MinimizeBox = False
        Me.ShowInTaskbar = False
        UiStyles.InitializeForm(Me)
        Me.ClientSize = New Size(520, 190)

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .Padding = New Padding(16), .ColumnCount = 1, .RowCount = 2}
        UiStyles.SetRole(layout, UiStyles.Role.Surface)
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))

        Dim message As New Label With {.Text = Language.GetText("MegaProtocol_PromptText"), .Dock = DockStyle.Fill, .AutoSize = False}
        UiStyles.SetRole(message, UiStyles.Role.BodyText)
        layout.Controls.Add(message, 0, 0)

        Dim buttons As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.RightToLeft, .AutoSize = True, .WrapContents = False}
        UiStyles.SetRole(buttons, UiStyles.Role.Surface)
        Dim yes As New CommandButton With {.Text = Language.GetText("MegaProtocol_Yes"), .AutoSize = True, .MinimumSize = New Size(90, 32), .Margin = New Padding(8, 0, 0, 0)}
        Dim no As New CommandButton With {.Text = Language.GetText("MegaProtocol_No"), .AutoSize = True, .MinimumSize = New Size(90, 32), .Margin = New Padding(8, 0, 0, 0)}
        Dim never As New CommandButton With {.Text = Language.GetText("MegaProtocol_DontAskAgain"), .AutoSize = True, .MinimumSize = New Size(90, 32), .Margin = New Padding(8, 0, 0, 0)}
        UiStyles.SetRole(yes, UiStyles.Role.PrimaryButton)
        UiStyles.SetRole(no, UiStyles.Role.SecondaryButton)
        UiStyles.SetRole(never, UiStyles.Role.SecondaryButton)
        buttons.Controls.Add(yes)
        buttons.Controls.Add(no)
        buttons.Controls.Add(never)
        layout.Controls.Add(buttons, 0, 1)
        Me.Controls.Add(layout)
        Me.AcceptButton = yes
        Me.CancelButton = no
        AddHandler yes.Click, Sub() Finish(PromptChoice.Register)
        AddHandler no.Click, Sub() Finish(PromptChoice.Skip)
        AddHandler never.Click, Sub() Finish(PromptChoice.NeverAsk)
        ThemeManager.ApplyTheme(Me)
    End Sub

    Private Sub Finish(choice As PromptChoice)
        _choice = choice
        Me.DialogResult = DialogResult.OK
        Me.Close()
    End Sub

    Public Shared Function ShowPrompt(owner As Form) As PromptChoice
        Using dialog As New MegaProtocolPromptForm()
            WorkspaceDialog.Prepare(dialog, owner)
            If owner IsNot Nothing AndAlso owner.IsHandleCreated AndAlso owner.Visible Then
                dialog.ShowDialog(owner)
            Else
                dialog.ShowDialog()
            End If
            Return dialog.Choice
        End Using
    End Function
End Class
