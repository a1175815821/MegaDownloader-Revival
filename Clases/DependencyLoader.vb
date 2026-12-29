Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Reflection
Imports System.Security.Cryptography
Imports System.Text

' Only framework types belong here: this code bootstraps the other assemblies.
Friend NotInheritable Class DependencyLoader
    Private Sub New()
    End Sub

#If EMBED_DEPENDENCIES Then
    Friend Const IsSingleFile As Boolean = True
#Else
    Friend Const IsSingleFile As Boolean = False
#End If

    Private Shared ReadOnly manifest As New Lazy(Of Dictionary(Of String, String))(AddressOf ReadManifest, True)
    Private Shared ReadOnly cacheGate As New Object()
    Friend Shared ReadOnly NativeFiles As String() = {"MegaAccountBridge.dll", "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll"}

    Private Shared Function ReadManifest() As Dictionary(Of String, String)
        Dim result As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Using source = GetType(DependencyLoader).Assembly.GetManifestResourceStream("MegaDownloader.Dependencies.sha256")
            If source Is Nothing Then Throw New InvalidDataException("The dependency integrity manifest is missing.")
            Using reader As New StreamReader(source, Encoding.UTF8)
                While Not reader.EndOfStream
                    Dim line = reader.ReadLine()
                    If String.IsNullOrWhiteSpace(line) Then Continue While
                    Dim parts = line.Split("|"c)
                    If parts.Length <> 2 OrElse Not SafeFileName(parts(0)) OrElse
                       parts(1).Length <> 64 OrElse parts(1).Any(Function(c) Not Uri.IsHexDigit(c)) Then
                        Throw New InvalidDataException("The dependency integrity manifest is invalid.")
                    End If
                    result.Add(parts(0), parts(1))
                End While
            End Using
        End Using
        Return result
    End Function

    Private Shared Function SafeFileName(name As String) As Boolean
        Return Not String.IsNullOrWhiteSpace(name) AndAlso name = Path.GetFileName(name) AndAlso
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 AndAlso name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Shared Function Digest(source As Stream) As String
        Using hash = SHA256.Create()
            Return BitConverter.ToString(hash.ComputeHash(source)).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

    Friend Shared Function OpenVerifiedFile(file As String, expected As String) As FileStream
        If (IO.File.GetAttributes(file) And FileAttributes.ReparsePoint) <> 0 Then
            Throw New IOException("A dependency cannot be a symbolic link: " & Path.GetFileName(file))
        End If
        Dim stream As New FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)
        Try
            If Not String.Equals(Digest(stream), expected, StringComparison.OrdinalIgnoreCase) Then
                Throw New InvalidDataException("Dependency integrity check failed: " & Path.GetFileName(file))
            End If
            stream.Position = 0
            Return stream
        Catch
            stream.Dispose()
            Throw
        End Try
    End Function

    Private Shared Function Matches(file As String, expected As String) As Boolean
        If Not IO.File.Exists(file) Then Return False
        Try
            Using source = OpenVerifiedFile(file, expected)
                Return True
            End Using
        Catch ex As InvalidDataException
            Return False
        End Try
    End Function

    ' Never write through a redirected dependency cache directory.
    Private Shared Sub EnsurePlainDirectory(directory As String)
        Dim current As New DirectoryInfo(Path.GetFullPath(directory))
        While current IsNot Nothing
            If current.Exists AndAlso (current.Attributes And FileAttributes.ReparsePoint) <> 0 Then
                Throw New IOException("A dependency directory cannot be a symbolic link.")
            End If
            current = current.Parent
        End While
        IO.Directory.CreateDirectory(directory)
    End Sub

    Friend Shared Function CacheFile(directory As String, fileName As String, source As Stream, expected As String) As String
        If Not SafeFileName(fileName) Then Throw New ArgumentException("Invalid dependency name.", NameOf(fileName))
        If source Is Nothing Then Throw New FileNotFoundException("A bundled dependency is missing.", fileName)
        SyncLock cacheGate
            EnsurePlainDirectory(directory)
            Dim target = Path.Combine(directory, fileName)
            If Matches(target, expected) Then Return target
            Dim temp = target & "." & Guid.NewGuid().ToString("N") & ".tmp"
            Try
                Using output As New FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                    source.CopyTo(output)
                    output.Flush(True)
                End Using
                Using verified = OpenVerifiedFile(temp, expected)
                End Using
                Try
                    If IO.File.Exists(target) Then
                        IO.File.Replace(temp, target, Nothing)
                    Else
                        IO.File.Move(temp, target)
                    End If
                Catch ex As IOException
                    ' A second process may have published the identical payload.
                    If Not Matches(target, expected) Then Throw
                End Try
                Return target
            Finally
                If IO.File.Exists(temp) Then IO.File.Delete(temp)
            End Try
        End SyncLock
    End Function

    Private Shared Function CacheDirectory(kind As String, hash As String) As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "MegaDownloader", "dependencies", kind, hash)
    End Function

    Friend Shared Function ResolveManagedAssembly(sender As Object, args As ResolveEventArgs) As Assembly
        If Not IsSingleFile Then Return Nothing
        Dim requested As New AssemblyName(args.Name)
        If requested.CultureInfo IsNot Nothing AndAlso requested.CultureInfo.Name <> "" Then Return Nothing
        Dim name = requested.Name & ".dll"
        Dim expected As String = Nothing
        If Not SafeFileName(name) OrElse Not manifest.Value.TryGetValue(name, expected) Then Return Nothing
        Using source = ResourceHelper.OpenBundledDll(name)
            If source Is Nothing Then Return Nothing
            Dim file = CacheFile(CacheDirectory("managed", expected), name, source, expected)
            ' Keep the verified file locked until the CLR has opened it.
            Using verified = OpenVerifiedFile(file, expected)
                Return Assembly.LoadFrom(file)
            End Using
        End Using
    End Function

    Friend Shared Function PrepareNativeDirectory() As String
        If Not NativeFiles.All(Function(name) manifest.Value.ContainsKey(name)) Then Return Nothing
        Dim directory As String
        If IsSingleFile Then
            Dim identity = String.Join(vbLf, NativeFiles.Select(Function(name) name & "|" & manifest.Value(name)))
            Using source As New MemoryStream(Encoding.UTF8.GetBytes(identity))
                directory = CacheDirectory("native", Digest(source))
            End Using
            For Each name In NativeFiles
                Using source = ResourceHelper.OpenBundledDll(name)
                    CacheFile(directory, name, source, manifest.Value(name))
                End Using
            Next
        Else
            directory = Path.Combine(Path.GetDirectoryName(GetType(DependencyLoader).Assembly.Location), "native", "x64")
        End If
        Return directory
    End Function

    Friend Shared Function LockNativeFiles(directory As String) As List(Of FileStream)
        Dim result As New List(Of FileStream)()
        Try
            For Each name In NativeFiles
                result.Add(OpenVerifiedFile(Path.Combine(directory, name), manifest.Value(name)))
            Next
            Return result
        Catch
            For Each file In result
                file.Dispose()
            Next
            Throw
        End Try
    End Function
End Class
