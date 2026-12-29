Option Explicit On
Imports WC = System.Windows.Controls

Partial Public Class ELCAccountControl
    Friend Sub BuildWorkspace(p As WorkspaceDialog, target As WC.StackPanel)
        ' Search can build the captions before the account editor is opened.
        Translate()
        Dim accounts = p.Identify(New WC.ComboBox(), "ElcAccounts", GroupBox8.Text)
        Dim empty = p.Note(Language.GetText("Account list empty"))
        Dim updating As Boolean
        Dim refresh As Action = Sub()
                                    updating = True
                                    Try
                                        Dim names = dgELCUsers.Rows.Cast(Of DataGridViewRow)().Where(Function(row) Not row.IsNewRow).
                                            Select(Function(row) Convert.ToString(row.Cells(0).Value)).ToArray()
                                        accounts.ItemsSource = names
                                        accounts.SelectedIndex = If(dgELCUsers.SelectedCells.Count > 0, dgELCUsers.SelectedCells(0).RowIndex, -1)
                                        accounts.IsEnabled = names.Length > 0
                                        empty.Visibility = If(names.Length = 0, System.Windows.Visibility.Visible, System.Windows.Visibility.Collapsed)
                                    Finally
                                        updating = False
                                    End Try
                                End Sub
        AddHandler accounts.SelectionChanged, Sub()
                                                  If updating OrElse accounts.SelectedIndex < 0 Then Return
                                                  Dim cell = dgELCUsers.Rows(accounts.SelectedIndex).Cells(0)
                                                  dgELCUsers.ClearSelection()
                                                  dgELCUsers.CurrentCell = cell
                                                  If Not cell.Selected AndAlso ELCAccountAction <> "NEW" Then cell.Selected = True
                                                  refresh()
                                              End Sub
        AddHandler dgELCUsers.DataBindingComplete, Sub() refresh()
        AddHandler dgELCUsers.SelectionChanged, Sub()
                                                   If Not fillingGrid AndAlso Not loadingAccountRow AndAlso Not updating Then refresh()
                                               End Sub
        refresh()
        Dim add = p.BoundButton(btnELCAccountAddNew, Sub() btnELCAccountAddNew_Click(btnELCAccountAddNew, EventArgs.Empty), "Primary")
        Dim edit = p.BoundButton(btnELCAccountModify, Sub() btnELCAccountModify_Click(btnELCAccountModify, EventArgs.Empty))
        Dim remove = p.BoundButton(btnELCAccountDelete, Sub() btnELCAccountDelete_Click(btnELCAccountDelete, EventArgs.Empty))
        Dim aliasEntry = p.Entry(txtELCAccountAlias)
        aliasEntry.ToolTip = MsgAliasELCAccount()
        Dim address = p.Entry(txtELCAccountURL)
        address.ToolTip = MsgUrlELCAccount()
        Dim mainAccount = p.Toggle(chkELCAccountMain)
        mainAccount.ToolTip = MsgDefaultELCAccount()
        Dim show = p.Toggle(chkELCAccountShowPassword)
        show.ToolTip = MsgELCShowPassword()
        target.Children.Add(p.Card(GroupBox8.Text, accounts, empty))
        target.Children.Add(p.Card(GroupBox9.Text, p.Row(Label3.Text, aliasEntry), p.Row(lblELCUrl.Text, address),
            p.Row(Label7.Text, p.Entry(txtELCAccountUser)), p.Row(lblELCApiKey.Text, p.Revealable(txtELCAccountKey, chkELCAccountShowPassword)),
            p.Pair(mainAccount, show), p.Inline(add, edit, remove)))
        target.Children.Add(p.Card(GroupBox10.Text, p.Note(lblInfoELC.Text)))
    End Sub
End Class
