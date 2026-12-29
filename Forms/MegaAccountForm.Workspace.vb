Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls

Partial Friend NotInheritable Class MegaAccountForm
    Implements IWorkspacePage

    Private refreshAccountPage As Action
    Private refreshLoginPage As Action

    Private Sub BuildAccountPage(p As WorkspaceDialog) Implements IWorkspacePage.Build
        Dim showMessage As Action = Sub() p.Notice(message.Text, message.Text.Length > 0)
        AddHandler message.TextChanged, Sub() showMessage()
        showMessage()
        p.EscapeCommand = Sub()
                              If Not working Then DialogResult = DialogResult.Cancel
                          End Sub
        Dim close = p.FooterButton(dismiss.Text, p.EscapeCommand, name:="DismissAccount")
        AddHandler dismiss.EnabledChanged, Sub() close.IsEnabled = dismiss.Enabled
        If roster Is Nothing Then
            BuildSignInPage(p)
        Else
            BuildAccountList(p)
        End If
    End Sub

    Private Sub BuildSignInPage(p As WorkspaceDialog)
        p.Configure("User", 575, 478, 434, 362)
        Dim address = p.Entry(email)
        Dim secret = p.Secret(password)
        Dim pin = p.Secret(code)
        Dim secondFactor = p.Row(Language.GetText("MegaAccount_Code"), pin)
        refreshLoginPage = Sub()
                               secondFactor.Visibility = If(mfa, W.Visibility.Visible, W.Visibility.Collapsed)
                               If mfa Then pin.Focus()
                           End Sub
        refreshLoginPage()
        Dim aliasRow = If(loginAlias Is Nothing, Nothing, p.Row(Language.GetText("MegaAccount_OptionalAlias"), p.Entry(loginAlias)))
        p.Stack.Children.Add(p.Card("", If(loginAlias IsNot Nothing, p.Note(Language.GetText("MegaAccount_Hint")), Nothing),
            p.Row(Language.GetText("E-mail"), address), p.Row(Language.GetText("Password"), secret), secondFactor, aliasRow, p.Toggle(remember)))
        p.EnterCommand = Sub()
                             If action.Enabled AndAlso Not working Then SignIn(action, EventArgs.Empty)
                         End Sub
        Dim submit = p.FooterButton(action.Text, p.EnterCommand, True, action.Name)
        submit.IsEnabled = action.Enabled
        AddHandler action.EnabledChanged, Sub() submit.IsEnabled = action.Enabled
        AddHandler p.Ui.Root.Loaded, Sub()
                                         If email.ReadOnly Then secret.Focus() Else address.Focus()
                                     End Sub
        AddHandler FormClosed, Sub()
                                   secret.Clear()
                                   pin.Clear()
                               End Sub
    End Sub

    Private Sub BuildAccountList(p As WorkspaceDialog)
        p.Configure("User", 820, 602, 557, 414)
        Dim chooser = p.Identify(New WC.ComboBox(), roster.Name, Text)
        Dim summaryText = p.BoundNote(accountSummary)
        Dim address = p.BoundNote(accountEmail)
        Dim heading = p.BoundNote(accountName, small:=False)
        heading.FontSize = 17
        heading.FontWeight = W.FontWeights.SemiBold
        Dim empty = p.BoundNote(emptyRoster)
        Dim aliasEditor = p.Entry(aliasInput)
        Dim mainInfo = p.Card("", heading, address, summaryText,
            p.Row(Language.GetText("MegaAccount_Plan"), p.BoundNote(planValue, small:=False)),
            p.Row(Language.GetText("MegaAccount_Storage"), p.BoundNote(storageValue, small:=False)),
            p.Row(Language.GetText("MegaAccount_Transfer"), p.BoundNote(transferValue, small:=False)),
            p.Row(Language.GetText("MegaAccount_Alias"), aliasEditor, p.Command(saveAlias, "SaveAlias")))
        Dim actions = p.Inline(p.Command(makeDefault, "DefaultAccount"), p.Command(signInAgain, "Reconnect"),
            p.Command(refreshDetails, "RefreshAccount"), p.Command(signOut, "SignOut"), p.Command(removeAccount, "RemoveAccount"))
        p.Head.Children.Add(p.Command(addAccount, "AddAccount", "Primary"))
        p.Stack.Children.Add(p.Card("", chooser, empty))
        p.Stack.Children.Add(mainInfo)
        p.Stack.Children.Add(actions)
        p.EnterCommand = Sub()
                             If aliasEditor.IsKeyboardFocusWithin Then saveAlias.InvokeFromWorkspace()
                         End Sub
        Dim changing As Boolean
        refreshAccountPage = Sub()
                                 changing = True
                                 Try
                                     Dim names = roster.Items.Cast(Of String)().ToArray()
                                     If Not chooser.Items.Cast(Of String)().SequenceEqual(names) Then chooser.ItemsSource = names
                                     chooser.SelectedIndex = roster.SelectedIndex
                                     Dim available = roster.SelectedIndex >= 0
                                     empty.Visibility = If(available, W.Visibility.Collapsed, W.Visibility.Visible)
                                     mainInfo.Visibility = If(available, W.Visibility.Visible, W.Visibility.Collapsed)
                                     actions.Visibility = mainInfo.Visibility
                                     chooser.Visibility = mainInfo.Visibility
                                     address.Visibility = If(accountEmail.Text.Length > 0, W.Visibility.Visible, W.Visibility.Collapsed)
                                     Dim current = SelectedAccount()
                                     summaryText.SetResourceReference(WC.TextBlock.ForegroundProperty, If(current.NeedsLogin OrElse current.QuotaReached OrElse current.LastError <> 0, "Danger", "Green"))
                                 Finally
                                     changing = False
                                 End Try
                             End Sub
        AddHandler chooser.SelectionChanged, Sub()
                                                 If Not changing AndAlso chooser.SelectedIndex >= 0 Then roster.SelectedIndex = chooser.SelectedIndex
                                             End Sub
        refreshAccountPage()
    End Sub
End Class
