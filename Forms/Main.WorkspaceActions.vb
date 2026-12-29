Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WI = System.Windows.Input
Imports Scope = MegaDownloader.DownloadEstadoFilter.NavScope

Partial Public Class Main
    Private dragOrigin As W.Point
    Private dragCandidate As TransferRow
    Private draggingRow As TransferRow
    Private Const MoveFormat As String = "MegaDownloader.Workspace.Reorder"
    Private focusMenuItem As ToolStripMenuItem

    Private Shared Function DesktopPoint(element As W.FrameworkElement) As Drawing.Point
        Dim p = element.PointToScreen(New W.Point(0, element.ActualHeight))
        Return New Drawing.Point(CInt(p.X), CInt(p.Y))
    End Function

    Private Function NewWorkspaceMenu(Optional width As Double = 260) As WorkspaceMenu
        If currentMenu IsNot Nothing Then currentMenu.Dispose()
        currentMenu = New WorkspaceMenu(desktop, width)
        Return currentMenu
    End Function

    Private Shared Sub Command(menu As WorkspaceMenu, key As String, action As Action, Optional checked As Boolean = False)
        menu.Add(Language.GetText(key), action, active:=checked)
    End Sub

    Private Sub OpenDesktopMenu()
        Dim menu = NewWorkspaceMenu(340)
        menu.BeginTiles()
        For Each group As ToolStripMenuItem In MainMenuStrip.Items.OfType(Of ToolStripMenuItem)()
            If Not group.Available OrElse Not group.HasDropDownItems Then Continue For
            Dim target = group
            Dim glyph = If(target.Text = Language.GetText("&File"), "Folder", If(target.Text = Language.GetText("&Options"), "Gear",
                If(target.Text = Language.GetText("&Streaming"), "Video", "Issue")))
            menu.Group(WorkspaceMenu.Title(target.Text), glyph, Sub() menu.Commands(target.DropDownItems), target.Enabled)
        Next
        menu.Divider()
        menu.Group(Language.GetText("Studio_Theme"), "Sun", Sub() AppearanceMenu(menu))
        menu.Add(Language.GetText("Studio_RestoreSize"), Sub() RestoreMainBounds(True), "WindowSize", name:="RecommendedButton")
        menu.Add(Language.GetText("Studio_Classic"), Sub() DisableWorkspace(True), "Detail", name:="ClassicButton")
        menu.Show(desktop.Button("ToolsButton"))
    End Sub

    Private Sub AppearanceMenu(menu As WorkspaceMenu)
        For Each mode As ConfiguracionUI.ThemeModeType In [Enum].GetValues(GetType(ConfiguracionUI.ThemeModeType))
            Dim value = mode
            Command(menu, "Theme_" & mode.ToString(), Sub() SetDesktopTheme(value), Config.ConfigUI.Tema = value)
        Next
        menu.Divider()
        For Each accent As String In {"Rose", "Ocean", "Jade"}
            Dim choice = accent
            Command(menu, "Studio_" & choice, Sub()
                                                  Config.ConfigUI.Accent = choice
                                                  UpdateWorkspaceTheme()
                                                  SaveWorkspacePreferences()
                                              End Sub, Config.ConfigUI.Accent = choice)
        Next
    End Sub

    Private Sub OpenQueueTools()
        Dim menu = NewWorkspaceMenu()
        Command(menu, "Add links", Sub() AgregarLink())
        Command(menu, "UI_Schedule", Sub() OpenDownloadSchedule(Me, EventArgs.Empty))
        If CurrentFocus IsNot Nothing Then Command(menu, "Studio_EndFocus", Sub() EndFocus())
        Command(menu, "Retry all failed", Sub() RetryAllFailedMenuItem_Click(Me, EventArgs.Empty))
        Command(menu, "Clean completed", Sub() LimpiarCompletadosToolStripMenuItem_Click(Me, EventArgs.Empty))
        If taskList.SelectedItems.Count > 0 Then Command(menu, "Properties", Sub() PropiedadesToolStripMenuItem_Click(Me, EventArgs.Empty))
        menu.Show(desktop.Button("QueueTools"))
    End Sub

    Private Sub OpenDesktopSort()
        Dim menu = NewWorkspaceMenu()
        Dim labels As String() = {"Studio_Priority", "Name", "Size", "Progress"}
        For i As Integer = 0 To labels.Length - 1
            Dim value = CType(i, TransferProjection.SortOrder)
            Command(menu, labels(i), Sub()
                                              transfers.Reverse = value <> TransferProjection.SortOrder.Priority AndAlso transfers.Sort = value AndAlso Not transfers.Reverse
                                              transfers.Sort = value
                                              desktop.Button("SortButton").Content = Language.GetText(labels(CInt(value))) & If(value = TransferProjection.SortOrder.Priority, "", If(transfers.Reverse, " ↓", " ↑"))
                                              RefreshWorkspace(True)
                                          End Sub, transfers.Sort = value)
        Next
        menu.Show(desktop.Button("SortButton"))
    End Sub

    Private Sub DesktopKeyDown(sender As Object, e As WI.KeyEventArgs)
        If desktop Is Nothing Then Return
        Dim ctrl = (WI.Keyboard.Modifiers And WI.ModifierKeys.Control) <> 0
        If ctrl AndAlso e.Key = WI.Key.F Then
            desktopSearch.Focus()
            desktopSearch.SelectAll()
        ElseIf desktopSearch.IsKeyboardFocusWithin Then
            If e.Key = WI.Key.Escape Then
                desktopSearch.Clear()
            ElseIf e.Key = WI.Key.Enter Then
                ApplyDesktopSearch()
            Else
                Return
            End If
        ElseIf ctrl AndAlso e.Key = WI.Key.V Then
            PasteToWorkspace()
        ElseIf ctrl AndAlso e.Key = WI.Key.N Then
            AgregarLink()
        ElseIf desktopMode = WorkspaceMode.Inbox Then
            If e.Key = WI.Key.Enter AndAlso inboxList.IsKeyboardFocusWithin Then
                ImportInboxSelection()
            ElseIf e.Key = WI.Key.Delete AndAlso inboxList.IsKeyboardFocusWithin Then
                RemoveInboxSelection()
            Else
                Return
            End If
        ElseIf taskList.IsKeyboardFocusWithin AndAlso taskList.SelectedItems.Count > 0 Then
            Dim row = DirectCast(taskList.SelectedItem, TransferRow)
            Select Case e.Key
                Case WI.Key.Delete
                    EliminarMenuItem_Click(Me, EventArgs.Empty)
                Case WI.Key.Apps
                    ShowTransferMenu(DesktopPoint(desktop.Button("QueueTools")))
                Case WI.Key.Return
                    PropiedadesToolStripMenuItem_Click(Me, EventArgs.Empty)
                Case WI.Key.Left, WI.Key.Right
                    If row.IsGroup Then
                        transfers.Expand(row.Group, e.Key = WI.Key.Right)
                        RefreshWorkspace(True)
                    ElseIf e.Key = WI.Key.Left AndAlso desktopMode = WorkspaceMode.Transfers Then
                        taskList.SelectedItem = desktopRows.Find(Function(candidate) candidate.Item Is row.Group)
                    End If
                Case Else
                    Return
            End Select
        Else
            Return
        End If
        e.Handled = True
    End Sub

    Private Sub TransferDoubleClick(sender As Object, e As WI.MouseButtonEventArgs)
        If WorkspaceUi.FindAncestor(Of WC.Button)(e.OriginalSource) IsNot Nothing Then Return
        Dim row = TryCast(WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(e.OriginalSource)?.DataContext, TransferRow)
        If row Is Nothing Then Return
        e.Handled = True
        If row.IsGroup Then
            ToggleGroup(row)
        Else
            PropiedadesToolStripMenuItem_Click(Me, EventArgs.Empty)
        End If
    End Sub

    Private Sub ToggleDesktopGroup(sender As Object, e As W.RoutedEventArgs)
        Dim button = TryCast(e.OriginalSource, WC.Button)
        If button Is Nothing OrElse TryCast(button.Tag, String) <> "ToggleGroup" Then Return
        e.Handled = True
        ToggleGroup(DirectCast(button.DataContext, TransferRow))
    End Sub

    Private Sub ToggleGroup(row As TransferRow)
        transfers.Expand(row.Group, Not transfers.IsExpanded(row.Group))
        RefreshWorkspace(True)
    End Sub

    Private Sub TransferRightMouseDown(sender As Object, e As WI.MouseButtonEventArgs)
        Dim container = WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(e.OriginalSource)
        If container Is Nothing Then Return
        If Not container.IsSelected Then taskList.SelectedItem = container.DataContext
        e.Handled = True
    End Sub

    Private Sub TransferRightClick(sender As Object, e As WI.MouseButtonEventArgs)
        If WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(e.OriginalSource) Is Nothing Then Return
        e.Handled = True
        ' Open after release: a light-dismiss Popup can treat the opening button's
        ' mouse-up outside its surface as a dismissal when opened on mouse-down.
        ShowTransferMenu(Cursor.Position)
    End Sub

    Private Sub ShowTransferMenu(point As Drawing.Point)
        If Not WorkspaceReady() OrElse taskList.SelectedItems.Count = 0 Then Return
        If focusMenuItem Is Nothing Then
            focusMenuItem = New ToolStripMenuItem With {.Name = "FocusTransfer"}
            AddHandler focusMenuItem.Click, Sub() ToggleDesktopFocus()
            MenuDescarga.Items.Insert(0, focusMenuItem)
        End If
        Dim panel = NewWorkspaceMenu(296)
        savedDesktopSelection = taskList.SelectedItems.Cast(Of TransferRow)().Select(Function(row) row.Item).ToList()
        Dim target = DirectCast(taskList.SelectedItem, TransferRow)
        focusMenuItem.Available = taskList.SelectedItems.Count = 1
        focusMenuItem.Text = Language.GetText(If(target.IsFocused, "Studio_EndFocus", "Studio_Focus"))
        focusMenuItem.Enabled = EstadoAplicacion = TipoEstadoAplicacion.Descargando AndAlso target.Item.DescargaEstado() <> Estado.Completado
        ResetColumnsMenuItem.Available = False
        sepColumnsMenuItem.Available = False
        panel.Commands(PrepareDownloadContextMenu().Items)
        panel.Show(location:=point, done:=Sub()
                                             savedDesktopSelection = Nothing
                                             focusMenuItem.Available = False
                                             ResetColumnsMenuItem.Available = True
                                             sepColumnsMenuItem.Available = True
                                         End Sub)
    End Sub

    Private Sub ToggleDesktopFocus()
        If Not WorkspaceReady() Then Return
        Dim selection = SelectedTransfers
        If selection.Count <> 1 Then Return
        Dim target = DirectCast(selection(0), IDescarga)
        Dim active = CurrentFocus
        If active IsNot Nothing AndAlso If(TypeOf target Is Paquete, active.Includes(DirectCast(target, Paquete)), active.Includes(DirectCast(target, Fichero))) Then
            EndFocus()
        Else
            Dim message = BeginFocus(target)
            If Not String.IsNullOrEmpty(message) Then ToastForm.ShowToast(Me, message)
        End If
        RefreshWorkspace(False)
    End Sub

    Private Sub SelectedTransferAction()
        If taskList.SelectedItems.Count <> 1 OrElse Not WorkspaceReady() Then Return
        Dim item = SelectedTransfer
        Select Case TryCast(desktop.Button("TaskAction").Tag, String)
            Case "Pause"
                Dim group = TryCast(item, Paquete)
                Dim files = If(group Is Nothing, New List(Of Fichero) From {DirectCast(item, Fichero)}, group.SnapshotFicheros())
                For Each file In files
                    If file.DescargaEstado() = Estado.EnCola OrElse file.DescargaEstado() = Estado.Pausado Then
                        file.PausaIndividual = True
                    Else
                        PonerFicheroEnPausa(file)
                    End If
                Next
                PeticionGuardadoFichero = Now
            Case "QueueWait_UnpauseSelected"
                UnpauseSelectedFiles(Me, EventArgs.Empty)
            Case "Force download"
                ForceDownloadStripMenuItem_Click(Me, EventArgs.Empty)
            Case "Reset"
                ResetToolStripMenuItem_Click(Me, EventArgs.Empty)
            Case "See error"
                VerErrorToolStripMenuItem_Click(Me, EventArgs.Empty)
            Case "Properties"
                PropiedadesToolStripMenuItem_Click(Me, EventArgs.Empty)
            Case Else
                ShowTransferMenu(DesktopPoint(desktop.Button("TaskAction")))
        End Select
        RefreshWorkspace(False)
    End Sub

    Private Sub TransferMouseDown(sender As Object, e As WI.MouseButtonEventArgs)
        dragCandidate = Nothing
        If e.ClickCount <> 1 OrElse WorkspaceUi.FindAncestor(Of WC.Button)(e.OriginalSource) IsNot Nothing Then Return
        dragOrigin = e.GetPosition(taskList)
        dragCandidate = TryCast(WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(e.OriginalSource)?.DataContext, TransferRow)
    End Sub

    Private Sub TransferMouseMove(sender As Object, e As WI.MouseEventArgs)
        If e.LeftButton <> WI.MouseButtonState.Pressed Then dragCandidate = Nothing
        If dragCandidate Is Nothing OrElse taskList.SelectedItems.Count <> 1 OrElse taskList.SelectedItem IsNot dragCandidate OrElse
           transfers.Sort <> TransferProjection.SortOrder.Priority OrElse Not WorkspaceReady() Then Return
        Dim pos = e.GetPosition(taskList)
        If Math.Abs(pos.X - dragOrigin.X) < W.SystemParameters.MinimumHorizontalDragDistance AndAlso
           Math.Abs(pos.Y - dragOrigin.Y) < W.SystemParameters.MinimumVerticalDragDistance Then Return
        draggingRow = dragCandidate
        dragCandidate = Nothing
        Try
            W.DragDrop.DoDragDrop(taskList, New W.DataObject(MoveFormat, "move"), W.DragDropEffects.Move)
        Finally
            draggingRow = Nothing
        End Try
    End Sub

    Private Function DropTarget(e As W.DragEventArgs) As TransferRow
        If draggingRow Is Nothing OrElse Not e.Data.GetDataPresent(MoveFormat) Then Return Nothing
        Dim row = TryCast(WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(e.OriginalSource)?.DataContext, TransferRow)
        If row Is Nothing OrElse row.Item Is draggingRow.Item OrElse row.IsGroup <> draggingRow.IsGroup Then Return Nothing
        If Not row.IsGroup AndAlso row.Group IsNot draggingRow.Group Then Return Nothing
        Return row
    End Function

    Private Sub DesktopDragOver(sender As Object, e As W.DragEventArgs)
        e.Handled = True
        e.Effects = W.DragDropEffects.None
        If draggingRow IsNot Nothing Then
            If DropTarget(e) IsNot Nothing Then e.Effects = W.DragDropEffects.Move
        ElseIf e.Data.GetDataPresent(W.DataFormats.UnicodeText) OrElse e.Data.GetDataPresent(W.DataFormats.Text) OrElse e.Data.GetDataPresent(W.DataFormats.FileDrop) Then
            e.Effects = W.DragDropEffects.Copy
        End If
    End Sub

    Private Sub DesktopDrop(sender As Object, e As W.DragEventArgs)
        e.Handled = True
        Dim row = DropTarget(e)
        If row IsNot Nothing AndAlso WorkspaceReady() Then
            Dim item = WorkspaceUi.FindAncestor(Of WC.ListBoxItem)(e.OriginalSource)
            Dim below = e.GetPosition(item).Y > item.ActualHeight / 2
            Dim edge = If(below, BrightIdeasSoftware.DropTargetLocation.BelowItem, BrightIdeasSoftware.DropTargetLocation.AboveItem)
            If RealizarMovimiento(draggingRow.Item, row.Item, edge) Then
                ReordenarPrioridadPaquetes(True)
                PeticionGuardadoFichero = Now
            End If
            Return
        End If
        Dim text = If(TryCast(e.Data.GetData(W.DataFormats.UnicodeText), String), TryCast(e.Data.GetData(W.DataFormats.Text), String))
        If Not String.IsNullOrEmpty(text) Then
            ReceiveWorkspaceText(text)
            Return
        End If
        Dim files = TryCast(e.Data.GetData(W.DataFormats.FileDrop), String())
        If files IsNot Nothing Then
            If desktopMode = WorkspaceMode.Collections AndAlso files.Length = 1 AndAlso IO.Directory.Exists(files(0)) Then
                CompareCollectionFolder(files(0))
                Return
            End If
            Dim data As New DataObject(DataFormats.FileDrop, files)
            Main_DragDrop(Me, New DragEventArgs(data, 0, 0, 0, DragDropEffects.Copy, DragDropEffects.Copy))
        End If
    End Sub
End Class
