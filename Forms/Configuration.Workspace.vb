Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WI = System.Windows.Input

Partial Public Class Configuration
    Implements IWorkspacePage

    Private ReadOnly settingCards As New Dictionary(Of TabPage, WC.StackPanel)()
    Private ReadOnly settingButtons As New Dictionary(Of TabPage, WC.Button)()
    Private settingsSearch As WC.TextBox
    Private settingsView As WorkspaceDialog
    Private appearanceAccent As WC.ComboBox
    Private Shared ReadOnly accents As String() = {"Rose", "Ocean", "Jade"}

    Private Sub BuildSettings(view As WorkspaceDialog) Implements IWorkspacePage.Build
        settingsView = view
        view.Configure("Gear", 990, 776, 665, 480)
        view.CompactCards = True
        settingsSearch = view.Identify(New WC.TextBox(), "SettingsSearch")
        Dim search = view.Search(settingsSearch, Language.GetText("Config_SearchHint"), 270)
        view.Head.Children.Add(search)
        AddHandler settingsSearch.TextChanged, Sub() ClearSearchMark()
        Dim pages As TabPage() = {TabPage1, connectionPage, subscriptionPage, TabPage2, TabPage4, TabPage3, TabPage5}
        Dim glyphs = {"Gear", "Arrow", "Follow", "Detail", "Video", "Link", "User"}
        For i = 0 To pages.Length - 1
            Dim section = pages(i)
            settingButtons(section) = view.SectionButton(section.Text, glyphs(i), Sub() ShowSettings(section), "SettingsSection" & i.ToString())
        Next
        AddHandler view.Ui.Root.SizeChanged, Sub()
                                                Dim small = view.Ui.Root.ActualWidth < 800
                                                view.Ui.Find(Of WC.Border)("Sections").Width = If(small, 151, 190)
                                                search.Width = If(small, 214, 270)
                                                view.Ui.Root.Resources("NavHeight") = If(view.Ui.Root.ActualHeight < 455, 31.0, 38.0)
                                            End Sub
        AddHandler view.Ui.Root.PreviewKeyDown, Sub(sender, args)
                                                   If args.Key = WI.Key.F AndAlso WI.Keyboard.Modifiers = WI.ModifierKeys.Control Then
                                                       settingsSearch.Focus()
                                                       settingsSearch.SelectAll()
                                                       args.Handled = True
                                                   ElseIf settingsSearch.IsKeyboardFocusWithin AndAlso args.Key = WI.Key.Enter Then
                                                       SearchSettings()
                                                       args.Handled = True
                                                   End If
                                               End Sub
        view.EscapeCommand = Sub()
                                 If settingsSearch.IsKeyboardFocusWithin AndAlso settingsSearch.Text.Length > 0 Then
                                     settingsSearch.Clear()
                                 Else
                                     btnCancel_Click(btnCancel, EventArgs.Empty)
                                 End If
                             End Sub
        view.FooterButton(btnCancel.Text, Sub() btnCancel_Click(btnCancel, EventArgs.Empty), name:="SettingsCancel")
        view.FooterButton(btnGuardar.Text, Sub() btnGuardar_Click(btnGuardar, EventArgs.Empty), True, "SettingsSave")
        view.Reopen = Sub()
                          settingsSearch.Clear()
                          ShowSettings(If(TabControl1.SelectedTab, TabPage1))
                          If appearanceAccent IsNot Nothing Then appearanceAccent.SelectedIndex = Math.Max(0, Array.IndexOf(accents, Config.ConfigUI.Accent))
                          settingsView.Ui.SyncTheme(Config.ConfigUI)
                      End Sub
        view.Reopen.Invoke()
    End Sub

    Private Function PanelFor(section As TabPage) As WC.StackPanel
        Dim panel As WC.StackPanel = Nothing
        If Not settingCards.TryGetValue(section, panel) Then
            EnsureSettingsPage(section)
            panel = New WC.StackPanel()
            FillSettingsPanel(settingsView, section, panel)
            settingCards.Add(section, panel)
        End If
        Return panel
    End Function

    Private Sub ShowSettings(section As TabPage)
        ClearSearchMark()
        EnsureSettingsPage(section)
        TabControl1.SelectedTab = section
        If section Is TabPage5 Then EnsureElcAccounts()
        Dim page = settingsView
        page.Highlight(settingButtons(section))
        page.Stack.Children.Clear()
        page.Stack.Children.Add(PanelFor(section))
        page.Scroll.ScrollToTop()
    End Sub

    Private searchMark As WC.TextBlock

    Private Sub ClearSearchMark()
        If searchMark IsNot Nothing Then
            searchMark.ClearValue(WC.TextBlock.ForegroundProperty)
            searchMark.ClearValue(WC.TextBlock.BackgroundProperty)
            searchMark = Nothing
        End If
        settingsView.Notice("")
    End Sub

    Private Sub SearchSettings()
        Dim query = settingsSearch.Text.Trim()
        If query.Length = 0 Then Return
        For Each section As TabPage In settingButtons.Keys
            Dim match = MatchingCaption(PanelFor(section), query)
            If match Is Nothing AndAlso section.Text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0 Then Continue For
            ShowSettings(section)
            If match IsNot Nothing Then
                searchMark = match
                match.SetResourceReference(WC.TextBlock.ForegroundProperty, "Accent")
                match.SetResourceReference(WC.TextBlock.BackgroundProperty, "Tint")
                settingsView.Notice(section.Text & "   ·   " & match.Text)
                settingsView.Stack.UpdateLayout()
                match.BringIntoView()
            End If
            Return
        Next
        settingsView.Notice(Language.GetText("UI_NoMatches"))
    End Sub

    ' Search rendered WPF labels and fixed choice labels only. Do not search editor
    ' values, masked inputs or the dynamic list of account names.
    Private Shared Function MatchingCaption(container As W.DependencyObject, query As String) As WC.TextBlock
        For Each child In W.LogicalTreeHelper.GetChildren(container).OfType(Of W.FrameworkElement)()
            If child.Visibility = W.Visibility.Collapsed OrElse TypeOf child Is WC.TextBox OrElse TypeOf child Is WC.PasswordBox Then Continue For
            Dim caption = TryCast(child, WC.TextBlock)
            If caption IsNot Nothing Then
                If caption.Text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0 Then Return caption
                Continue For
            End If
            Dim choice = TryCast(child, WC.ComboBox)
            If choice IsNot Nothing Then
                If choice.Name <> "ElcAccounts" AndAlso choice.Items.OfType(Of String)().Any(Function(value) value.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0) Then
                    Dim label = W.LogicalTreeHelper.GetChildren(container).OfType(Of WC.TextBlock)().FirstOrDefault()
                    If label IsNot Nothing AndAlso label.Text <> ":" Then Return label
                End If
                Continue For
            End If
            Dim found = MatchingCaption(child, query)
            If found IsNot Nothing Then Return found
        Next
        Return Nothing
    End Function

    Private Sub PreviewAppearance()
        If settingsView Is Nothing OrElse appearanceAccent Is Nothing OrElse appearanceAccent.SelectedIndex < 0 Then Return
        Dim theme As ConfiguracionUI.ThemeModeType
        If Not [Enum].TryParse(CStr(comboTheme.SelectedValue), theme) Then Return
        settingsView.Ui.SyncTheme(New ConfiguracionUI With {.Tema = theme, .Accent = accents(appearanceAccent.SelectedIndex)})
    End Sub

    Private Sub FocusSetting(section As TabPage, field As Control)
        If settingsView Is Nothing Then Return
        ShowSettings(section)
        Dim editor = TryCast(settingsView.Ui.Root.FindName(field.Name), W.FrameworkElement)
        If editor Is Nothing Then Return
        settingsView.Stack.UpdateLayout()
        editor.BringIntoView()
        editor.Focus()
        If TypeOf editor Is WC.TextBox Then DirectCast(editor, WC.TextBox).SelectAll()
    End Sub

    Private Shared Function SettingsPair(first As WC.Border, second As WC.Border) As WC.Grid
        Dim layout As New WC.Grid()
        layout.RowDefinitions.Add(New WC.RowDefinition With {.Height = W.GridLength.Auto})
        layout.RowDefinitions.Add(New WC.RowDefinition With {.Height = W.GridLength.Auto})
        layout.ColumnDefinitions.Add(New WC.ColumnDefinition())
        layout.ColumnDefinitions.Add(New WC.ColumnDefinition())
        layout.Children.Add(first)
        layout.Children.Add(second)
        AddHandler layout.SizeChanged, Sub()
                                           Dim stack = layout.ActualWidth < 628
                                           first.Margin = New W.Thickness(0, 0, If(stack, 0, 10), 10)
                                           WC.Grid.SetColumnSpan(first, If(stack, 2, 1))
                                           WC.Grid.SetColumnSpan(second, If(stack, 2, 1))
                                           WC.Grid.SetColumn(second, If(stack, 0, 1))
                                           WC.Grid.SetRow(second, If(stack, 1, 0))
                                       End Sub
        Return layout
    End Function

    Private Sub FillSettingsPanel(p As WorkspaceDialog, section As TabPage, target As WC.StackPanel)
        Dim cards = target.Children
        If section Is TabPage1 Then
            Dim destination = p.Entry(txtRuta)
            Dim browse = p.BoundButton(btnExaminar, Sub() btnExaminar_Click(btnExaminar, EventArgs.Empty))
            Dim shutdown = p.Toggle(chkApagarPC)
            shutdown.ToolTip = MsgApagarPC()
            Dim remember = p.Toggle(chkUltimaConfig)
            remember.ToolTip = MsgUltConfig()
            cards.Add(p.Card(Label1.Text.TrimEnd(":"c), p.Trailing(destination, browse),
                p.Pair(p.Toggle(chkCrearDirectorio), remember), p.Pair(p.Toggle(chkUnZip, label:=Language.GetText("Automatic extraction")),
                    p.Row(Language.GetText("Priority"), p.Choice(comboPrioridad)))))
            cards.Add(p.Card(GroupBox4.Text, p.Pair(p.Toggle(chkAnalisisPortapapeles), p.Toggle(chkMegaProtocol)),
                p.Pair(p.Toggle(chkStartWindows), p.Toggle(chkComenzarPlay)), shutdown))
            appearanceAccent = p.Identify(New WC.ComboBox With {.ItemsSource = accents.Select(Function(accent) Language.GetText("Studio_" & accent)).ToArray(),
                .SelectedIndex = Math.Max(0, Array.IndexOf(accents, Config.ConfigUI.Accent))}, "AccentChoice")
            Dim theme = p.Choice(comboTheme)
            AddHandler appearanceAccent.SelectionChanged, Sub() PreviewAppearance()
            AddHandler theme.SelectionChanged, Sub() PreviewAppearance()
            Dim appearance = p.Card(Language.GetText("Studio_Theme"), p.Row(Label24.Text, p.Choice(comboIdiomas)), p.Row(Label25.Text, theme),
                p.Row(Language.GetText("Studio_Accent"), appearanceAccent))
            Dim updates = p.Card(Language.GetText("Update"), p.Toggle(chkCheckUpdates), p.Toggle(chkUpdateManualOnly),
                p.Row(Language.GetText("Check interval"), p.Entry(txtUpdateCheckInterval), p.Note(Language.GetText("hours"))))
            cards.Add(SettingsPair(appearance, updates))
        ElseIf section Is connectionPage Then
            cards.Add(p.Card(ConexionGroup.Text, p.Row(Label10.Text, p.Entry(txtDescSimult)), p.Row(Label9.Text, p.Entry(txtConFic)),
                p.Pair(p.Toggle(chkLimitarVelocidad), p.Trailing(p.Entry(txtLimiteVelocidadKBs), p.Note(Label15.Text)), 0.43),
                p.Pair(p.Toggle(chkReintentarError), p.Trailing(p.Entry(txtPeriodoReintento), p.Note(Label12.Text)), 0.43),
                p.Pair(p.Toggle(chkQuotaBreak), p.ActionButton(LinkLabel1.Text, Sub() LinkLabel1_Click(LinkLabel1, EventArgs.Empty), "", "Info"))))
            cards.Add(p.Card(GroupBox2.Text, p.Toggle(chkProxy),
                p.Pair(p.Row(Label13.Text, p.Entry(txtProxyIP)), p.Row(Label14.Text, p.Entry(txtProxyPort)), 0.64),
                p.Row(Label23.Text, p.Entry(txtProxyName)), p.Row(Label22.Text, p.Secret(txtProxyPassword))))
        ElseIf section Is subscriptionPage Then
            Dim clock = p.Row(Language.GetText("DriveSubscription_DailyLocalTime"), p.TimeField(subscriptionDefaultTime))
            Dim refresh As Action = Sub() clock.Visibility = If(subscriptionDefaultSchedule.SelectedIndex = 2, W.Visibility.Visible, W.Visibility.Collapsed)
            AddHandler subscriptionDefaultSchedule.SelectedIndexChanged, Sub() refresh()
            refresh()
            cards.Add(p.Card(Language.GetText("DriveSubscription_ScheduledChecks"), p.Toggle(pauseSubscriptionChecks), p.Note(Language.GetText("DriveSubscription_PauseHint"))))
            cards.Add(p.Card(Language.GetText("DriveSubscription_NewDefaults"),
                p.Row(Language.GetText("DriveSubscription_CheckSchedule"), p.Choice(subscriptionDefaultSchedule)), clock,
                p.Row(Language.GetText("DriveSubscription_QueueMode"), p.Choice(subscriptionDefaultQueue))))
        ElseIf section Is TabPage2 Then
            cards.Add(p.Card(GroupBox3.Text, p.Note(Label8.Text), p.Row(Label4.Text, p.Entry(txtTamanoPaquete), p.Note(Label5.Text)),
                p.Row(Label6.Text, p.Entry(txtTamanoBuffer), p.Note(Label7.Text)), p.Row(Label11.Text, p.Choice(comboLog))))
            Dim template = p.Entry(txtServidorWebTemplate)
            template.AllowDrop = True
            AddHandler template.PreviewDragOver, Sub(sender, e)
                                                     e.Effects = If(e.Data.GetDataPresent(W.DataFormats.FileDrop), W.DragDropEffects.Copy, W.DragDropEffects.None)
                                                     e.Handled = True
                                                 End Sub
            AddHandler template.PreviewDrop, Sub(sender, e)
                                                 Dim files = TryCast(e.Data.GetData(W.DataFormats.FileDrop), String())
                                                 If files IsNot Nothing AndAlso files.Length > 0 Then template.Text = files(0)
                                                 e.Handled = True
                                             End Sub
            cards.Add(p.Card(GroupBox5.Text, p.Pair(p.Toggle(chkServidorWeb), p.Toggle(chkServidorWebLAN)),
                p.Row(lblServidorWebBindIP.Text, p.Entry(txtServidorWebBindIP)), p.Row(Label16.Text, p.Entry(txtServidorWebPort)),
                p.Row(Label18.Text, p.Entry(txtServidorWebTimeout), p.Note(Label19.Text)), p.Row(Label17.Text, p.Secret(txtServidorWebPassword)),
                p.Row(Label20.Text, p.Entry(txtServidorWebNombre)), p.Row(Label21.Text, template,
                p.BoundButton(btnExaminarTemplate, Sub() btnExaminarTemplate_Click(btnExaminarTemplate, EventArgs.Empty)))))
        ElseIf section Is TabPage3 Then
            cards.Add(p.Card(GroupBox.Text, p.Note(lblDesc.Text), p.Entry(txtKeyList, linesHeight:=245)))
        ElseIf section Is TabPage4 Then
            cards.Add(p.Card(GroupBox6.Text, p.Toggle(chkStreamingServer), p.Row(lblStreamingPort.Text, p.Entry(txtStreamingPort)),
                p.Row(lblStreamingPassword.Text, p.Secret(txtStreamingPassword))))
            cards.Add(p.Card(GroupBox8.Text, p.Row(Label26.Text, p.Entry(txtVLCPath),
                p.BoundButton(btnExaminarVLCPath, Sub() btnExaminarVLCPath_Click(btnExaminarVLCPath, EventArgs.Empty))),
                p.ActionButton(linkDownloadVLC.Text, Sub() linkDownloadVLC_LinkClicked(linkDownloadVLC, Nothing), "", "Link")))
            cards.Add(p.Card(GroupBox7.Text, p.Note(lblInfoStreaming.Text)))
        ElseIf section Is TabPage5 Then
            ElcAccountControl.BuildWorkspace(p, target)
        End If
    End Sub
End Class
