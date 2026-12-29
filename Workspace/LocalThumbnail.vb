Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Windows.Media.Imaging

''' <summary>Read one local match on demand. Never fetch a remote preview or
''' generate a video frame. For video and uncommon formats, use Explorer's cache.</summary>
Friend NotInheritable Class LocalThumbnail
    Private Sub New()
    End Sub

    <ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)>
    Private Interface IShellItemImageFactory
        <PreserveSig>
        Function GetImage(size As Drawing.Size, flags As UInteger, ByRef bitmap As IntPtr) As Integer
    End Interface

    <DllImport("shell32.dll", CharSet:=CharSet.Unicode, ExactSpelling:=True)>
    Private Shared Function SHCreateItemFromParsingName(path As String, bindContext As IntPtr, ByRef iid As Guid, <Out> ByRef result As IShellItemImageFactory) As Integer
    End Function

    <DllImport("gdi32.dll")>
    Private Shared Function DeleteObject(handle As IntPtr) As Boolean
    End Function

    Private Shared Function Cached(path As String) As BitmapSource
        Const thumbnailOnly As UInteger = &H8UI
        Const inCacheOnly As UInteger = &H10UI
        Dim iid = GetType(IShellItemImageFactory).GUID
        Dim factory As IShellItemImageFactory = Nothing
        Dim handle = IntPtr.Zero
        Try
            If SHCreateItemFromParsingName(path, IntPtr.Zero, iid, factory) < 0 Then Return Nothing
            If factory.GetImage(New Drawing.Size(256, 256), thumbnailOnly Or inCacheOnly, handle) < 0 OrElse handle = IntPtr.Zero Then Return Nothing
            Dim image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions())
            image.Freeze()
            Return image
        Finally
            If handle <> IntPtr.Zero Then DeleteObject(handle)
            If factory IsNot Nothing Then Marshal.ReleaseComObject(factory)
        End Try
    End Function

    Public Shared Function Load(root As String, relative As String, fileName As String, size As Long) As BitmapSource
        Try
            If size <= 0 OrElse String.IsNullOrWhiteSpace(root) Then Return Nothing
            Dim basePath = New DirectoryInfo(root).FullName
            If basePath.StartsWith("\\", StringComparison.Ordinal) OrElse New DriveInfo(Path.GetPathRoot(basePath)).DriveType = DriveType.Network Then Return Nothing
            Dim parent = PathGuard.GetSafePathUnderRoot(basePath, If(relative, ""))
            Dim file As New FileInfo(PathGuard.GetSafeFilePathUnderRoot(parent, fileName))
            If Not file.Exists OrElse file.Length <> size OrElse (file.Attributes And (FileAttributes.Offline Or FileAttributes.ReparsePoint)) <> 0 Then Return Nothing
            Dim directory = file.Directory
            While directory IsNot Nothing
                If (directory.Attributes And FileAttributes.ReparsePoint) <> 0 Then Return Nothing
                directory = directory.Parent
            End While
            Select Case file.Extension.ToLowerInvariant()
                Case ".jpg", ".jpeg", ".png", ".bmp", ".gif"
                    If size > 24L * 1024 * 1024 Then Return Cached(file.FullName)
                Case ".webp", ".tiff", ".tif", ".heic", ".avif", ".mp4", ".mkv", ".webm", ".avi", ".mov", ".m4v", ".wmv", ".ts"
                    Return Cached(file.FullName)
                Case Else
                    Return Nothing
            End Select
            Using input As New FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                If input.Length <> size Then Return Nothing
                Dim frame = BitmapFrame.Create(input, BitmapCreateOptions.DelayCreation Or BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None)
                Dim width = frame.PixelWidth, height = frame.PixelHeight
                If width < 1 OrElse height < 1 OrElse CLng(width) * height > 32000000 Then Return Nothing
                input.Position = 0
                Dim bitmap As New BitmapImage()
                bitmap.BeginInit()
                bitmap.StreamSource = input
                bitmap.CacheOption = BitmapCacheOption.OnLoad
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile
                If width >= height Then
                    bitmap.DecodePixelWidth = Math.Min(384, width)
                Else
                    bitmap.DecodePixelHeight = Math.Min(384, height)
                End If
                bitmap.EndInit()
                bitmap.Freeze()
                Return bitmap
            End Using
        Catch ex As Exception
            ' Missing codecs, inaccessible, changing or invalid files are normal.
            Return Nothing
        End Try
    End Function
End Class
