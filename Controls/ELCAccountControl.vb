Public Partial Class ELCAccountControl
	Inherits System.Windows.Forms.UserControl
	
	Public Const PASSWORDDEFECTO As String = "*****"
	Private Const PREFIX_MAIN_ACCOUNT As String = "[*] "
	
	Public Config As Configuracion
	Private ELCAccountH As ELCAccountHelper
	Private t As ToolTip
    Private gridHeaderFont As Font
	
	
	
	Public Sub New()
		' The Me.InitializeComponent call is required for Windows Forms designer support.
		Me.InitializeComponent()
        ' 设计器按 615 逻辑像素排版。125% 缩放下两组内容比页面更宽，底部按钮也
        ' 落在可见高度之外——宽度按页面重排，纵向不足时由滚动条补齐。
        AutoScroll = True
        ' 固定 96px 的按钮在罗/俄语下会裁掉“Add new”。按钮按文字自适应，
        ' 位置不变，组内仍有 24px 间隔。
        btnELCAccountAddNew.AutoSize = True
        btnELCAccountModify.AutoSize = True
        btnELCAccountDelete.AutoSize = True
        ' 键盘顺序：账号列表 → 别名 → 网址 → 账号 → 密钥 → 默认/显示密码 →
        ' 增删改按钮 → 帮助链接。设计器的 TabIndex 会把网址排到最后。
        Dim tabOrder As Control() = {dgELCUsers, txtELCAccountAlias, txtELCAccountURL, txtELCAccountUser,
                                     txtELCAccountKey, chkELCAccountMain, chkELCAccountShowPassword,
                                     btnELCAccountAddNew, btnELCAccountModify, btnELCAccountDelete,
                                     lklELCAliasAccount, lklELCUrl, lklELCMainAccount, lklELCShowPassword}
        For index As Integer = 0 To tabOrder.Length - 1
            tabOrder(index).TabIndex = index
        Next
        GroupBox8.TabIndex = 0
        GroupBox9.TabIndex = 1
        AddHandler Disposed, Sub()
                                 Cerrar()
                                 If gridHeaderFont IsNot Nothing Then gridHeaderFont.Dispose()
                                 If t IsNot Nothing Then t.Dispose()
                             End Sub

	End Sub

    Private layingOutSections As Boolean

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        LayoutSections()
    End Sub

    Private Sub LayoutSections()
        If layingOutSections OrElse GroupBox8 Is Nothing OrElse GroupBox9 Is Nothing OrElse GroupBox10 Is Nothing Then Return
        layingOutSections = True
        Try
            Dim margin As Integer = GroupBox8.Left
            Dim gap As Integer = Math.Max(0, GroupBox9.Left - GroupBox8.Right)
            Dim width As Integer = ClientSize.Width - margin * 2
            If width <= 0 Then Return
            GroupBox10.Width = width
            lblInfoELC.MaximumSize = New Size(Math.Max(50, width - lblInfoELC.Left * 2), 0)
            Dim detailWidth As Integer = GroupBox9.Width
            Dim listWidth As Integer = width - detailWidth - gap
            If listWidth >= 120 Then
                GroupBox8.Width = listWidth
                GroupBox9.Left = margin + width - detailWidth
            Else
                GroupBox8.Width = 120
                GroupBox9.Left = GroupBox8.Right + gap
            End If
            dgELCUsers.Width = Math.Max(40, GroupBox8.ClientSize.Width - dgELCUsers.Left * 2)
        Finally
            layingOutSections = False
        End Try
    End Sub
	
	Public Sub Cerrar
        If ELCAccountH IsNot Nothing Then
            ELCAccountH.Dispose()
            ELCAccountH = Nothing
        End If
	End Sub
	
	Public Sub SaveToConfig(byref Config As Configuracion)
        If ELCAccountH IsNot Nothing Then ELCAccountH.SaveToConfig(Config)
	End Sub
	
	
	
	public Sub CargarDatos
		' SEL Accounts
		If Config IsNot Nothing Then 
			If ELCAccountH IsNot Nothing Then
				Try
					ELCAccountH.Dispose()
				Catch
				End Try
				ELCAccountH = Nothing
			End If
			ELCAccountH = New ELCAccountHelper(Config)
			dgELCUsers.BackgroundColor = ThemeManager.GetColor("AltBack")
			With dgELCUsers.ColumnHeadersDefaultCellStyle
				.BackColor = ThemeManager.GetColor("ControlBack")
				.ForeColor = ThemeManager.GetColor("Fore")
                If gridHeaderFont Is Nothing Then gridHeaderFont = New Font(dgELCUsers.Font, FontStyle.Bold)
                .Font = gridHeaderFont
			End With
			With dgELCUsers.DefaultCellStyle
				.BackColor = ThemeManager.GetColor("Back")
				.ForeColor = ThemeManager.GetColor("Fore")
				.SelectionBackColor = ThemeManager.GetColor("Selection")
				.SelectionForeColor = ThemeManager.GetColor("SelectionFore")
			End With
			With dgELCUsers.AlternatingRowsDefaultCellStyle
				.BackColor = ThemeManager.GetColor("AltBack")
				.ForeColor = ThemeManager.GetColor("Fore")
				.SelectionBackColor = ThemeManager.GetColor("Selection")
				.SelectionForeColor = ThemeManager.GetColor("SelectionFore")
			End With
			dgELCUsers.GridColor = ThemeManager.GetColor("Border")
			dgELCUsers.EnableHeadersVisualStyles = False
			FillELCAccountDataGridView()
			dgELCUsers.ClearSelection()

			ELCAccountAction = ""
			txtELCAccountKey.Clear()
			txtELCAccountUser.Clear()
			txtELCAccountURL.Clear()
			txtELCAccountAlias.Clear()
			chkELCAccountShowPassword.Checked = False
			chkELCAccountMain.Checked = False
			txtELCAccountKey.Enabled = False
			txtELCAccountUser.Enabled = False
			txtELCAccountURL.Enabled = False
			txtELCAccountAlias.Enabled = False
			chkELCAccountShowPassword.Enabled = False
			chkELCAccountMain.Enabled = False
			btnELCAccountAddNew.Enabled = True
			btnELCAccountDelete.Enabled = False
			btnELCAccountModify.Enabled = False
			ELCURLBeingEdited = ""
			ELCAliasBeingEdited = ""
			Dim dbColumn2 As DataGridViewTextBoxColumn = CType(dgELCUsers.Columns(0), DataGridViewTextBoxColumn)
			dbColumn2.Name = "E-mail"
			dbColumn2.ReadOnly = True
			dbColumn2.Resizable = DataGridViewTriState.False
			dgELCUsers.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
			dgELCUsers.RowHeadersVisible = False
			dgELCUsers.ColumnHeadersVisible = False
			
			Translate()
		End If
		
	End Sub
	
	Private Sub Translate()
		
		Me.chkELCAccountShowPassword.Text = Language.GetText("Show password")
		
		Me.Label7.Text = Language.GetText("User") & ":"
		Me.btnELCAccountDelete.Text = Language.GetText("Delete")
		Me.btnELCAccountModify.Text = Language.GetText("Modify")
		Me.chkELCAccountMain.Text = Language.GetText("Main account")
		Me.Label3.Text = Language.GetText("Alias") & ":"
		Me.btnELCAccountAddNew.Text = Language.GetText("Add new")
		Me.lblELCUrl.Text = Language.GetText("URL") & ":"
		Me.GroupBox10.Text = Language.GetText("Information")
		Me.lblELCUrl.Text = Language.GetText("URL") & ":"
		Me.GroupBox8.Text =  Language.GetText("ELC Accounts") 
		Me.GroupBox9.Text = Language.GetText("ELC Account Info")
		Me.lblInfoELC.Text = Language.GetText("ELC Desc Info") 
		Me.lblELCApiKey.Text = Language.GetText("API-Key") & ":"
		
	End Sub
	
	Private Sub chkELCAccountShowPassword_CheckedChanged(sender As System.Object, e As System.EventArgs) Handles chkELCAccountShowPassword.CheckedChanged
		txtELCAccountKey.UseSystemPasswordChar = Not chkELCAccountShowPassword.Checked
	End Sub
	
	
	#Region "DataGridView SEL Accounts"
	
	
	
	Private ELCURLBeingEdited As String = ""
	Private ELCAliasBeingEdited As String = ""
	Private ELCAccountAction As String = ""
	Private fillingGrid As Boolean

	Private Sub FillELCAccountDataGridView()
		fillingGrid = True
		Try
		dgELCUsers.DataSource = ELCAccountH.GetAccounts.OrderBy(Function(c) As String
																Dim t As String
																If c.DefaultAccount Then
																	t = "A" & c.Alias
																Else
																	t = "Z" & c.Alias
																End If
																Return t
															End Function _
																).Select(Function(c As ELCAccountHelper.Account) New With { _
																.Email = If(c.DefaultAccount, PREFIX_MAIN_ACCOUNT, "") & c.Alias} _
																).ToList()
		Finally
			fillingGrid = False
		End Try
	
	End Sub
	
	
	Private Sub dgELCUsers_Paint(ByVal sender As Object, ByVal e As PaintEventArgs) Handles dgELCUsers.Paint
		Dim sndr As DataGridView = DirectCast(sender, DataGridView)
		
		If Config IsNot Nothing AndAlso sndr IsNot Nothing AndAlso sndr.Rows.Count = 0 Then
			' <-- if there are no rows in the DataGridView when it paints, then it will create your message

				Using emptyBrush As New SolidBrush(ThemeManager.GetColor("Fore"))
					Using f As New Font(dgELCUsers.Font.FontFamily, dgELCUsers.Font.Size, FontStyle.Italic)
                        e.Graphics.DrawString(Language.GetText("Account list empty"), f, emptyBrush, New PointF(55, 10))
					End Using
				End Using
		End If
	End Sub
	
	' 加载必须跟着“当前行”走：键盘上下键改选后如果仍显示上一个账号，
	' 点“修改”会把旧账号的数据写回去。仅鼠标点击的事件覆盖不到键盘改选。
	Private loadingAccountRow As Boolean

	Private Sub dgSELUsers_SelectionChanged(ByVal sender As Object, ByVal e As EventArgs) Handles dgELCUsers.SelectionChanged
		If fillingGrid OrElse loadingAccountRow OrElse dgELCUsers.SelectedCells.Count = 0 Then Return
		Dim rowIndex As Integer = dgELCUsers.SelectedCells(0).RowIndex
		If rowIndex < 0 Then Return
		loadingAccountRow = True
		Try
			' N-P3-1: in NEW mode (user pressed "Add new" and started typing) a mis-click
			' on the grid used to silently overwrite the five input boxes with the clicked
			' account's data and flip the button back to "Add new" — the half-entered
			' account was gone with no confirmation. Confirm when there is unsaved input;
			' with an empty form, leave NEW mode without a dialog.
			If ELCAccountAction = "NEW" Then
				If Not String.IsNullOrEmpty(txtELCAccountURL.Text) OrElse Not String.IsNullOrEmpty(txtELCAccountUser.Text) OrElse _
				   Not String.IsNullOrEmpty(txtELCAccountAlias.Text) OrElse Not String.IsNullOrEmpty(txtELCAccountKey.Text) Then
					If WorkspacePrompt.Ask(Me, Language.GetText("ELC discard new account confirm"), Language.GetText("Note"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> Windows.Forms.DialogResult.Yes Then
						' New mode has no current account row: keep the grid in the same state
						' Add new established instead of leaving the clicked row highlighted.
						dgELCUsers.ClearSelection()
						Return
					End If
				End If
			End If
			Dim aliasName As String = CStr(dgELCUsers.Rows(rowIndex).Cells(0).Value)

			If aliasName.StartsWith(PREFIX_MAIN_ACCOUNT) Then aliasName = aliasName.Substring(PREFIX_MAIN_ACCOUNT.Length)
			Dim account As ELCAccountHelper.Account = ELCAccountH.GetAccountDetailsByAlias(aliasName)
			If account IsNot Nothing Then
				txtELCAccountUser.Text = Criptografia.ToInsecureString(account.User)
				txtELCAccountAlias.Text = account.Alias
				txtELCAccountURL.Text = account.URL
				txtELCAccountKey.Text = PASSWORDDEFECTO
				ELCURLBeingEdited = txtELCAccountURL.Text
				ELCAliasBeingEdited = txtELCAccountAlias.Text
				chkELCAccountMain.Checked = account.DefaultAccount
				btnELCAccountAddNew.Enabled = True
				btnELCAccountDelete.Enabled = True
				btnELCAccountModify.Enabled = True
				ELCAccountAction = "EDIT"
				btnELCAccountAddNew.Text = Language.GetText("Add new")
				txtELCAccountKey.Enabled = True
				txtELCAccountUser.Enabled = True
				txtELCAccountURL.Enabled = True
				txtELCAccountAlias.Enabled = True
				chkELCAccountShowPassword.Enabled = True
				chkELCAccountShowPassword.Checked = False
				chkELCAccountMain.Enabled = True
			Else
				WorkspacePrompt.Ask(Me, Language.GetText("Account not found"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
				ELCURLBeingEdited = ""
				ELCAliasBeingEdited = ""
				btnELCAccountAddNew.Enabled = True
				btnELCAccountDelete.Enabled = False
				btnELCAccountModify.Enabled = False
			End If
		Finally
			loadingAccountRow = False
		End Try
	End Sub

	Private Sub btnELCAccountAddNew_Click(ByVal sender As System.Object, ByVal e As System.EventArgs) Handles btnELCAccountAddNew.Click
		Select Case ELCAccountAction
			Case "NEW"
				
				If String.IsNullOrEmpty(txtELCAccountURL.Text) Then
                    WorkspacePrompt.Ask(Me, Language.GetText("URL is mandatory"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
					Exit Sub
				End If
				
				
				Dim account As New ELCAccountHelper.Account
				account.DefaultAccount = chkELCAccountMain.Checked
				account.User = Criptografia.ToSecureString(txtELCAccountUser.Text)
				account.Key = Criptografia.ToSecureString(txtELCAccountKey.Text)
				account.Alias = txtELCAccountAlias.Text
				account.URL = txtELCAccountURL.Text
				If String.IsNullOrEmpty(account.Alias) Then
					account.Alias = txtELCAccountURL.Text
				End If
				If ELCAccountH.AddNewAccount(account) Then
					FillELCAccountDataGridView()
					ELCAccountAction = "EDIT"
					btnELCAccountAddNew.Text = Language.GetText("Add new")
					ELCURLBeingEdited = txtELCAccountURL.Text
					ELCAliasBeingEdited = txtELCAccountAlias.Text
					btnELCAccountDelete.Enabled = True
					btnELCAccountModify.Enabled = True
					chkELCAccountShowPassword.Checked = False
					txtELCAccountKey.Text = PASSWORDDEFECTO
					dgELCUsers.ClearSelection()
					WorkspacePrompt.Ask(Me, Language.GetText("Account created correctly"), Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
				Else
					WorkspacePrompt.Ask(Me, Language.GetText("Account already exists"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
				End If
				
			Case Else
				
				ELCAccountAction = "NEW"
				btnELCAccountAddNew.Text = Language.GetText("Save")
				btnELCAccountModify.Enabled = False
				btnELCAccountDelete.Enabled = False
				ELCURLBeingEdited = ""
				ELCAliasBeingEdited = ""
				txtELCAccountUser.Text = ""
				txtELCAccountAlias.Text = ""
				txtELCAccountKey.Text = ""
				txtELCAccountURL.Text = ""
				txtELCAccountKey.Enabled = True
				txtELCAccountUser.Enabled = True
				txtELCAccountURL.Enabled = True
				txtELCAccountAlias.Enabled = True
				chkELCAccountShowPassword.Enabled = True
				chkELCAccountMain.Checked = False
				chkELCAccountMain.Enabled = True
				dgELCUsers.ClearSelection()
		End Select
	End Sub
	
	
	Private Sub btnELCAccountModify_Click(ByVal sender As System.Object, ByVal e As System.EventArgs) Handles btnELCAccountModify.Click
		
		If ELCAccountAction = "EDIT" And Not String.IsNullOrEmpty(ELCURLBeingEdited) And Not String.IsNullOrEmpty(ELCAliasBeingEdited) Then
			
			If String.IsNullOrEmpty(txtELCAccountURL.Text) Then
                WorkspacePrompt.Ask(Me, Language.GetText("URL is mandatory"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
				Exit Sub
			End If
			
			Dim account As New ELCAccountHelper.Account
			account.DefaultAccount = chkELCAccountMain.Checked
			account.User = Criptografia.ToSecureString(txtELCAccountUser.Text)
			account.Alias = txtELCAccountAlias.Text
			account.URL = txtELCAccountURL.Text
			If String.IsNullOrEmpty(account.Alias) Then
				account.Alias = txtELCAccountURL.Text
			End If
			If txtELCAccountKey.Text = PASSWORDDEFECTO Then ' Password not changed
				Dim accAux As ELCAccountHelper.Account = ELCAccountH.GetAccountDetailsByURL(ELCURLBeingEdited)
				If accAux IsNot Nothing Then
					account.Key = accAux.Key.Copy
				End If
			Else
				account.Key = Criptografia.ToSecureString(txtELCAccountKey.Text)
			End If
			
			If ELCAccountH.ModifyAccountDetails(ELCURLBeingEdited, account) Then
				FillELCAccountDataGridView()
				ELCAccountAction = "EDIT"
				btnELCAccountAddNew.Text = Language.GetText("Add new")
				ELCURLBeingEdited = txtELCAccountURL.Text
				ELCAliasBeingEdited = txtELCAccountAlias.Text
				chkELCAccountShowPassword.Checked = False
				txtELCAccountKey.Text = PASSWORDDEFECTO
				dgELCUsers.ClearSelection()
				WorkspacePrompt.Ask(Me, Language.GetText("Account modified correctly"), Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
			Else
				WorkspacePrompt.Ask(Me, Language.GetText("Account already exists"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
			End If
			
		End If
	End Sub
	
	Private Sub btnELCAccountDelete_Click(ByVal sender As System.Object, ByVal e As System.EventArgs) Handles btnELCAccountDelete.Click
		If Not String.IsNullOrEmpty(ELCURLBeingEdited) And Not String.IsNullOrEmpty(ELCAliasBeingEdited) Then
			If WorkspacePrompt.Ask(Me, Language.GetText("Do you want to delete this account?"), _
				Language.GetText("Confirmation"), MessageBoxButtons.YesNo) = DialogResult.Yes Then
				
				If ELCAccountH.DeleteAccount(ELCURLBeingEdited) Then
					FillELCAccountDataGridView()
					dgELCUsers.ClearSelection()
					txtELCAccountKey.Text = ""
					txtELCAccountUser.Text = ""
					txtELCAccountAlias.Text = ""
					txtELCAccountURL.Text = ""
					txtELCAccountKey.Enabled = False
					txtELCAccountURL.Enabled = False
					txtELCAccountAlias.Enabled = False
					txtELCAccountUser.Enabled = False
					chkELCAccountShowPassword.Enabled = False
					chkELCAccountMain.Enabled = False
					btnELCAccountAddNew.Enabled = True
					btnELCAccountDelete.Enabled = False
					btnELCAccountModify.Enabled = False
					ELCURLBeingEdited = ""
					dgELCUsers.ClearSelection()
					WorkspacePrompt.Ask(Me, Language.GetText("Account deleted correctly"), Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
				Else
					WorkspacePrompt.Ask(Me, Language.GetText("Account could not be deleted"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error) '
				End If
			End If
			
		End If
	End Sub
	
	
	
	
	Private Sub lklELCUrl_MouseHover(sender As Object, e As System.EventArgs) Handles lklELCUrl.MouseHover
		If t Is Nothing Then t = New ToolTip
		ThemeManager.ApplyThemeToToolTip(t)
		t.SetToolTip(lklELCUrl, MsgUrlELCAccount)
	End Sub
	
	Private Sub lklELCUrl_MouseLeave(sender As Object, e As System.EventArgs) Handles lklELCUrl.MouseLeave
		If t IsNot Nothing Then t.Hide(lklELCUrl)
	End Sub
	
	Private Sub lklELCUrl_Click(sender As Object, e As System.EventArgs) Handles lklELCUrl.Click
		WorkspacePrompt.Ask(Me, MsgUrlELCAccount, Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
	End Sub
	
	Private Function MsgUrlELCAccount() As String
		Return Language.GetText("URL ELC account explanation") 
	End Function
	
	
	Private Sub lklELCAliasAccount_MouseHover(sender As Object, e As System.EventArgs) Handles lklELCAliasAccount.MouseHover
		If t Is Nothing Then t = New ToolTip
		ThemeManager.ApplyThemeToToolTip(t)
		t.SetToolTip(lklELCAliasAccount, MsgAliasELCAccount)
	End Sub
	
	Private Sub lklELCAliasAccount_MouseLeave(sender As Object, e As System.EventArgs) Handles lklELCAliasAccount.MouseLeave
		If t IsNot Nothing Then t.Hide(lklELCAliasAccount)
	End Sub
	
	Private Sub lklELCAliasAccount_Click(sender As Object, e As System.EventArgs) Handles lklELCAliasAccount.Click
		WorkspacePrompt.Ask(Me, MsgAliasELCAccount, Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
	End Sub
	
	Private Function MsgAliasELCAccount() As String
		Return Language.GetText("Alias ELC account explanation") 
	End Function
	
	
	Private Sub lklELCMainAccount_MouseHover(sender As Object, e As System.EventArgs) Handles lklELCMainAccount.MouseHover
		If t Is Nothing Then t = New ToolTip
		ThemeManager.ApplyThemeToToolTip(t)
		t.SetToolTip(lklELCMainAccount, MsgDefaultELCAccount)
	End Sub
	
	Private Sub lklELCMainAccount_MouseLeave(sender As Object, e As System.EventArgs) Handles lklELCMainAccount.MouseLeave
		If t IsNot Nothing Then t.Hide(lklELCMainAccount)
	End Sub
	
	Private Sub lklELCMainAccount_Click(sender As Object, e As System.EventArgs) Handles lklELCMainAccount.Click
		WorkspacePrompt.Ask(Me, MsgDefaultELCAccount, Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
	End Sub
	
	Private Function MsgDefaultELCAccount() As String
		Return Language.GetText("Default ELC account explanation") 
	End Function
	
	
	Private Sub lklELCShowPassword_MouseHover(sender As Object, e As System.EventArgs) Handles lklELCShowPassword.MouseHover
		If t Is Nothing Then t = New ToolTip
		ThemeManager.ApplyThemeToToolTip(t)
		t.SetToolTip(lklELCShowPassword, MsgELCShowPassword)
	End Sub
	
	Private Sub lklELCShowPassword_MouseLeave(sender As Object, e As System.EventArgs) Handles lklELCShowPassword.MouseLeave
		If t IsNot Nothing Then t.Hide(lklELCShowPassword)
	End Sub
	
	Private Sub lklELCShowPassword_Click(sender As Object, e As System.EventArgs) Handles lklELCShowPassword.Click
		WorkspacePrompt.Ask(Me, MsgELCShowPassword, Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
	End Sub
	
	Private Function MsgELCShowPassword() As String
		Return Language.GetText("Show password explanation")
	End Function

	''' <summary>
	''' N-P3-3: the lazy help ToolTip ("If t Is Nothing Then t = New ToolTip") is not
	''' in any components container and was never disposed, so its HWND outlived the
	''' control until GC (and forever while ThemeManager's registry rooted it — fixed
	''' there as well). Release it deterministically when the control goes away.
	''' </summary>
	Protected Overrides Sub OnHandleDestroyed(ByVal e As EventArgs)
		If t IsNot Nothing Then
			t.Dispose()
			t = Nothing
		End If
		MyBase.OnHandleDestroyed(e)
	End Sub

#End Region

End Class
