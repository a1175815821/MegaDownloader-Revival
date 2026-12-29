Imports System.Text.RegularExpressions
Imports W = System.Windows
Imports WC = System.Windows.Controls
Imports WM = System.Windows.Media
Imports Shapes = System.Windows.Shapes

''' <summary>Only load the embedded, trusted workspace views. User strings and
''' translations are assigned as resources, never interpreted as XAML.</summary>
Friend NotInheritable Class WorkspaceUi
    Public ReadOnly Root As WC.UserControl
    Public Event ThemeUpdated()
    Private ReadOnly strings As New HashSet(Of String)(StringComparer.Ordinal)
    Private ReadOnly nodes As New Dictionary(Of String, W.FrameworkElement)(StringComparer.Ordinal)
    Private lastTheme As String
    Private lastLanguage As String

    Public Sub New(view As String, options As ConfiguracionUI)
        Dim markup As String = ReadEmbedded(view)
        Root = DirectCast(W.Markup.XamlReader.Parse(markup), WC.UserControl)
        Root.Resources.MergedDictionaries.Add(DirectCast(W.Markup.XamlReader.Parse(ReadEmbedded("Styles")), W.ResourceDictionary))
        For Each match As Match In Regex.Matches(markup, "\{DynamicResource (Tx_[^}]+)\}")
            strings.Add(match.Groups(1).Value)
        Next
        SyncTheme(options)
    End Sub

    Private Shared Function ReadEmbedded(name As String) As String
        Using stream = GetType(WorkspaceUi).Assembly.GetManifestResourceStream("MegaDownloader.Workspace." & name & ".xaml")
            If stream Is Nothing Then Throw New IO.FileNotFoundException(name & ".xaml")
            Using reader As New IO.StreamReader(stream)
                Return reader.ReadToEnd()
            End Using
        End Using
    End Function

    Public Function Find(Of T As W.FrameworkElement)(name As String) As T
        Dim node As W.FrameworkElement = Nothing
        If Not nodes.TryGetValue(name, node) Then
            node = TryCast(Root.FindName(name), W.FrameworkElement)
            If node Is Nothing Then Throw New InvalidOperationException("Missing workspace element: " & name)
            nodes.Add(name, node)
        End If
        Return DirectCast(node, T)
    End Function

    Public Function Button(name As String) As WC.Button
        Return Find(Of WC.Button)(name)
    End Function

    Public Sub Click(name As String, action As Action)
        AddHandler Button(name).Click, Sub(sender, args) RunOnUi(action)
    End Sub

    ' A nested WinForms message loop can restore the base SynchronizationContext.
    ' In that case Await would resume on the pool even though input started on the UI.
    ' Install the owning dispatcher for the synchronous part of the command only.
    Public Sub RunOnUi(action As Action)
        Root.Dispatcher.VerifyAccess()
        Dim original = Threading.SynchronizationContext.Current
        If TypeOf original Is WindowsFormsSynchronizationContext OrElse TypeOf original Is W.Threading.DispatcherSynchronizationContext Then
            action()
            Return
        End If
        Try
            Threading.SynchronizationContext.SetSynchronizationContext(New W.Threading.DispatcherSynchronizationContext(Root.Dispatcher))
            action()
        Finally
            Threading.SynchronizationContext.SetSynchronizationContext(original)
        End Try
    End Sub

    Public Sub Display(name As String, visible As Boolean)
        Find(Of W.FrameworkElement)(name).Visibility = If(visible, W.Visibility.Visible, W.Visibility.Collapsed)
    End Sub

    Public Sub Label(name As String, value As String)
        Dim block = Find(Of WC.TextBlock)(name)
        If Not String.Equals(block.Text, value, StringComparison.Ordinal) Then block.Text = value
    End Sub

    Public Sub Icon(name As String, key As String)
        Find(Of Shapes.Path)(name).Data = DirectCast(Root.FindResource(key), WM.Geometry)
    End Sub

    Public Function Brush(key As String) As WM.Brush
        Return DirectCast(Root.FindResource(key), WM.Brush)
    End Function

    Public Sub Fade(name As String)
        If Not W.SystemParameters.ClientAreaAnimation Then Return
        Find(Of W.FrameworkElement)(name).BeginAnimation(W.UIElement.OpacityProperty,
            New WM.Animation.DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(155)) With {.FillBehavior = WM.Animation.FillBehavior.Stop})
    End Sub

    Public Shared Function Dark(options As ConfiguracionUI) As Boolean
        Return ThemeManager.Resolve(options.Tema) = ThemeManager.ResolvedTheme.Dark
    End Function

    Public Sub SyncTheme(options As ConfiguracionUI)
        Dim languageCode = Language.GetCurrentLanguageCode()
        If lastLanguage Is Nothing OrElse lastLanguage <> languageCode Then
            For Each key As String In strings
                Root.Resources(key) = Language.GetText(key.Substring(3).Replace("__", " ")).Replace("&", "")
            Next
            lastLanguage = languageCode
        End If
        Dim night = Dark(options)
        Dim theme = If(night, "dark", "light") & options.Accent
        If lastTheme = theme Then Return
        lastTheme = theme
        Color("Canvas", night, "F5F6F9", "12151C")
        Color("Surface", night, "FFFFFF", "1C2029")
        Color("Soft", night, "F1F3F7", "262C38")
        Color("Rail", night, "FAFBFD", "181C24")
        Color("Hair", night, "E4E7EF", "303745")
        Color("Track", night, "E5E9F1", "374153")
        Color("Ink", night, "191F2D", "F1F4FA")
        Color("Muted", night, "596579", "ADB8CA")
        Color("Green", night, "097257", "6CDFBA")
        Color("Gold", night, "915304", "F7C66D")
        Color("Blue", night, "235DC5", "88B6FF")
        Color("Danger", night, "B9193A", "FF93A1")
        Color("Alert", night, "FFF4E0", "392F23")
        Color("OnSolid", night, "FFFFFF", "10151E")
        Select Case options.Accent
            Case "Ocean"
                Color("Accent", night, "2057BA", "8DBAFF")
                Color("Solid", night, "275FD0", "8DBAFF")
                Color("Tint", night, "E7F0FF", "243650")
            Case "Jade"
                Color("Accent", night, "08694F", "70DFBE")
                Color("Solid", night, "007958", "6BDFB9")
                Color("Tint", night, "E2F6EE", "163C34")
            Case Else
                Color("Accent", night, "BE2142", "FF8FA4")
                Color("Solid", night, "D22548", "FF7891")
                Color("Tint", night, "FDEBF0", "432634")
        End Select
        RaiseEvent ThemeUpdated()
    End Sub

    Private Sub Color(key As String, night As Boolean, light As String, darkValue As String)
        Dim value = DirectCast(WM.ColorConverter.ConvertFromString("#" & If(night, darkValue, light)), WM.Color)
        Dim paint As New WM.SolidColorBrush(value)
        paint.Freeze()
        Root.Resources(key) = paint
    End Sub

    Public Shared Function FindAncestor(Of T As W.DependencyObject)(value As Object) As T
        Dim node = TryCast(value, W.DependencyObject)
        While node IsNot Nothing
            If TypeOf node Is T Then Return DirectCast(node, T)
            node = If(TypeOf node Is WM.Visual, WM.VisualTreeHelper.GetParent(node), W.LogicalTreeHelper.GetParent(node))
        End While
        Return Nothing
    End Function

    Public Shared Function ChildVisual(Of T As W.DependencyObject)(rootNode As W.DependencyObject) As T
        If rootNode Is Nothing Then Return Nothing
        For i As Integer = 0 To WM.VisualTreeHelper.GetChildrenCount(rootNode) - 1
            Dim child = WM.VisualTreeHelper.GetChild(rootNode, i)
            If TypeOf child Is T Then Return DirectCast(child, T)
            Dim nested = ChildVisual(Of T)(child)
            If nested IsNot Nothing Then Return nested
        Next
        Return Nothing
    End Function

    Public Shared Function IsLink(value As String) As Boolean
        If String.IsNullOrWhiteSpace(value) Then Return False
        Return value.IndexOf("://", StringComparison.Ordinal) >= 0 OrElse value.TrimStart().StartsWith("mega:", StringComparison.OrdinalIgnoreCase) OrElse
            value.IndexOf("mega.nz/", StringComparison.OrdinalIgnoreCase) >= 0 OrElse value.IndexOf("mega.co.nz/", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Public Shared Function DisplayName(value As String) As String
        Return If(String.IsNullOrWhiteSpace(value) OrElse IsLink(value), Language.GetText("Verifying"), value)
    End Function

    Public Shared Function FileSymbol(view As WorkspaceUi, name As String, folder As Boolean) As WM.Geometry
        Return DirectCast(view.Root.FindResource(FileIcon(name, folder)), WM.Geometry)
    End Function

    Public Shared Function FileIcon(name As String, folder As Boolean) As String
        Dim key As String = If(folder, "Folder", "File")
        If Not folder Then
            Select Case PreflightQuery.ExtensionOf(name).ToLowerInvariant()
                Case "mkv", "mp4", "avi", "wmv", "webm", "mov", "m4v", "ts" : key = "Video"
                Case "jpg", "png", "jpeg", "gif", "webp", "bmp", "tif", "tiff", "avif", "svg", "heic" : key = "Images"
                Case "mp3", "flac", "wav", "m4a", "ogg", "aac", "opus" : key = "Audio"
                Case "7z", "rar", "zip", "gz", "xz", "tar", "bz2" : key = "Archives"
            End Select
        End If
        Return key
    End Function

    ' Show the same clock for the queue, packages and files, independent of the
    ' classic string stored in older queue files. Hours may extend beyond 24.
    Public Shared Function Remaining(bytes As Decimal, speedKB As Decimal) As String
        If bytes <= 0 OrElse speedKB <= 0 Then Return "—"
        If speedKB < bytes / (1024D * 7D * 86400D) Then Return "—"
        Dim seconds = CInt(Math.Ceiling(bytes / 1024D / speedKB))
        Return String.Format(Globalization.CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}",
            seconds \ 3600, (seconds \ 60) Mod 60, seconds Mod 60)
    End Function

    Public Shared Function FormatSize(bytes As Decimal) As String
        If bytes < 0 Then Return "—"
        Dim unit = 0
        While bytes >= 1024D AndAlso unit < units.Length - 1
            bytes /= 1024D
            unit += 1
        End While
        Return bytes.ToString(If(unit = 0, "0", "0.##")) & " " & units(unit)
    End Function
    Private Shared ReadOnly units As String() = {"B", "KB", "MB", "GB", "TB", "PB", "EB"}
End Class
