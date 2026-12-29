Option Explicit On

Partial Public Class PropiedadesDescarga
    Implements IWorkspacePage

    Private Sub BuildProperties(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Detail", 782, 680, 540, 460)
        Dim path = p.Entry(txtRuta)
        Dim browse = p.BoundButton(btnExaminar, Sub() btnExaminar_Click(btnExaminar, EventArgs.Empty))
        Dim limit = p.Toggle(chkLimitarVelocidad)
        Dim password = p.Secret(txtPassword)
        password.ToolTip = MsgPasswordZip()
        p.Stack.Children.Add(p.Card(GroupBox1.Text, p.Row(Label2.Text, p.Entry(txtNombre)),
            p.Row(Label1.Text, path, browse), p.Row(Label3.Text, p.Note(txtTamano.Text)),
            p.Row(Label4.Text, p.Entry(txtMD5)), p.Row(Label5.Text, p.Entry(txtUrl))))
        Dim info = GroupBox2.Controls.OfType(Of Label)().FirstOrDefault(Function(label) label.Text = Language.GetText("MegaAccount_AnonymousSpeedLimit"))
        p.Stack.Children.Add(p.Card(GroupBox2.Text, p.Pair(limit, p.Trailing(p.Entry(txtLimiteVelocidad), p.Note(Label15.Text)), 0.43),
            If(info Is Nothing, Nothing, p.Note(info.Text)), p.Toggle(chkUnZip), p.Row(lblPassword.Text, password),
            p.ActionButton(LinkLabel1.Text, Sub() LinkLabel1_Click(LinkLabel1, EventArgs.Empty), "", "Issue")))
        p.EscapeCommand = Sub() btnCancelar_Click(btnCancelar, EventArgs.Empty)
        p.EnterCommand = Sub() btnGuardar_Click(btnGuardar, EventArgs.Empty)
        p.FooterButton(btnCancelar.Text, p.EscapeCommand, name:="CancelProperties")
        p.FooterButton(btnGuardar.Text, p.EnterCommand, True, "SaveProperties")
    End Sub
End Class
