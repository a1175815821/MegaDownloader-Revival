Imports System.Threading
Imports Entry = MegaDownloader.BatchLinkPreflight.Entry

''' <summary>A read-only snapshot for an existing package. Only the UI resolves
''' candidates back to live tasks. Queue metadata and links never reach the disk scan.</summary>
Friend NotInheritable Class CollectionReview
    Public ReadOnly Package As Paquete
    Private ReadOnly items As New Dictionary(Of Fichero, Entry)()
    Public ReadOnly Property Inventory As LocalComparison

    Public Sub New(group As Paquete, files As Fichero())
        Package = group
        For Each file In files
            Dim name = file.InventoryName
            Dim ready = file.DescargaProcesada AndAlso Not String.IsNullOrWhiteSpace(name) AndAlso Not WorkspaceUi.IsLink(name)
            Dim entry As New Entry With {
                .Name = If(ready, name, ""), .SizeBytes = If(ready, CType(file.TamanoBytes, Long?), Nothing),
                .State = If(ready, BatchLinkPreflight.LinkState.Ready, BatchLinkPreflight.LinkState.Unavailable),
                .Source = New URLProcessor.FileURL("", If(file.RutaRelativa, ""))}
            items(file) = entry
        Next
    End Sub

    Public Sub Inspect(root As String, token As CancellationToken)
        _Inventory = LocalComparison.Scan(root, items.Values, token)
    End Sub

    Public Function State(file As Fichero) As LocalComparison.Match
        Dim entry As Entry = Nothing
        If file Is Nothing OrElse Inventory Is Nothing OrElse Not items.TryGetValue(file, entry) OrElse
           Not String.Equals(file.InventoryName, entry.Name, StringComparison.Ordinal) OrElse entry.SizeBytes.GetValueOrDefault(-1) <> file.TamanoBytes OrElse
           Not String.Equals(If(file.RutaRelativa, ""), entry.Source.Path, StringComparison.Ordinal) Then Return LocalComparison.Match.Unchecked
        Return Inventory.State(entry)
    End Function

    Public Function MissingCandidates(current As IEnumerable(Of Fichero)) As List(Of Fichero)
        Return current.Where(Function(file) State(file) = LocalComparison.Match.Missing AndAlso DownloadFocus.IsCandidate(file)).ToList()
    End Function
End Class
