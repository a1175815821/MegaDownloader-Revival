Option Explicit On
Imports System.Runtime.CompilerServices
Imports System.Windows.Forms.Integration
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WI = System.Windows.Input
Imports WM = System.Windows.Media
Imports Shapes = System.Windows.Shapes

Friend Interface IWorkspacePage
    Sub Build(page As WorkspaceDialog)
End Interface

Friend Module WorkspaceNavigation
    <Extension>
    Friend Function ShowPageDialog(Of T As {Form, IWorkspacePage})(dialog As T, owner As IWin32Window) As DialogResult
        WorkspaceDialog.Prepare(dialog, owner)
        Return dialog.ShowDialog(owner)
    End Function

    <Extension>
    Friend Sub ShowPage(Of T As {Form, IWorkspacePage})(dialog As T, owner As IWin32Window)
        WorkspaceDialog.Prepare(dialog, owner)
        dialog.Show()
    End Sub
End Module

''' <summary>The same native owner and modal lifetime as the main workspace. Only
''' the WPF visual tree is presented. The existing form owns the command handlers,
''' validation, cancellation tokens and the transaction that commits an edit.</summary>
Friend NotInheritable Partial Class WorkspaceDialog
    Public ReadOnly Ui As WorkspaceUi
    Public ReadOnly Options As ConfiguracionUI
    Public ReadOnly Host As ElementHost
    Public ReadOnly Owner As Form
    Public ReadOnly Head As WC.StackPanel
    Public ReadOnly Stack As WC.StackPanel
    Public ReadOnly Scroll As WC.ScrollViewer
    Public ReadOnly Body As WC.Grid
    Public ReadOnly Actions As WC.WrapPanel
    Public ReadOnly Sections As WC.StackPanel
    Public Property CompactCards As Boolean
    Public Property EscapeCommand As Action
    Public Property EnterCommand As Action
    Public Property Reopen As Action
    Private Shared ReadOnly pending As New ConditionalWeakTable(Of Form, ConfiguracionUI)()
    Private Shared ReadOnly pages As New ConditionalWeakTable(Of Form, WorkspaceDialog)()
    Private ReadOnly named As New Dictionary(Of String, W.FrameworkElement)(StringComparer.Ordinal)

    Public Shared Function Attached(window As Form) As WorkspaceDialog
        Dim result As WorkspaceDialog = Nothing
        If window IsNot Nothing Then pages.TryGetValue(window, result)
        Return result
    End Function

    Public Shared Function OptionsFor(owner As IWin32Window) As ConfiguracionUI
        Dim control = TryCast(owner, Control)
        If control Is Nothing Then Return Nothing
        Dim window = control.FindForm()
        If window Is Nothing Then Return Nothing
        Dim mainForm = TryCast(window, Main)
        If mainForm IsNot Nothing Then Return If(mainForm.ModernDesktop, mainForm.Config.ConfigUI, Nothing)
        Dim config As ConfiguracionUI = Nothing
        If pending.TryGetValue(window, config) Then Return config
        Return Attached(window)?.Options
    End Function

    Public Shared Sub Prepare(Of T As {Form, IWorkspacePage})(window As T, owner As IWin32Window)
        Dim config = OptionsFor(owner)
        If config Is Nothing Then Return
        Dim existing = Attached(window)
        If existing IsNot Nothing Then
            existing.Ui.SyncTheme(config)
            existing.Reopen?.Invoke()
            existing.Scroll.ScrollToTop()
            Return
        End If
        Dim waiting As ConfiguracionUI = Nothing
        If pending.TryGetValue(window, waiting) Then Return
        pending.Add(window, config)
        Dim origin = TryCast(owner, Control)?.FindForm()
        Dim initialize As EventHandler = Nothing
        initialize = Sub(sender, args)
                         RemoveHandler window.Load, initialize
                         pending.Remove(window)
                         If window.IsDisposed OrElse window.Disposing Then Return
                         Dim page = New WorkspaceDialog(window, config, origin)
                         pages.Add(window, page)
                         window.Build(page)
                         page.Mount()
                     End Sub
        AddHandler window.Load, initialize
    End Sub

    Private anchor As Form

    Private Sub New(window As Form, config As ConfiguracionUI, parent As Form)
        anchor = parent
        Owner = window
        Options = config
        Ui = New WorkspaceUi("Dialog", config)
        Head = Ui.Find(Of WC.StackPanel)("HeadActions")
        Stack = Ui.Find(Of WC.StackPanel)("PageStack")
        Scroll = Ui.Find(Of WC.ScrollViewer)("PageScroll")
        Body = Ui.Find(Of WC.Grid)("PageContent")
        Actions = Ui.Find(Of WC.WrapPanel)("Actions")
        Sections = Ui.Find(Of WC.StackPanel)("SectionsList")
        Host = New ElementHost With {.Name = "WorkspacePage", .Dock = DockStyle.Fill, .TabIndex = 0, .Child = Ui.Root}
        Ui.Label("PageTitle", Owner.Text)
        AddHandler Owner.TextChanged, Sub() Ui.Label("PageTitle", Owner.Text)
        AddHandler Ui.Root.PreviewKeyDown, AddressOf OnKey
        AddHandler Ui.Root.SizeChanged, Sub(sender, e)
                                            If Not e.HeightChanged Then Return
                                            Dim shortWindow = e.NewSize.Height < 510
                                            Ui.Find(Of WC.Border)("TopBar").Padding = New W.Thickness(19, If(shortWindow, 5, 13), 19, If(shortWindow, 5, 13))
                                            Ui.Find(Of WC.Border)("Footer").Padding = New W.Thickness(19, If(shortWindow, 6, 12), 19, If(shortWindow, 6, 12))
                                            Body.Margin = If(shortWindow, New W.Thickness(15, 8, 15, 8), New W.Thickness(19, 15, 19, 13))
                                        End Sub
        AddHandler Owner.Disposed, Sub() pages.Remove(Owner)
    End Sub

    Private Sub Mount()
        Owner.SuspendLayout()
        Try
            For Each original As Control In Owner.Controls
                original.Visible = False
            Next
            Owner.AcceptButton = Nothing
            Owner.CancelButton = Nothing
            Owner.AutoScroll = False
            Owner.Padding = Padding.Empty
            Owner.Controls.Add(Host)
            Host.BringToFront()
            Owner.ActiveControl = Host
        Finally
            Owner.ResumeLayout(True)
        End Try
        AddHandler Owner.Shown, Sub()
                                    If Host.Visible AndAlso Not Host.IsDisposed AndAlso Not Ui.Root.IsKeyboardFocusWithin Then Host.Focus()
                                End Sub
    End Sub

    Public Sub Configure(glyph As String, width As Integer, height As Integer, Optional minimumWidth As Integer = 520, Optional minimumHeight As Integer = 360)
        Ui.Icon("PageGlyph", glyph)
        Dim parent = If(Owner.Owner, anchor)
        Dim area = Screen.FromControl(If(parent, Owner)).WorkingArea
        Dim scale = Math.Max(1, Owner.DeviceDpi / 96.0)
        Owner.AutoSize = False
        Owner.MinimumSize = Size.Empty
        Owner.MaximumSize = Size.Empty
        Owner.FormBorderStyle = FormBorderStyle.Sizable
        Owner.MaximizeBox = True
        Owner.MinimumSize = New Size(Math.Min(area.Width, CInt(minimumWidth * scale)), Math.Min(area.Height, CInt(minimumHeight * scale)))
        Dim targetSize As New Size(Math.Min(CInt(width * scale), CInt(area.Width * 0.96)), Math.Min(CInt(height * scale), CInt(area.Height * 0.94)))
        Dim origin = If(parent Is Nothing OrElse parent.WindowState = FormWindowState.Minimized OrElse Not area.IntersectsWith(parent.Bounds), area, parent.Bounds)
        Dim x = Math.Max(area.Left, Math.Min(origin.Left + (origin.Width - targetSize.Width) \ 2, area.Right - targetSize.Width))
        Dim y = Math.Max(area.Top, Math.Min(origin.Top + (origin.Height - targetSize.Height) \ 2, area.Bottom - targetSize.Height))
        If Owner.StartPosition = FormStartPosition.Manual Then
            Owner.Size = targetSize
        Else
            Owner.Bounds = New Rectangle(New Point(x, y), targetSize)
        End If
        Owner.Icon = My.Resources.Resources.icono
        anchor = Nothing
    End Sub

    Private Sub OnKey(sender As Object, e As WI.KeyEventArgs)
        Dim picker = WorkspaceUi.FindAncestor(Of WC.DatePicker)(e.OriginalSource)
        If picker IsNot Nothing AndAlso (picker.IsDropDownOpen OrElse e.Key = WI.Key.Enter) Then Return
        Dim combo = WorkspaceUi.FindAncestor(Of WC.ComboBox)(e.OriginalSource)
        If combo IsNot Nothing AndAlso combo.IsDropDownOpen Then Return
        If e.Key = WI.Key.Escape AndAlso EscapeCommand IsNot Nothing Then
            e.Handled = True
            Ui.RunOnUi(EscapeCommand)
        ElseIf e.Key = WI.Key.Enter AndAlso EnterCommand IsNot Nothing AndAlso Not TypeOf e.OriginalSource Is WC.Button Then
            Dim text = TryCast(e.OriginalSource, WC.TextBox)
            If text IsNot Nothing AndAlso text.AcceptsReturn AndAlso WI.Keyboard.Modifiers <> WI.ModifierKeys.Control Then Return
            e.Handled = True
            Ui.RunOnUi(EnterCommand)
        End If
    End Sub

    Public Sub Subheading(value As String)
        Ui.Label("PageSubtitle", value)
        Ui.Display("PageSubtitle", Not String.IsNullOrEmpty(value))
    End Sub

    Public Sub Notice(value As String, Optional errorState As Boolean = False)
        Ui.Display("Footer", True)
        Ui.Label("PageNotice", value)
        Ui.Find(Of WC.TextBlock)("PageNotice").SetResourceReference(WC.TextBlock.ForegroundProperty, If(errorState, "Danger", "Muted"))
    End Sub

    Public Function Identify(Of T As W.FrameworkElement)(element As T, name As String, Optional caption As String = Nothing) As T
        If Not String.IsNullOrEmpty(name) Then
            element.Name = name
            If named.ContainsKey(name) Then Ui.Root.UnregisterName(name)
            Ui.Root.RegisterName(name, element)
            named(name) = element
        End If
        If Not String.IsNullOrEmpty(caption) Then W.Automation.AutomationProperties.SetName(element, caption)
        Return element
    End Function

    Public Function Glyph(key As String, Optional edge As Integer = 16) As Shapes.Path
        Dim result As New Shapes.Path With {.Data = DirectCast(Ui.Root.FindResource(key), WM.Geometry), .Height = edge, .Width = edge}
        result.SetResourceReference(W.FrameworkElement.StyleProperty, "Icon")
        Return result
    End Function

    Public Function ActionButton(caption As String, command As Action, Optional style As String = "Outline", Optional icon As String = Nothing, Optional name As String = Nothing) As WC.Button
        Dim button As New WC.Button With {.ToolTip = caption}
        If Not String.IsNullOrEmpty(style) Then button.SetResourceReference(W.FrameworkElement.StyleProperty, style)
        If icon Is Nothing Then
            button.Content = New WC.TextBlock With {.Text = caption}
        Else
            Dim content As New WC.DockPanel()
            content.Children.Add(Glyph(icon, 15))
            If style <> "Action" Then content.Children.Add(New WC.TextBlock With {.Text = caption, .Margin = New W.Thickness(8, 0, 0, 0)})
            button.Content = content
        End If
        AddHandler button.Click, Sub() Ui.RunOnUi(command)
        Return Identify(button, name, caption)
    End Function

    Public Function FooterButton(caption As String, command As Action, Optional primary As Boolean = False, Optional name As String = Nothing) As WC.Button
        Ui.Display("Footer", True)
        Dim button = ActionButton(caption, command, If(primary, "Primary", "Outline"), name:=name)
        button.Margin = New W.Thickness(8, 0, 0, 0)
        button.MinWidth = 90
        button.MaxWidth = 245
        button.MinHeight = 35
        Actions.Children.Add(button)
        Return button
    End Function

    Public Function Note(caption As String, Optional small As Boolean = True) As WC.TextBlock
        Dim result As New WC.TextBlock With {.Text = caption, .TextWrapping = W.TextWrapping.Wrap, .TextTrimming = W.TextTrimming.None}
        If small Then result.SetResourceReference(W.FrameworkElement.StyleProperty, "Small")
        Return result
    End Function

    Public Function Card(title As String, ParamArray content As W.FrameworkElement()) As WC.Border
        Dim layout As New WC.StackPanel()
        If Not String.IsNullOrEmpty(title) Then
            Dim heading = Note(title, False)
            heading.FontSize = 15
            heading.FontWeight = W.FontWeights.SemiBold
            heading.Margin = New W.Thickness(0, 0, 0, If(CompactCards, 6, 8))
            layout.Children.Add(heading)
        End If
        Dim gap = If(CompactCards, 3, 5)
        For Each element In content
            If element Is Nothing Then Continue For
            If element.Margin = New W.Thickness(0) Then element.Margin = New W.Thickness(0, gap, 0, gap)
            layout.Children.Add(element)
        Next
        Dim panel As New WC.Border With {.Padding = New W.Thickness(18, 14, 18, 13), .CornerRadius = New W.CornerRadius(11),
            .BorderThickness = New W.Thickness(1), .Margin = New W.Thickness(0, 0, 0, 12), .Child = layout}
        If CompactCards Then
            panel.Padding = New W.Thickness(16, 11, 16, 10)
            panel.Margin = New W.Thickness(0, 0, 0, 10)
        End If
        panel.SetResourceReference(WC.Border.BackgroundProperty, "Surface")
        panel.SetResourceReference(WC.Border.BorderBrushProperty, "Hair")
        Return panel
    End Function

    Public Function Row(caption As String, editor As W.FrameworkElement, Optional suffix As W.FrameworkElement = Nothing) As WC.Grid
        Dim label = Note(caption.TrimEnd(":"c, "："c), False)
        W.Automation.AutomationProperties.SetName(editor, label.Text)
        Return Pair(label, If(suffix Is Nothing, editor, Trailing(editor, suffix)), 0.43)
    End Function

    Public Function Pair(first As W.FrameworkElement, second As W.FrameworkElement, Optional split As Double = 0.5) As WC.Grid
        Dim panel As New WC.Grid()
        panel.ColumnDefinitions.Add(New WC.ColumnDefinition With {.Width = New W.GridLength(split, W.GridUnitType.Star)})
        panel.ColumnDefinitions.Add(New WC.ColumnDefinition With {.Width = New W.GridLength(1 - split, W.GridUnitType.Star)})
        first.Margin = New W.Thickness(0, 0, 14, 0)
        panel.Children.Add(first)
        WC.Grid.SetColumn(second, 1)
        panel.Children.Add(second)
        Return panel
    End Function

    Public Function Trailing(editor As W.FrameworkElement, last As W.FrameworkElement) As WC.DockPanel
        Dim panel As New WC.DockPanel()
        WC.DockPanel.SetDock(last, WC.Dock.Right)
        last.Margin = New W.Thickness(8, 0, 0, 0)
        panel.Children.Add(last)
        panel.Children.Add(editor)
        Return panel
    End Function

    ' Keep the leading selector usable even when translated commands are long.
    ' WPF can measure the real text widths before deciding to stack the two groups.
    Public Function Toolbar(leading As W.FrameworkElement, commands As W.FrameworkElement, minimum As Double) As WC.Panel
        Return New AdaptiveToolbar(leading, commands, minimum)
    End Function

    Private NotInheritable Class AdaptiveToolbar
        Inherits WC.Panel

        Private ReadOnly leading As W.FrameworkElement
        Private ReadOnly commands As W.FrameworkElement
        Private ReadOnly minimum As Double
        Private stacked As Boolean
        Private Const gap As Double = 8

        Public Sub New(editor As W.FrameworkElement, actions As W.FrameworkElement, minimumWidth As Double)
            leading = editor
            commands = actions
            minimum = minimumWidth
            Children.Add(leading)
            Children.Add(commands)
        End Sub

        Protected Overrides Function MeasureOverride(available As W.Size) As W.Size
            commands.Measure(New W.Size(Double.PositiveInfinity, available.Height))
            stacked = minimum + gap + commands.DesiredSize.Width > available.Width
            If stacked Then
                commands.Measure(available)
                leading.Measure(available)
                Return New W.Size(Math.Max(leading.DesiredSize.Width, commands.DesiredSize.Width),
                    leading.DesiredSize.Height + 3 + commands.DesiredSize.Height)
            End If
            Dim reserved = commands.DesiredSize.Width + gap
            leading.Measure(New W.Size(Math.Max(0, available.Width - reserved), available.Height))
            Return New W.Size(leading.DesiredSize.Width + reserved, Math.Max(leading.DesiredSize.Height, commands.DesiredSize.Height))
        End Function

        Protected Overrides Function ArrangeOverride(bounds As W.Size) As W.Size
            Dim right = Math.Min(bounds.Width, commands.DesiredSize.Width)
            If stacked Then
                Dim top = leading.DesiredSize.Height
                leading.Arrange(New W.Rect(0, 0, bounds.Width, top))
                commands.Arrange(New W.Rect(0, top + 3, bounds.Width, commands.DesiredSize.Height))
            Else
                leading.Arrange(New W.Rect(0, 0, Math.Max(0, bounds.Width - right - gap), bounds.Height))
                commands.Arrange(New W.Rect(bounds.Width - right, 0, right, bounds.Height))
            End If
            Return bounds
        End Function
    End Class

    Private activePopup As WorkspaceMenu

    Public Function Popup() As WorkspaceMenu
        If activePopup IsNot Nothing Then activePopup.Dispose()
        activePopup = New WorkspaceMenu(Ui, 288)
        Return activePopup
    End Function

    Public Function TableFrame(content As W.UIElement) As WC.Border
        Dim frame As New WC.Border With {.BorderThickness = New W.Thickness(1), .CornerRadius = New W.CornerRadius(10),
            .Child = content, .Padding = New W.Thickness(1, 3, 1, 3)}
        frame.SetResourceReference(WC.Border.BorderBrushProperty, "Hair")
        frame.SetResourceReference(WC.Border.BackgroundProperty, "Surface")
        Return frame
    End Function

    Public Sub AddBand(content As W.FrameworkElement, Optional weight As Double = 0)
        Scroll.Visibility = W.Visibility.Collapsed
        Dim row = New WC.RowDefinition With {.Height = If(weight <= 0, W.GridLength.Auto, New W.GridLength(weight, W.GridUnitType.Star))}
        WC.Grid.SetRow(content, Body.RowDefinitions.Count)
        Body.RowDefinitions.Add(row)
        Body.Children.Add(content)
    End Sub

    Public Function FooterCommand(source As CommandButton, name As String, Optional primary As Boolean = False) As WC.Button
        Ui.Display("Footer", True)
        Dim button = Command(source, name, If(primary, "Primary", "Outline"))
        button.Margin = New W.Thickness(8, 0, 0, 0)
        button.MinHeight = 35
        button.MaxWidth = 216
        Actions.Children.Add(button)
        Return button
    End Function

    Public Sub StatusFrom(source As Label)
        Notice(source.Text)
        AddHandler source.TextChanged, Sub() Notice(source.Text)
    End Sub

    Public Function Search(editor As WC.TextBox, hint As String, Optional width As Double = 244) As WC.Grid
        Dim layout As New WC.Grid With {.Width = width}
        editor.Padding = New W.Thickness(32, 4, 31, 4)
        W.Automation.AutomationProperties.SetName(editor, hint)
        Dim prompt = Note(hint)
        prompt.Margin = New W.Thickness(32, 0, 25, 0)
        prompt.TextWrapping = W.TextWrapping.NoWrap
        prompt.TextTrimming = W.TextTrimming.CharacterEllipsis
        prompt.IsHitTestVisible = False
        Dim icon = Glyph("Find", 14)
        icon.SetResourceReference(Shapes.Path.StrokeProperty, "Muted")
        icon.Margin = New W.Thickness(10, 0, 0, 0)
        icon.IsHitTestVisible = False
        icon.HorizontalAlignment = W.HorizontalAlignment.Left
        Dim clear = ActionButton(Language.GetText("UI_ClearSearch"), Sub()
                                                                        editor.Clear()
                                                                        editor.Focus()
                                                                    End Sub, "Action", "X")
        clear.Width = 30
        clear.HorizontalAlignment = W.HorizontalAlignment.Right
        Dim refresh As Action = Sub()
                                    prompt.Visibility = If(editor.Text.Length = 0, W.Visibility.Visible, W.Visibility.Collapsed)
                                    clear.Visibility = If(editor.Text.Length <> 0, W.Visibility.Visible, W.Visibility.Collapsed)
                                End Sub
        AddHandler editor.TextChanged, Sub() refresh()
        refresh()
        For Each child As W.UIElement In New W.UIElement() {editor, icon, prompt, clear}
            layout.Children.Add(child)
        Next
        Return layout
    End Function

    Public Function SectionButton(caption As String, glyphKey As String, command As Action, name As String) As WC.Button
        Ui.Display("Sections", True)
        Ui.Root.Resources("NavPad") = New W.Thickness(11, 4, 10, 4)
        Ui.Root.Resources("NavHeight") = 38.0
        Dim button = ActionButton(caption, command, "Nav", glyphKey, name)
        Sections.Children.Add(button)
        Return button
    End Function

    Public Sub Highlight(current As WC.Button)
        For Each button As WC.Button In Sections.Children.OfType(Of WC.Button)()
            button.SetResourceReference(W.FrameworkElement.StyleProperty, If(button Is current, "ActiveNav", "Nav"))
        Next
    End Sub

    Public Function Inline(ParamArray items As W.FrameworkElement()) As WC.WrapPanel
        Dim panel As New WC.WrapPanel With {.VerticalAlignment = W.VerticalAlignment.Center}
        For Each item In items
            item.Margin = New W.Thickness(0, 3, 10, 3)
            panel.Children.Add(item)
        Next
        Return panel
    End Function
End Class
