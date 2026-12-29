Imports System.IO
Imports System.Threading
Imports Entry = MegaDownloader.BatchLinkPreflight.Entry

''' <summary>
''' Read-only inventory of a user-selected collection root. Match only by metadata,
''' never by name alone. A failed scan is discarded, never interpreted as an empty folder.
''' </summary>
Public NotInheritable Class LocalComparison
    Public Enum Match
        Unchecked
        SamePathAndSize
        Missing
        Conflict
        PossibleRename
    End Enum

    Private ReadOnly results As New Dictionary(Of Entry, Match)()
    Private ReadOnly alternatives As New Dictionary(Of Entry, String)()
    Public ReadOnly Property Root As String
    Public ReadOnly Property MatchedBytes As Decimal
    Public ReadOnly Property MissingCount As Integer
    Public ReadOnly Property ReviewCount As Integer
    Public ReadOnly Property MatchedCount As Integer

    Private Sub New(folder As String)
        Root = folder
    End Sub

    Public Function State(item As Entry) As Match
        Dim result As Match
        results.TryGetValue(item, result)
        Return result
    End Function

    Public Function CandidatePath(item As Entry) As String
        Dim result As String = Nothing
        alternatives.TryGetValue(item, result)
        Return If(result, "")
    End Function

    Public Function SummaryText() As String
        Return Language.GetText("Studio_Comparison").Replace("%M%", MatchedCount.ToString()).
            Replace("%B%", WorkspaceUi.FormatSize(MatchedBytes)).Replace("%N%", MissingCount.ToString()).Replace("%R%", ReviewCount.ToString())
    End Function

    Public Shared Function LabelKey(state As Match) As String
        Select Case state
            Case Match.SamePathAndSize : Return "Studio_Same"
            Case Match.Missing : Return "Studio_Missing"
            Case Match.Conflict : Return "Studio_Conflict"
            Case Match.PossibleRename : Return "Studio_Rename"
            Case Else : Return "Studio_Unchecked"
        End Select
    End Function

    Public Sub SelectMissing(model As PreflightSelection, visibleOnly As Boolean)
        Dim visible As HashSet(Of Entry) = If(visibleOnly, New HashSet(Of Entry)(model.Visible), Nothing)
        For Each item In model.Entries
            model.SetSelected(item, State(item) = Match.Missing AndAlso (visible Is Nothing OrElse visible.Contains(item)))
        Next
    End Sub

    Public Shared Function Scan(folder As String, entries As IEnumerable(Of Entry), token As CancellationToken) As LocalComparison
        token.ThrowIfCancellationRequested()
        Dim rootInfo As New DirectoryInfo(folder)
        If Not rootInfo.Exists OrElse (rootInfo.Attributes And FileAttributes.ReparsePoint) <> 0 Then Throw New IOException("Unreadable comparison root")
        Dim answer As New LocalComparison(rootInfo.FullName)
        Dim prefix = rootInfo.FullName.TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar
        Dim lengths As New Dictionary(Of String, Long)(StringComparer.OrdinalIgnoreCase)
        Dim bySize As New Dictionary(Of Long, String)()
        Dim byName As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim skipped As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim pending As New Stack(Of DirectoryInfo)()
        pending.Push(rootInfo)
        While pending.Count > 0
            token.ThrowIfCancellationRequested()
            For Each child As FileSystemInfo In pending.Pop().EnumerateFileSystemInfos()
                token.ThrowIfCancellationRequested()
                Dim relative = child.FullName.Substring(prefix.Length)
                If (child.Attributes And FileAttributes.ReparsePoint) <> 0 Then
                    skipped.Add(relative)
                ElseIf TypeOf child Is DirectoryInfo Then
                    pending.Push(DirectCast(child, DirectoryInfo))
                    lengths(relative) = -1
                Else
                    Dim size = DirectCast(child, FileInfo).Length
                    lengths(relative) = size
                    ' A preallocated partial can already have the final byte length.
                    ' It is not evidence of an alternate, finished copy.
                    If Not child.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) Then
                        byName(child.Name) = relative
                        If size > 0 Then bySize(size) = relative
                    End If
                End If
            Next
        End While

        Dim seen As New Dictionary(Of String, Entry)(StringComparer.OrdinalIgnoreCase)
        For Each item In entries
            token.ThrowIfCancellationRequested()
            If Not item.CanAdd Then Continue For
            If item.State <> BatchLinkPreflight.LinkState.Ready OrElse String.IsNullOrWhiteSpace(item.Name) Then
                answer.results(item) = Match.Unchecked
                Continue For
            End If
            Dim relative As String
            Try
                Dim parent = PathGuard.GetSafePathUnderRoot(rootInfo.FullName, If(item.Source.Path, ""))
                Dim fullPath = PathGuard.GetSafePathUnderRoot(parent, PathGuard.RequireSafePathSegment(item.Name, "name"), False)
                relative = fullPath.Substring(prefix.Length)
            Catch ex As ArgumentException
                answer.results(item) = Match.Conflict
                Continue For
            Catch ex As InvalidDataException
                answer.results(item) = Match.Conflict
                Continue For
            End Try
            Dim earlier As Entry = Nothing
            If seen.TryGetValue(relative, earlier) Then
                ' Two different shares would write into the same destination.
                answer.results(earlier) = Match.Conflict
                answer.results(item) = Match.Conflict
                Continue For
            End If
            seen.Add(relative, item)
        Next

        ' Resolve all remote names first. Across two shares a file may occupy
        ' a directory required by another file, regardless of listing order.
        For Each target In seen
            token.ThrowIfCancellationRequested()
            Dim relative = target.Key
            Dim item = target.Value
            Dim ancestor = Path.GetDirectoryName(relative)
            Dim blocked = skipped.Contains(relative) OrElse answer.State(item) = Match.Conflict
            While Not String.IsNullOrEmpty(ancestor)
                Dim existing As Long
                Dim remoteParent As Entry = Nothing
                If seen.TryGetValue(ancestor, remoteParent) Then
                    answer.results(remoteParent) = Match.Conflict
                    answer.alternatives.Remove(remoteParent)
                    blocked = True
                End If
                blocked = blocked OrElse skipped.Contains(ancestor) OrElse (lengths.TryGetValue(ancestor, existing) AndAlso existing >= 0)
                ancestor = Path.GetDirectoryName(ancestor)
            End While
            Dim actual As Long, alternative As String = Nothing
            If blocked Then
                answer.results(item) = Match.Conflict
            ElseIf Not item.SizeBytes.HasValue OrElse item.SizeBytes.Value < 0 Then
                answer.results(item) = Match.Unchecked
            ElseIf lengths.TryGetValue(relative, actual) Then
                answer.results(item) = If(actual = item.SizeBytes.Value, Match.SamePathAndSize, Match.Conflict)
            ElseIf byName.TryGetValue(item.Name, alternative) OrElse bySize.TryGetValue(item.SizeBytes.Value, alternative) Then
                answer.results(item) = Match.PossibleRename
                answer.alternatives(item) = alternative
            Else
                answer.results(item) = Match.Missing
            End If
        Next
        For Each pair In answer.results
            token.ThrowIfCancellationRequested()
            Select Case pair.Value
                Case Match.Missing
                    answer._MissingCount += 1
                Case Match.SamePathAndSize
                    answer._MatchedCount += 1
                    answer._MatchedBytes += pair.Key.SizeBytes.Value
                Case Else
                    answer._ReviewCount += 1
            End Select
        Next
        Return answer
    End Function
End Class
