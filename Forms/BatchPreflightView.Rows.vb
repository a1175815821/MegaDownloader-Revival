Imports System.ComponentModel
Imports W = System.Windows
Imports WM = System.Windows.Media
Imports PreviewNode = MegaDownloader.PreflightTree.Node

Partial Public NotInheritable Class BatchPreflightView
    ' WPF reads these bindings only when a row is realized. Do not allocate a
    ' visual, a formatted size, a tooltip or a thumbnail per imported file.
    Private NotInheritable Class BrowserRow
        Implements INotifyPropertyChanged
        Private ReadOnly owner As BatchPreflightView
        Public ReadOnly Node As PreviewNode
        Public Event PropertyChanged As PropertyChangedEventHandler Implements INotifyPropertyChanged.PropertyChanged

        Public Sub New(parent As BatchPreflightView, item As PreviewNode)
            owner = parent
            Node = item
        End Sub

        Public Sub Refresh()
            RaiseEvent PropertyChanged(Me, New PropertyChangedEventArgs(String.Empty))
        End Sub

        Public ReadOnly Property Checked As Boolean?
            Get
                If Node.CheckState = CheckState.Indeterminate Then Return Nothing
                Return Node.CheckState = CheckState.Checked
            End Get
        End Property
        Public ReadOnly Property Eligible As Boolean
            Get
                Return Node.EligibleCount > 0
            End Get
        End Property
        Public ReadOnly Property Thumbnail As System.Windows.Media.Imaging.BitmapSource
            Get
                Dim bitmap As System.Windows.Media.Imaging.BitmapSource = Nothing
                If Not Node.IsFolder AndAlso owner.previewEnabled AndAlso owner.previewInventory Is owner.comparison Then owner.thumbnails.TryGetValue(Node.Entry, bitmap)
                Return bitmap
            End Get
        End Property
        Public ReadOnly Property Title As String
            Get
                Return Node.Name
            End Get
        End Property
        Public ReadOnly Property Kind As String
            Get
                Return If(Node.IsFolder, "", owner.kindLabels(Node.Entry.Category))
            End Get
        End Property
        Public ReadOnly Property KindWidth As W.GridLength
            Get
                Return owner.KindColumn()
            End Get
        End Property
        Public ReadOnly Property PathWidth As W.GridLength
            Get
                Return owner.LocationColumn()
            End Get
        End Property
        Public ReadOnly Property Location As String
            Get
                If Node.IsFolder OrElse Node.Entry.Source Is Nothing Then Return ""
                Dim file = Node.Entry.Source
                Return String.Join("\", {file.FolderName, file.Path}.Where(Function(s) Not String.IsNullOrEmpty(s)))
            End Get
        End Property
        Public ReadOnly Property SizeText As String
            Get
                If Node.UnknownSizes = Node.MatchCount Then Return "—"
                Return WorkspaceUi.FormatSize(Node.SizeBytes) & If(Node.UnknownSizes > 0, "+", "")
            End Get
        End Property
        Public ReadOnly Property Status As String
            Get
                If Node.IsFolder Then Return owner.FolderSelectionStatus(Node)
                If owner.comparison IsNot Nothing AndAlso Node.Entry.State = BatchLinkPreflight.LinkState.Ready Then Return owner.matchLabels(owner.comparison.State(Node.Entry))
                Return owner.statusLabels(Node.Entry.State)
            End Get
        End Property
        Public ReadOnly Property Hint As String
            Get
                If Node.IsFolder Then Return Title & vbCrLf & Language.GetText("Preflight_FolderHint")
                Dim alternative = If(owner.comparison Is Nothing, "", owner.comparison.CandidatePath(Node.Entry))
                Return String.Join(vbCrLf, {Title, Location, Kind & "  ·  " & SizeText, Status, alternative, Node.Entry.Detail}.Where(Function(s) Not String.IsNullOrEmpty(s)))
            End Get
        End Property
        Public ReadOnly Property StatusBrush As WM.Brush
            Get
                If Node.IsFolder Then Return owner.browser.Brush("Muted")
                Select Case Node.Entry.State
                    Case BatchLinkPreflight.LinkState.Invalid : Return owner.browser.Brush("Danger")
                    Case BatchLinkPreflight.LinkState.Unavailable : Return owner.browser.Brush("Gold")
                    Case BatchLinkPreflight.LinkState.Ready
                        If owner.comparison Is Nothing Then Return owner.browser.Brush("Green")
                        Select Case owner.comparison.State(Node.Entry)
                            Case LocalComparison.Match.SamePathAndSize : Return owner.browser.Brush("Green")
                            Case LocalComparison.Match.Missing : Return owner.browser.Brush("Blue")
                            Case Else : Return owner.browser.Brush("Gold")
                        End Select
                End Select
                Return owner.browser.Brush("Muted")
            End Get
        End Property
        Public ReadOnly Property Indent As W.Thickness
            Get
                Return New W.Thickness(If(owner.query.Flat, 4, Math.Min(If(owner.narrow, 3, 8), Node.Depth) * 14), 0, 5, 0)
            End Get
        End Property
        Public ReadOnly Property Weight As W.FontWeight
            Get
                Return If(Node.IsFolder, W.FontWeights.SemiBold, W.FontWeights.Normal)
            End Get
        End Property
        Public ReadOnly Property IconBrush As WM.Brush
            Get
                Return owner.browser.Brush(If(Node.IsFolder, "Gold", If(Node.Entry.Category = "Images", "Green", If(Node.Entry.Category = "Video", "Blue", "Muted"))))
            End Get
        End Property
        Public ReadOnly Property Glyph As WM.Geometry
            Get
                Return WorkspaceUi.FileSymbol(owner.browser, Title, Node.IsFolder)
            End Get
        End Property
        Public ReadOnly Property Chevron As WM.Geometry
            Get
                Return DirectCast(owner.browser.Root.FindResource(If(owner.tree.IsExpanded(Node), "Down", "Right")), WM.Geometry)
            End Get
        End Property
        Public ReadOnly Property Expander As W.Visibility
            Get
                If owner.query.Flat Then Return W.Visibility.Collapsed
                Return If(Node.IsFolder AndAlso Node.HasVisibleChildren, W.Visibility.Visible, W.Visibility.Hidden)
            End Get
        End Property
    End Class
End Class
