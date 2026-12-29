Imports System.Globalization
Imports System.IO
Imports Entry = MegaDownloader.BatchLinkPreflight.Entry

''' <summary>Filtering changes the projection only. Selection is an explicit action.</summary>
Public NotInheritable Class PreflightQuery
    Public Enum SortField
        Original
        Name
        Size
        Kind
        Location
        Status
    End Enum

    Public Text As String = ""
    Public Category As String = ""
    Public SelectedOnly As Boolean
    Public ReadyOnly As Boolean
    Public DifferencesOnly As Boolean
    Public Flat As Boolean
    Public Sort As SortField
    Public Descending As Boolean
    Public Minimum As Decimal?
    Public Maximum As Decimal?
    Private extensions As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private excluded As String() = {}
    Private Shared ReadOnly separators As Char() = {","c, ";"c, "，"c, "；"c, "|"c, ChrW(10)}

    Public ReadOnly Property IsFiltered As Boolean
        Get
            Return Text.Length > 0 OrElse Category.Length > 0 OrElse SelectedOnly OrElse ReadyOnly OrElse DifferencesOnly OrElse
                Minimum.HasValue OrElse Maximum.HasValue OrElse extensions.Count > 0 OrElse excluded.Length > 0
        End Get
    End Property

    Public Function SetLimits(minimumMB As String, maximumMB As String, types As String, omit As String) As Boolean
        Dim low As Decimal?, high As Decimal?
        If Not TryLimit(minimumMB, low) OrElse Not TryLimit(maximumMB, high) OrElse
           (low.HasValue AndAlso high.HasValue AndAlso low.Value > high.Value) Then Return False
        Minimum = low
        Maximum = high
        extensions = New HashSet(Of String)(types.Replace(" "c, ","c).Split(separators, StringSplitOptions.RemoveEmptyEntries).
            Select(Function(value) value.Trim().TrimStart("*"c, "."c)).Where(Function(value) value.Length > 0), StringComparer.OrdinalIgnoreCase)
        excluded = omit.Split(separators, StringSplitOptions.RemoveEmptyEntries).Select(Function(value) value.Trim()).Where(Function(value) value.Length > 0).ToArray()
        Return True
    End Function

    Private Shared Function TryLimit(text As String, ByRef result As Decimal?) As Boolean
        If String.IsNullOrWhiteSpace(text) Then
            result = Nothing
            Return True
        End If
        Dim value As Decimal
        Const style = NumberStyles.AllowDecimalPoint
        If Not Decimal.TryParse(text.Trim(), style, CultureInfo.CurrentCulture, value) AndAlso
           Not Decimal.TryParse(text.Trim(), style, CultureInfo.InvariantCulture, value) Then Return False
        If value < 0 OrElse value > Long.MaxValue / 1048576D Then Return False
        result = value * 1048576D
        Return True
    End Function

    Public Sub Project(model As PreflightSelection, comparison As LocalComparison)
        model.Filter(Text, Category)
        model.Visible.RemoveAll(Function(item)
            If item.IsFolderMarker OrElse (SelectedOnly AndAlso Not item.Selected) OrElse
               (ReadyOnly AndAlso item.State <> BatchLinkPreflight.LinkState.Ready) Then Return True
            If DifferencesOnly AndAlso comparison IsNot Nothing AndAlso comparison.State(item) = LocalComparison.Match.SamePathAndSize Then Return True
            If Minimum.HasValue AndAlso (Not item.SizeBytes.HasValue OrElse item.SizeBytes.Value < Minimum.Value) Then Return True
            If Maximum.HasValue AndAlso (Not item.SizeBytes.HasValue OrElse item.SizeBytes.Value > Maximum.Value) Then Return True
            Dim name = If(item.Name, "")
            If extensions.Count > 0 AndAlso Not extensions.Contains(ExtensionOf(name)) Then Return True
            For Each word In excluded
                If name.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0 Then Return True
            Next
            Return False
        End Function)
    End Sub

    Public Shared Function ExtensionOf(name As String) As String
        Dim index = If(name, "").LastIndexOf("."c)
        Return If(index < 0, "", name.Substring(index + 1))
    End Function
End Class

''' <summary>Store bounded, bit-packed selection history. A model replacement invalidates every saved index.</summary>
Public NotInheritable Class PreflightUndo
    Private ReadOnly states As New List(Of BitArray)()
    Private ReadOnly model As PreflightSelection

    Public Sub New(selection As PreflightSelection)
        model = selection
    End Sub

    Public ReadOnly Property Available As Boolean
        Get
            Return states.Count > 0
        End Get
    End Property

    Public Sub Capture()
        Dim bits As New BitArray(model.Entries.Count)
        For i = 0 To model.Entries.Count - 1
            bits(i) = model.Entries(i).Selected
        Next
        If states.Count >= 16 Then states.RemoveAt(0)
        states.Add(bits)
    End Sub

    Public Sub Restore()
        If Not Available Then Return
        Dim bits = states(states.Count - 1)
        states.RemoveAt(states.Count - 1)
        For i = 0 To model.Entries.Count - 1
            model.SetSelected(model.Entries(i), bits(i))
        Next
    End Sub
End Class
