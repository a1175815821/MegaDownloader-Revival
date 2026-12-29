Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WI = System.Windows.Input
Imports WM = System.Windows.Media

''' <summary>Shared virtual list for remote files, subscriptions, previews and reports.
''' Only visible items ask the source for text, icons and menu targets.</summary>
Friend NotInheritable Class WorkspaceRows
    Inherits WC.ListBox

    Friend Class Row
        Public Title As String
        Public Subtitle As String
        Public Metric As String
        Public Detail As String
        Public TagText As String
        Public Hint As String
        Public Icon As String
        Public Tone As String
        Public Checked As Boolean?
        Public Jump As Action
    End Class

    Private ReadOnly page As WorkspaceDialog
    Private ReadOnly read As Func(Of Integer, Row)
    Private ReadOnly selectRow As Action(Of Integer, Boolean)
    Private ReadOnly open As Action(Of Integer)
    Private ReadOnly realized As New HashSet(Of WC.ListBoxItem)()
    Private version As Integer
    Private rebuilding As Boolean
    Public Property CurrentChanged As Action(Of Integer)

    Friend Sub New(p As WorkspaceDialog, name As String, caption As String, rowAt As Func(Of Integer, Row),
                   Optional toggle As Action(Of Integer, Boolean) = Nothing, Optional activate As Action(Of Integer) = Nothing)
        page = p
        read = rowAt
        selectRow = toggle
        open = activate
        p.Identify(Me, name, caption)
        SetResourceReference(W.FrameworkElement.StyleProperty, GetType(WC.ListBox))
        SelectionMode = WC.SelectionMode.Single
        AddHandler SelectionChanged, Sub()
                                         If Not rebuilding AndAlso SelectedIndex >= 0 Then CurrentChanged?.Invoke(SelectedIndex)
                                     End Sub
        AddHandler MouseDoubleClick, Sub(sender, args)
                                         If WorkspaceUi.FindAncestor(Of WC.Primitives.ButtonBase)(args.OriginalSource) IsNot Nothing Then Return
                                         Dim container = WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(args.OriginalSource)
                                         If container Is Nothing Then Return
                                         Dim index = ItemContainerGenerator.IndexFromContainer(container)
                                         If index >= 0 AndAlso open IsNot Nothing Then page.Ui.RunOnUi(Sub() open(index))
                                     End Sub
        AddHandler PreviewKeyDown, Sub(sender, args)
                                       If SelectedIndex < 0 OrElse WorkspaceUi.FindAncestor(Of WC.Button)(args.OriginalSource) IsNot Nothing Then Return
                                       Dim index = SelectedIndex
                                       If args.Key = WI.Key.Enter AndAlso open IsNot Nothing Then
                                           args.Handled = True
                                           page.Ui.RunOnUi(Sub() open(index))
                                       ElseIf args.Key = WI.Key.Space AndAlso selectRow IsNot Nothing Then
                                           args.Handled = True
                                           Dim value = read(index).Checked
                                           If value.HasValue Then selectRow(index, Not value.Value)
                                       End If
                                   End Sub
    End Sub

    Public Sub Reset(count As Integer, Optional selected As Integer = -1)
        rebuilding = True
        Try
            version += 1
            SelectedIndex = -1
            ItemsSource = Enumerable.Range(0, count).ToArray()
            If selected >= 0 AndAlso selected < count Then
                SelectedIndex = selected
                ScrollIntoView(selected)
            ElseIf count > 0 Then
                ScrollIntoView(0)
            End If
        Finally
            rebuilding = False
        End Try
    End Sub

    Public Sub SelectIndex(index As Integer)
        If index = SelectedIndex OrElse index >= Items.Count Then Return
        rebuilding = True
        Try
            SelectedIndex = index
        Finally
            rebuilding = False
        End Try
    End Sub

    Public Sub RefreshChecks()
        For Each container In realized.ToArray()
            Dim index = ItemContainerGenerator.IndexFromContainer(container)
            If index < 0 OrElse index >= Items.Count Then Continue For
            Dim check = WorkspaceUi.ChildVisual(Of WC.CheckBox)(container)
            If check IsNot Nothing Then check.IsChecked = read(index).Checked
        Next
    End Sub

    Protected Overrides Sub PrepareContainerForItemOverride(element As W.DependencyObject, item As Object)
        MyBase.PrepareContainerForItemOverride(element, item)
        Dim container = DirectCast(element, WC.ListBoxItem)
        Dim index = CInt(item)
        realized.Add(container)
        Dim data = read(index)
        Dim stamp = version
        Dim line As New WC.DockPanel With {.Margin = New W.Thickness(12, 0, 12, 0), .Height = If(String.IsNullOrEmpty(data.Subtitle) AndAlso String.IsNullOrEmpty(data.Detail), 42, 55)}
        W.Automation.AutomationProperties.SetName(container, data.Title)
        If selectRow IsNot Nothing Then
            Dim check As New WC.CheckBox With {.IsChecked = data.Checked, .Width = 27, .Focusable = False,
                .Visibility = If(data.Checked.HasValue, W.Visibility.Visible, W.Visibility.Hidden)}
            W.Automation.AutomationProperties.SetName(check, data.Title)
            AddHandler check.Click, Sub()
                                        If stamp <> version OrElse Not data.Checked.HasValue Then Return
                                        ' Moving the current row can synchronously refresh every visible checkbox.
                                        Dim value = check.IsChecked.GetValueOrDefault()
                                        SelectedIndex = index
                                        If stamp = version Then page.Ui.RunOnUi(Sub() selectRow(index, value))
                                    End Sub
            line.Children.Add(check)
        End If
        If data.Icon IsNot Nothing Then
            Dim glyph = page.Glyph(data.Icon, 17)
            glyph.SetResourceReference(W.Shapes.Path.StrokeProperty, If(data.Icon = "Folder", "Gold", "Blue"))
            glyph.Margin = New W.Thickness(0, 0, 11, 0)
            line.Children.Add(glyph)
        End If
        If data.Jump IsNot Nothing Then
            Dim locate = page.ActionButton(Global.MegaDownloader.Language.GetText("MegaDrive_GoToFolder"), data.Jump, "Action", "Folder")
            WC.DockPanel.SetDock(locate, WC.Dock.Right)
            line.Children.Add(locate)
        End If
        If Not String.IsNullOrEmpty(data.TagText) Then
            Dim state = Label(data.TagText, True)
            state.SetResourceReference(WC.TextBlock.ForegroundProperty, If(data.Tone, "Muted"))
            state.MaxWidth = 173
            state.Margin = New W.Thickness(12, 0, 0, 0)
            WC.DockPanel.SetDock(state, WC.Dock.Right)
            line.Children.Add(state)
        End If
        If Not String.IsNullOrEmpty(data.Metric) OrElse Not String.IsNullOrEmpty(data.Detail) Then
            Dim info = TwoLines(data.Metric, data.Detail)
            info.MaxWidth = 207
            info.Margin = New W.Thickness(12, 0, 0, 0)
            W.Documents.TextElement.SetFontSize(info, 12)
            WC.TextBlock.SetTextAlignment(info, W.TextAlignment.Right)
            WC.DockPanel.SetDock(info, WC.Dock.Right)
            line.Children.Add(info)
        End If
        Dim title = TwoLines(data.Title, data.Subtitle)
        title.ToolTip = data.Hint
        line.Children.Add(title)
        container.Content = line
    End Sub

    Private Function Label(value As String, muted As Boolean) As WC.TextBlock
        Dim text As New WC.TextBlock With {.Text = value, .ToolTip = value, .TextTrimming = W.TextTrimming.CharacterEllipsis}
        If muted Then text.SetResourceReference(W.FrameworkElement.StyleProperty, "Small")
        Return text
    End Function

    Private Function TwoLines(first As String, second As String) As WC.StackPanel
        Dim text As New WC.StackPanel With {.VerticalAlignment = W.VerticalAlignment.Center}
        If Not String.IsNullOrEmpty(first) Then text.Children.Add(Label(first, False))
        If Not String.IsNullOrEmpty(second) Then
            Dim subline = Label(second, True)
            subline.Margin = New W.Thickness(0, If(text.Children.Count = 0, 0, 3), 0, 0)
            text.Children.Add(subline)
        End If
        Return text
    End Function

    Protected Overrides Sub ClearContainerForItemOverride(element As W.DependencyObject, item As Object)
        realized.Remove(DirectCast(element, WC.ListBoxItem))
        MyBase.ClearContainerForItemOverride(element, item)
    End Sub
End Class
