Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports System.Xml
Imports Newtonsoft.Json

''' <summary>One row per public share, with an optional last inspection summary.
''' This file deliberately contains no unrelated clipboard content, account or ELC credentials.</summary>
Public NotInheritable Class LinkInbox
    Public Enum LinkStatus
        Pending
        Ready
        Invalid
        Unavailable
    End Enum

    Public NotInheritable Class Item
        Public Url As String
        Public Favorite As Boolean
        Public Title As String
        Public Total As Decimal
        Public Count As Integer
        Public Unknown As Integer
        Public Status As LinkStatus
        Public CollectedUtc As DateTime

        ' Canonical links to different descendants retain their individual scope.
        ' Grouping is private and never exposes a share key as a display label.
        Friend Function GroupKey() As String
            Dim hash = Url.IndexOf("#"c)
            Dim suffix = If(hash < 0, -1, Url.IndexOf("/"c, hash))
            Return If(suffix < 0, Url, Url.Substring(0, suffix))
        End Function

        Public Sub Inspect(entries As IEnumerable(Of BatchLinkPreflight.Entry))
            Count = 0
            Unknown = 0
            Total = 0
            Title = ""
            Status = LinkStatus.Unavailable
            Dim folder = PublicFolderListing.IsFolderLink(Url)
            For Each row In entries
                If row.State = BatchLinkPreflight.LinkState.Invalid Then
                    If Status <> LinkStatus.Ready Then Status = LinkStatus.Invalid
                    Continue For
                End If
                If row.State <> BatchLinkPreflight.LinkState.Ready Then Continue For
                Status = LinkStatus.Ready
                If String.IsNullOrEmpty(Title) Then
                    Title = If(folder, If(row.FolderListing?.ShareName, row.Source?.FolderName), row.Name)
                    If folder AndAlso row.FolderListing IsNot Nothing Then
                        Dim root As PublicFolderDirectory = Nothing
                        If Not String.IsNullOrEmpty(row.FolderListing.RootHandle) AndAlso row.FolderListing.Directories.TryGetValue(row.FolderListing.RootHandle, root) Then Title = root.Name
                    End If
                End If
                If row.IsFolderMarker Then Continue For
                Count += 1
                If row.SizeBytes.HasValue Then
                    Total += row.SizeBytes.Value
                Else
                    Unknown += 1
                End If
            Next
        End Sub
    End Class

    Public Const Capacity As Integer = 2000
    Private ReadOnly fileName As String
    Private ReadOnly records As New List(Of Item)()
    Private Shared ReadOnly purpose As Byte() = Encoding.UTF8.GetBytes("MegaDownloader.Revival.Inbox.1")
    Public ReadOnly Property Items As IReadOnlyList(Of Item)
        Get
            Return records
        End Get
    End Property

    Public Sub New(path As String)
        fileName = path
        Dim doc As XmlDocument = Nothing
        Select Case AtomicFile.ReadXml(path, doc, 1, 0, Threading.CancellationToken.None)
            Case AtomicFile.XmlReadState.Missing
                Return
            Case AtomicFile.XmlReadState.Loaded
                If doc.DocumentElement.Name <> "Inbox" OrElse doc.DocumentElement.GetAttribute("version") <> "1" Then Throw New InvalidDataException()
            Case Else
                Throw New IOException("Cannot open inbox")
        End Select
        Dim plain As Byte() = ProtectedData.Unprotect(Convert.FromBase64String(doc.DocumentElement.InnerText), purpose, DataProtectionScope.CurrentUser)
        Dim saved As List(Of Item) = JsonConvert.DeserializeObject(Of List(Of Item))(Encoding.UTF8.GetString(plain))
        If saved Is Nothing OrElse saved.Count > Capacity Then Throw New InvalidDataException()
        Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
        For Each entry In saved
            If entry Is Nothing OrElse String.IsNullOrEmpty(entry.Url) OrElse
               Not String.Equals(CanonicalUrl(entry.Url), entry.Url, StringComparison.Ordinal) OrElse Not seen.Add(entry.Url) Then Throw New InvalidDataException()
            records.Add(entry)
        Next
    End Sub

    Public Shared Function CanonicalUrl(raw As String) As String
        If String.IsNullOrWhiteSpace(raw) OrElse raw.Length > 512 Then Return Nothing
        Dim value = raw.Trim()
        Return If(Fichero.GetMegaAccountLink(value), PublicFolderListing.CanonicalShare(value))
    End Function

    Public Function Collect(urls As IEnumerable(Of String)) As Integer
        Dim known As New HashSet(Of String)(records.Select(Function(row) row.Url), StringComparer.Ordinal)
        Dim batch As New List(Of Item)()
        For Each raw In urls
            Dim url = CanonicalUrl(raw)
            If url Is Nothing OrElse Not known.Add(url) Then Continue For
            If records.Count + batch.Count >= Capacity Then Throw New InvalidOperationException("Inbox capacity reached")
            batch.Add(New Item With {.Url = url, .CollectedUtc = Date.UtcNow})
        Next
        records.InsertRange(0, batch)
        Return batch.Count
    End Function

    Public Sub Remove(itemsToRemove As IEnumerable(Of Item))
        Dim targets As New HashSet(Of Item)(itemsToRemove)
        records.RemoveAll(Function(row) targets.Contains(row))
    End Sub

    Public Function CollectAndSave(urls As IEnumerable(Of String)) As Integer
        Dim count = Collect(urls)
        If count = 0 Then Return 0
        Try
            Save()
            Return count
        Catch
            records.RemoveRange(0, count)
            Throw
        End Try
    End Function

    Public Sub RemoveAndSave(selected As IEnumerable(Of Item))
        Dim original = records.ToArray()
        Remove(selected)
        Try
            Save()
        Catch
            records.Clear()
            records.AddRange(original)
            Throw
        End Try
    End Sub

    Public Sub Save()
        Dim doc As New XmlDocument With {.XmlResolver = Nothing}
        Dim node = doc.CreateElement("Inbox")
        node.SetAttribute("version", "1")
        Dim plain = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(records, Newtonsoft.Json.Formatting.None))
        node.InnerText = Convert.ToBase64String(ProtectedData.Protect(plain, purpose, DataProtectionScope.CurrentUser))
        doc.AppendChild(node)
        ' Do not leave a rotated copy of removed links behind.
        AtomicFile.SaveXml(doc, fileName, preserveBackup:=True)
    End Sub
End Class
