Imports System.ComponentModel
Imports W = System.Windows
Imports WM = System.Windows.Media
Imports Scope = MegaDownloader.DownloadEstadoFilter.NavScope
Imports Snapshot = System.Collections.Generic.List(Of System.Collections.Generic.KeyValuePair(Of MegaDownloader.Paquete, System.Collections.Generic.List(Of MegaDownloader.Fichero)))

''' <summary>View state is separate from the live download queue. Display sorting
''' must never change scheduling priority. Row containers are recycled by WPF.</summary>
Friend NotInheritable Class TransferProjection
    Public Enum SortOrder
        Priority
        Name
        Size
        Progress
    End Enum

    Public ReadOnly Expanded As New HashSet(Of Paquete)()
    Public ReadOnly CollapsedMatches As New HashSet(Of Paquete)()
    Public ReadOnly Counts(4) As Integer
    Public ReadOnly Ui As WorkspaceUi
    Public Query As String = ""
    Public Filter As Scope
    Public Sort As SortOrder
    Public Reverse As Boolean
    Public Compact As Boolean
    Public Focus As DownloadFocus
    Public Collection As Paquete
    Public Review As CollectionReview
    Public GapsOnly As Boolean
    Public ReadOnly Groups As New List(Of Paquete)()

    Public Sub New(view As WorkspaceUi)
        Ui = view
    End Sub

    Public Function IsExpanded(package As Paquete) As Boolean
        If Query.Length > 0 OrElse Filter <> Scope.All Then Return Not CollapsedMatches.Contains(package)
        Return Expanded.Contains(package)
    End Function

    Public Sub Expand(package As Paquete, value As Boolean)
        If Query.Length > 0 OrElse Filter <> Scope.All Then
            If value Then CollapsedMatches.Remove(package) Else CollapsedMatches.Add(package)
        Else
            If value Then Expanded.Add(package) Else Expanded.Remove(package)
        End If
    End Sub

    Private Function Ordered(Of T As IDescarga)(values As IEnumerable(Of T)) As IEnumerable(Of T)
        Select Case Sort
            Case SortOrder.Name
                Return If(Reverse, values.OrderByDescending(Function(item) item.DescargaNombre(), StringComparer.CurrentCultureIgnoreCase),
                                   values.OrderBy(Function(item) item.DescargaNombre(), StringComparer.CurrentCultureIgnoreCase))
            Case SortOrder.Size
                Return If(Reverse, values.OrderByDescending(Function(item) item.DescargaTamanoBytes()), values.OrderBy(Function(item) item.DescargaTamanoBytes()))
            Case SortOrder.Progress
                Return If(Reverse, values.OrderByDescending(Function(item) item.DescargaPorcentaje()), values.OrderBy(Function(item) item.DescargaPorcentaje()))
            Case Else
                Return values
        End Select
    End Function

    Private Function Contains(text As String) As Boolean
        Return text IsNot Nothing AndAlso text.IndexOf(Query, StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Public Function Build(snapshot As Snapshot) As List(Of TransferRow)
        Dim rows As New List(Of TransferRow)()
        Dim byPackage As New Dictionary(Of Paquete, List(Of Fichero))(snapshot.Count)
        For Each pair In snapshot
            byPackage(pair.Key) = pair.Value
        Next
        Expanded.IntersectWith(byPackage.Keys)
        CollapsedMatches.IntersectWith(byPackage.Keys)
        Groups.Clear()
        Array.Clear(Counts, 0, Counts.Length)
        For Each package In Ordered(snapshot.Select(Function(pair) pair.Key))
            Dim full = byPackage(package)
            Dim packScope = DownloadEstadoFilter.ScopeOf(package.DescargaEstado())
            Dim flags As Integer = 1 << CInt(packScope)
            Dim whole = Query.Length = 0 OrElse Contains(package.DescargaNombre())
            Dim expandGroup = IsExpanded(package)
            Dim includeGroup = whole AndAlso (Filter = Scope.All OrElse Filter = packScope)
            Dim children As List(Of Fichero) = Nothing
            If (Collection Is Nothing AndAlso expandGroup) OrElse Collection Is package Then
                children = If(whole AndAlso Filter = Scope.All AndAlso Not GapsOnly, full, New List(Of Fichero)())
            End If
            For Each file In full
                Dim childScope = DownloadEstadoFilter.ScopeOf(file.DescargaEstado())
                flags = flags Or (1 << CInt(childScope))
                If Filter <> Scope.All AndAlso Filter <> childScope Then Continue For
                If GapsOnly AndAlso (Review Is Nothing OrElse Review.State(file) <> LocalComparison.Match.Missing) Then Continue For
                If Not whole AndAlso Not Contains(file.DescargaNombre()) AndAlso Not Contains(file.RutaRelativa) Then Continue For
                includeGroup = True
                If children IsNot Nothing AndAlso children IsNot full Then children.Add(file)
            Next
            Counts(0) += 1
            For index As Integer = 1 To 4
                If (flags And (1 << index)) <> 0 Then Counts(index) += 1
            Next
            If Not includeGroup Then Continue For
            Groups.Add(package)
            If Collection Is Nothing Then rows.Add(New TransferRow(Me, package, package, full.Count))
            If children IsNot Nothing Then
                For Each file In Ordered(children)
                    rows.Add(New TransferRow(Me, file, package, 0))
                Next
            End If
        Next
        Return rows
    End Function
End Class

Friend NotInheritable Class TransferRow
    Implements INotifyPropertyChanged
    Public Event PropertyChanged As PropertyChangedEventHandler Implements INotifyPropertyChanged.PropertyChanged
    Public ReadOnly Item As IDescarga
    Public ReadOnly Group As Paquete
    Private ReadOnly owner As TransferProjection
    Private ReadOnly files As Integer
    Private Shared ReadOnly allProperties As New PropertyChangedEventArgs("")

    Public Sub New(projection As TransferProjection, value As IDescarga, package As Paquete, count As Integer)
        owner = projection
        Item = value
        Group = package
        files = count
    End Sub

    Public Sub Refresh()
        RaiseEvent PropertyChanged(Me, allProperties)
    End Sub

    Public ReadOnly Property Name As String
        Get
            Return WorkspaceUi.DisplayName(Item.DescargaNombre())
        End Get
    End Property

    Public ReadOnly Property IsGroup As Boolean
        Get
            Return Item Is Group
        End Get
    End Property
    Public ReadOnly Property Expander As W.Visibility
        Get
            Return If(IsGroup AndAlso files > 0, W.Visibility.Visible, W.Visibility.Collapsed)
        End Get
    End Property
    Public ReadOnly Property Arrow As WM.Geometry
        Get
            Return DirectCast(owner.Ui.Root.FindResource(If(owner.IsExpanded(Group), "Down", "Right")), WM.Geometry)
        End Get
    End Property
    Public ReadOnly Property Symbol As WM.Geometry
        Get
            Return WorkspaceUi.FileSymbol(owner.Ui, Name, IsGroup)
        End Get
    End Property
    Public ReadOnly Property Weight As W.FontWeight
        Get
            Return If(IsGroup, W.FontWeights.SemiBold, W.FontWeights.Normal)
        End Get
    End Property
    Public ReadOnly Property SymbolColor As WM.Brush
        Get
            Return owner.Ui.Brush(If(IsGroup, "Gold", "Blue"))
        End Get
    End Property
    Public ReadOnly Property Percent As Double
        Get
            Return CDbl(Math.Min(100D, Math.Max(0D, Item.DescargaPorcentaje())))
        End Get
    End Property
    Public ReadOnly Property PercentText As String
        Get
            Return Percent.ToString("0.#") & "%"
        End Get
    End Property
    Public ReadOnly Property Meta As String
        Get
            Dim size = Item.DescargaTamanoBytes()
            Dim total = WorkspaceUi.FormatSize(size)
            Dim prefix = If(IsGroup, Language.GetText("Studio_Files").Replace("%N%", files.ToString()) & "   ·   ", "")
            If size > 0 AndAlso Percent > 0 AndAlso Percent < 100 Then
                Return prefix & WorkspaceUi.FormatSize(Math.Floor(CDec(size) * CDec(Percent) / 100D)) & " / " & total
            End If
            Return prefix & total
        End Get
    End Property
    Public ReadOnly Property IsFocused As Boolean
        Get
            If owner.Focus Is Nothing Then Return False
            Return If(IsGroup, owner.Focus.Includes(Group), owner.Focus.Includes(DirectCast(Item, Fichero)))
        End Get
    End Property
    Public ReadOnly Property LocalStatus As String
        Get
            If owner.Review Is Nothing OrElse IsGroup Then Return ""
            Return Language.GetText(LocalComparison.LabelKey(owner.Review.State(DirectCast(Item, Fichero))))
        End Get
    End Property
    Public ReadOnly Property MeterText As String
        Get
            Return If(owner.Review IsNot Nothing, LocalStatus, PercentText)
        End Get
    End Property
    Public ReadOnly Property StateText As String
        Get
            Dim file = TryCast(Item, Fichero)
            Dim state = Item.DescargaEstado()
            If file IsNot Nothing AndAlso file.PausaIndividual AndAlso (state = Estado.Pausado OrElse state = Estado.EnCola) Then Return Language.GetText("QueueWait_ManualPause")
            If owner.Focus IsNot Nothing Then
                If IsFocused AndAlso (file Is Nothing OrElse DownloadFocus.IsCandidate(file)) Then Return Language.GetText("Studio_Focused")
                If state = Estado.Pausado OrElse state = Estado.EnCola Then Return Language.GetText("Studio_Yield")
            End If
            Return Main.EstadoDisplayText(state)
        End Get
    End Property
    Public ReadOnly Property Rate As String
        Get
            Dim speed = Item.DescargaVelocidadKBs()
            If Item.DescargaEstado() = Estado.Descargando AndAlso speed > 0 Then Return WorkspaceUi.FormatSize(speed * 1024D) & "/s"
            Return If(owner.Compact, WorkspaceUi.FormatSize(Item.DescargaTamanoBytes()), "—")
        End Get
    End Property
    Public ReadOnly Property Eta As String
        Get
            If Item.DescargaEstado() <> Estado.Descargando Then Return ""
            Dim bytes = Item.DescargaTamanoBytes() * (100D - CDec(Percent)) / 100D
            Return WorkspaceUi.Remaining(bytes, Item.DescargaVelocidadKBs())
        End Get
    End Property
    Public ReadOnly Property Tone As WM.Brush
        Get
            Select Case Item.DescargaEstado()
                Case Estado.Completado : Return owner.Ui.Brush("Green")
                Case Estado.Erroneo : Return owner.Ui.Brush("Danger")
                Case Estado.Descargando : Return owner.Ui.Brush("Accent")
                Case Else : Return owner.Ui.Brush("Muted")
            End Select
        End Get
    End Property
    Public ReadOnly Property Bar As WM.Brush
        Get
            Return If(Item.DescargaEstado() = Estado.Descargando, owner.Ui.Brush("Solid"), Tone)
        End Get
    End Property
End Class
