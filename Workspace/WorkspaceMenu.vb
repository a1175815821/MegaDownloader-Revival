Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WP = System.Windows.Controls.Primitives
Imports WI = System.Windows.Input
Imports WM = System.Windows.Media
Imports Shapes = System.Windows.Shapes

''' <summary>A light-dismiss WPF command panel. Native commands are only used for
''' their enablement and handlers. Navigating a group replaces the current page.</summary>
Friend NotInheritable Class WorkspaceMenu
    Implements IDisposable

    Private ReadOnly ui As WorkspaceUi
    Private ReadOnly flyout As New WP.Popup With {.StaysOpen = False, .AllowsTransparency = True}
    Private ReadOnly page As New WC.StackPanel()
    Private ReadOnly body As New WC.ScrollViewer With {.VerticalScrollBarVisibility = WC.ScrollBarVisibility.Auto,
        .HorizontalScrollBarVisibility = WC.ScrollBarVisibility.Disabled, .Focusable = False}
    Private ReadOnly trail As New Stack(Of Action)()
    Private ReadOnly surface As WC.Border
    Private entryPoint As W.FrameworkElement
    Private pendingDivider As Boolean
    Private running As Boolean
    Private afterClose As Action
    Private tiles As WC.Primitives.UniformGrid

    Public Sub New(view As WorkspaceUi, Optional width As Double = 260)
        ui = view
        surface = New WC.Border With {.CornerRadius = New W.CornerRadius(12), .Width = width, .Padding = New W.Thickness(7),
            .BorderThickness = New W.Thickness(1), .Child = body, .UseLayoutRounding = True, .SnapsToDevicePixels = True}
        surface.Resources.MergedDictionaries.Add(ui.Root.Resources)
        surface.SetResourceReference(WC.Border.BackgroundProperty, "Surface")
        surface.SetResourceReference(WC.Border.BorderBrushProperty, "Track")
        surface.SetResourceReference(W.Documents.TextElement.ForegroundProperty, "Ink")
        W.Documents.TextElement.SetFontFamily(surface, ui.Root.FontFamily)
        W.Documents.TextElement.SetFontSize(surface, 13)
        WI.KeyboardNavigation.SetTabNavigation(surface, WI.KeyboardNavigationMode.Cycle)
        WI.KeyboardNavigation.SetDirectionalNavigation(surface, WI.KeyboardNavigationMode.Cycle)
        body.Content = page
        flyout.Child = surface
        AddHandler surface.PreviewKeyDown, AddressOf OnKey
        AddHandler flyout.Opened, Sub() FocusFirst()
        AddHandler flyout.Closed, Sub()
                                      If Not running Then Finish()
                                  End Sub
        AddHandler ui.Root.Unloaded, AddressOf UnloadMenu
    End Sub

    Public ReadOnly Property Content As WC.Border
        Get
            Return surface
        End Get
    End Property

    Private Sub UnloadMenu(sender As Object, args As W.RoutedEventArgs)
        Dispose()
    End Sub

    Private Sub FocusFirst()
        surface.UpdateLayout()
        page.MoveFocus(New WI.TraversalRequest(WI.FocusNavigationDirection.First))
    End Sub

    Private Sub OnKey(sender As Object, e As WI.KeyEventArgs)
        If e.Key = WI.Key.Escape OrElse e.Key = WI.Key.Left OrElse e.Key = WI.Key.Back Then
            e.Handled = True
            If trail.Count > 0 Then
                GoBack()
            Else
                flyout.IsOpen = False
                If entryPoint IsNot Nothing Then entryPoint.Focus()
            End If
        ElseIf e.Key = WI.Key.Down OrElse e.Key = WI.Key.Up Then
            Dim focused = TryCast(WI.Keyboard.FocusedElement, W.UIElement)
            If focused IsNot Nothing Then e.Handled = focused.MoveFocus(New WI.TraversalRequest(If(e.Key = WI.Key.Down, WI.FocusNavigationDirection.Next, WI.FocusNavigationDirection.Previous)))
        End If
    End Sub

    Public Sub Show(Optional anchor As W.FrameworkElement = Nothing, Optional location As Drawing.Point? = Nothing, Optional done As Action = Nothing)
        entryPoint = If(anchor, ui.Root)
        afterClose = done
        body.MaxHeight = Math.Max(138, Math.Min(540, ui.Root.ActualHeight - 96))
        flyout.PlacementTarget = entryPoint
        If location.HasValue Then
            Dim p = entryPoint.PointFromScreen(New W.Point(location.Value.X, location.Value.Y))
            flyout.Placement = WP.PlacementMode.RelativePoint
            flyout.HorizontalOffset = p.X
            flyout.VerticalOffset = p.Y
        Else
            flyout.Placement = WP.PlacementMode.Bottom
            flyout.HorizontalOffset = If(entryPoint.TranslatePoint(New W.Point(), ui.Root).X < surface.Width, 0, entryPoint.ActualWidth - surface.Width)
            flyout.VerticalOffset = 5
        End If
        flyout.IsOpen = True
    End Sub

    Public Sub BeginTiles()
        tiles = New WC.Primitives.UniformGrid With {.Columns = 2}
        page.Children.Add(tiles)
    End Sub

    Public Sub Divider()
        pendingDivider = True
        tiles = Nothing
    End Sub

    Private Sub GoBack()
        Dim previous = trail.Pop()
        previous()
        body.ScrollToTop()
        FocusFirst()
    End Sub

    Public Sub Group(caption As String, glyph As String, build As Action, Optional enabled As Boolean = True)
        Add(caption, Sub()
                         Dim previous = page.Children.Cast(Of W.UIElement)().ToArray()
                         trail.Push(Sub()
                                        page.Children.Clear()
                                        For Each child In previous
                                            page.Children.Add(child)
                                        Next
                                    End Sub)
                         page.Children.Clear()
                         tiles = Nothing
                         pendingDivider = False
                         Add(caption, AddressOf GoBack, "Back", keepOpen:=True)
                         Divider()
                         build()
                         body.ScrollToTop()
                         FocusFirst()
                     End Sub, glyph, enabled:=enabled, keepOpen:=True, branch:=True)
    End Sub

    Public Sub Add(caption As String, command As Action, Optional glyph As String = Nothing, Optional active As Boolean = False,
                   Optional enabled As Boolean = True, Optional keepOpen As Boolean = False, Optional branch As Boolean = False,
                   Optional name As String = Nothing)
        If pendingDivider AndAlso page.Children.Count > 0 Then
            page.Children.Add(New WC.Border With {.Height = 1, .Background = ui.Brush("Hair"), .Margin = New W.Thickness(9, 5, 9, 5)})
        End If
        pendingDivider = False
        Dim panel As New WC.DockPanel()
        Dim button As New WC.Button With {.Content = panel, .IsEnabled = enabled, .ToolTip = caption,
            .HorizontalContentAlignment = W.HorizontalAlignment.Stretch, .Padding = New W.Thickness(10, 7, 9, 7), .MinHeight = 35}
        W.Automation.AutomationProperties.SetName(button, caption)
        If name IsNot Nothing Then button.Name = name
        If active OrElse branch Then panel.Children.Add(Symbol(If(active, "Check", "Right"), True))
        If glyph IsNot Nothing Then panel.Children.Add(Symbol(glyph, False))
        panel.Children.Add(New WC.TextBlock With {.Text = caption, .TextWrapping = W.TextWrapping.Wrap, .TextTrimming = W.TextTrimming.None})
        If active Then
            button.Background = ui.Brush("Tint")
            button.Foreground = ui.Brush("Accent")
        End If
        AddHandler button.Click, Sub(sender, args)
                                     If keepOpen Then
                                         command()
                                         Return
                                     End If
                                     running = True
                                     Try
                                         flyout.IsOpen = False
                                         ui.RunOnUi(command)
                                     Finally
                                         running = False
                                         Finish()
                                     End Try
                                 End Sub
        If tiles Is Nothing Then
            page.Children.Add(button)
        Else
            button.Background = ui.Brush("Soft")
            button.MinHeight = 50
            button.Margin = New W.Thickness(3)
            tiles.Children.Add(button)
        End If
    End Sub

    Private Function Symbol(key As String, right As Boolean) As Shapes.Path
        Dim edge = If(right, 10.0, 15.0)
        Dim path As New Shapes.Path With {.Width = edge, .Height = edge, .Data = DirectCast(ui.Root.FindResource(key), WM.Geometry),
            .Stroke = ui.Brush(If(right AndAlso key = "Right", "Muted", "Accent")), .Margin = If(right, New W.Thickness(7, 0, 0, 0), New W.Thickness(0, 0, 10, 0))}
        path.SetResourceReference(W.FrameworkElement.StyleProperty, "Icon")
        WC.DockPanel.SetDock(path, If(right, WC.Dock.Right, WC.Dock.Left))
        Return path
    End Function

    Public Shared Function Title(value As String) As String
        Return Text.RegularExpressions.Regex.Replace(value, "\s*[（(]&[a-zA-Z][）)]", "").Replace("&&", ChrW(1).ToString()).Replace("&", "").Replace(ChrW(1), "&"c).Trim()
    End Function

    Public Sub Commands(items As ToolStripItemCollection)
        For Each item As ToolStripItem In items
            If Not item.Available OrElse item.Name = "ModernDesktopCommand" Then Continue For
            If TypeOf item Is ToolStripSeparator Then
                Divider()
                Continue For
            End If
            Dim target = TryCast(item, ToolStripMenuItem)
            If target Is Nothing Then Continue For
            If target.HasDropDownItems Then
                Group(Title(target.Text), Nothing, Sub() Commands(target.DropDownItems), target.Enabled)
            Else
                Add(Title(target.Text), Sub() target.PerformClick(), active:=target.Checked, enabled:=target.Enabled)
            End If
        Next
    End Sub

    Private Sub Finish()
        Dim callback = afterClose
        afterClose = Nothing
        callback?.Invoke()
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        RemoveHandler ui.Root.Unloaded, AddressOf UnloadMenu
        flyout.IsOpen = False
        If Not running Then Finish()
        flyout.Child = Nothing
        surface.Resources.MergedDictionaries.Clear()
        trail.Clear()
        page.Children.Clear()
    End Sub
End Class
