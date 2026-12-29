Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls

Friend NotInheritable Partial Class WorkspaceDialog
    Private Function Link(Of T As W.FrameworkElement)(element As T, source As Control, name As String) As T
        element.IsEnabled = source.Enabled
        AddHandler source.EnabledChanged, Sub() element.IsEnabled = source.Enabled
        Return Identify(element, If(name, source.Name), source.AccessibleName)
    End Function

    Public Function Entry(source As TextBoxBase, Optional name As String = Nothing, Optional linesHeight As Double = 0) As WC.TextBox
        Dim editor As New WC.TextBox With {.Text = source.Text, .IsReadOnly = source.ReadOnly, .MaxLength = source.MaxLength}
        If linesHeight > 0 Then
            editor.AcceptsReturn = True
            editor.VerticalContentAlignment = W.VerticalAlignment.Top
            editor.VerticalScrollBarVisibility = WC.ScrollBarVisibility.Auto
            editor.HorizontalScrollBarVisibility = WC.ScrollBarVisibility.Disabled
            editor.TextWrapping = W.TextWrapping.Wrap
            editor.Height = linesHeight
            editor.Padding = New W.Thickness(10, 7, 9, 7)
        End If
        Dim changing As Boolean
        AddHandler editor.TextChanged, Sub()
                                           If changing Then Return
                                           changing = True
                                           Try
                                               source.Text = editor.Text
                                           Finally
                                               changing = False
                                           End Try
                                       End Sub
        AddHandler source.TextChanged, Sub()
                                           If changing OrElse editor.Text = source.Text Then Return
                                           changing = True
                                           Try
                                               editor.Text = source.Text
                                           Finally
                                               changing = False
                                           End Try
                                       End Sub
        AddHandler source.ReadOnlyChanged, Sub() editor.IsReadOnly = source.ReadOnly
        Return Link(editor, source, name)
    End Function

    Public Function Secret(source As TextBox, Optional name As String = Nothing) As WC.PasswordBox
        Dim editor As New WC.PasswordBox With {.Password = source.Text, .MaxLength = source.MaxLength}
        Dim changing As Boolean
        AddHandler editor.PasswordChanged, Sub()
                                               If changing Then Return
                                               changing = True
                                               Try
                                                   source.Text = editor.Password
                                               Finally
                                                   changing = False
                                               End Try
                                           End Sub
        AddHandler source.TextChanged, Sub()
                                           If changing Then Return
                                           changing = True
                                           Try
                                               editor.Password = source.Text
                                           Finally
                                               changing = False
                                           End Try
                                       End Sub
        Return Link(editor, source, name)
    End Function

    Public Function Revealable(source As TextBox, reveal As CheckBox, Optional name As String = Nothing) As WC.Grid
        Dim layout As New WC.Grid()
        Dim password = Secret(source, name)
        Dim clear As New WC.TextBox With {.MaxLength = source.MaxLength, .IsUndoEnabled = False}
        Dim sync As Action = Sub()
                                 clear.Visibility = If(reveal.Checked, W.Visibility.Visible, W.Visibility.Collapsed)
                                 password.Visibility = If(reveal.Checked, W.Visibility.Collapsed, W.Visibility.Visible)
                                 clear.IsEnabled = source.Enabled
                                 clear.Text = If(reveal.Checked, source.Text, "")
                             End Sub
        AddHandler clear.TextChanged, Sub()
                                          If reveal.Checked AndAlso source.Text <> clear.Text Then source.Text = clear.Text
                                      End Sub
        AddHandler source.TextChanged, Sub()
                                           If reveal.Checked AndAlso clear.Text <> source.Text Then clear.Text = source.Text
                                       End Sub
        AddHandler reveal.CheckedChanged, Sub() sync()
        AddHandler source.EnabledChanged, Sub() sync()
        layout.Children.Add(password)
        layout.Children.Add(clear)
        sync()
        Return layout
    End Function

    Public Function Toggle(source As CheckBox, Optional name As String = Nothing, Optional label As String = Nothing) As WC.CheckBox
        Dim caption = Note(If(label, WorkspaceMenu.Title(source.Text)), False)
        Dim field As New WC.CheckBox With {.Content = caption, .IsChecked = If(source.CheckState = CheckState.Indeterminate, CType(Nothing, Boolean?), source.Checked), .MinHeight = 23}
        AddHandler field.Checked, Sub() source.Checked = True
        AddHandler field.Unchecked, Sub() source.Checked = False
        AddHandler source.CheckStateChanged, Sub() field.IsChecked = If(source.CheckState = CheckState.Indeterminate, CType(Nothing, Boolean?), source.Checked)
        If label Is Nothing Then AddHandler source.TextChanged, Sub() caption.Text = WorkspaceMenu.Title(source.Text)
        W.Automation.AutomationProperties.SetName(field, caption.Text)
        Return Link(field, source, name)
    End Function

    Public Function Choice(source As ComboBox, Optional name As String = Nothing) As WC.ComboBox
        Dim field As New WC.ComboBox()
        Dim refreshing As Boolean
        Dim sync As Action = Sub()
                                 If refreshing OrElse source.IsDisposed Then Return
                                 refreshing = True
                                 Try
                                     Dim labels = source.Items.Cast(Of Object)().Select(Function(item) source.GetItemText(item)).ToArray()
                                     If Not field.Items.Cast(Of String)().SequenceEqual(labels) Then field.ItemsSource = labels
                                     field.SelectedIndex = source.SelectedIndex
                                     field.ToolTip = field.SelectedItem
                                 Finally
                                     refreshing = False
                                 End Try
                             End Sub
        sync()
        AddHandler source.SelectedIndexChanged, Sub() sync()
        AddHandler source.DataSourceChanged, Sub() sync()
        AddHandler source.DisplayMemberChanged, Sub() sync()
        AddHandler field.DropDownOpened, Sub() sync()
        AddHandler field.SelectionChanged, Sub()
                                               If Not refreshing AndAlso field.SelectedIndex >= 0 AndAlso field.SelectedIndex < source.Items.Count Then
                                                   Ui.RunOnUi(Sub() source.SelectedIndex = field.SelectedIndex)
                                               End If
                                           End Sub
        Return Link(field, source, name)
    End Function

    Public Function TimeField(source As DateTimePicker, Optional name As String = Nothing) As WC.Grid
        Dim id = If(name, source.Name)
        Dim hours = Identify(New WC.ComboBox With {.ItemsSource = Enumerable.Range(0, 24).Select(Function(i) i.ToString("00")).ToArray()}, id & "Hour")
        Dim minutes = Identify(New WC.ComboBox With {.ItemsSource = Enumerable.Range(0, 60).Select(Function(i) i.ToString("00")).ToArray()}, id & "Minute")
        Dim panel = Pair(hours, minutes)
        Dim separator = Note(":", False)
        WC.Grid.SetColumnSpan(separator, 2)
        separator.HorizontalAlignment = W.HorizontalAlignment.Center
        separator.Margin = New W.Thickness(0, 0, 14, 0)
        panel.Children.Add(separator)
        Dim changing As Boolean
        Dim sync As Action = Sub()
                                 changing = True
                                 hours.SelectedIndex = source.Value.Hour
                                 minutes.SelectedIndex = source.Value.Minute
                                 changing = False
                             End Sub
        Dim setValue As WC.SelectionChangedEventHandler = Sub(sender, args)
                                                              If changing OrElse hours.SelectedIndex < 0 OrElse minutes.SelectedIndex < 0 Then Return
                                                              source.Value = source.Value.Date.AddHours(hours.SelectedIndex).AddMinutes(minutes.SelectedIndex)
                                                          End Sub
        AddHandler hours.SelectionChanged, setValue
        AddHandler minutes.SelectionChanged, setValue
        AddHandler source.ValueChanged, Sub() sync()
        sync()
        Return Link(panel, source, name)
    End Function

    Public Function Command(source As CommandButton, Optional name As String = Nothing, Optional style As String = "Outline") As WC.Button
        Return BoundButton(source, AddressOf source.InvokeFromWorkspace, style, name)
    End Function

    Public Function BoundButton(source As Button, command As Action, Optional style As String = "Outline", Optional name As String = Nothing) As WC.Button
        Dim button = ActionButton(WorkspaceMenu.Title(source.Text), command, style)
        Dim text = DirectCast(button.Content, WC.TextBlock)
        AddHandler source.TextChanged, Sub()
                                           text.Text = WorkspaceMenu.Title(source.Text)
                                           button.ToolTip = text.Text
                                       End Sub
        Return Link(button, source, name)
    End Function

    Public Function BoundNote(source As Control, Optional name As String = Nothing, Optional small As Boolean = True) As WC.TextBlock
        Dim label = Note(source.Text, small)
        AddHandler source.TextChanged, Sub() label.Text = source.Text
        Return Link(label, source, name)
    End Function
End Class
