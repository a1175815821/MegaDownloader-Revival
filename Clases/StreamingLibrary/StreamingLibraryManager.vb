Imports System.IO
Imports System.Security
Imports System.Xml
Imports System.Text.RegularExpressions

Public Class StreamingLibraryManager
	
	Private Shared _StreamingLibrary As StreamingLibrary
	Private Shared ReadOnly _StreamingLibraryLock As New Object
	
	Public Shared Function StreamingLibrary() As StreamingLibrary
        Dim existing As StreamingLibrary = System.Threading.Volatile.Read(_StreamingLibrary)
        If existing IsNot Nothing Then Return existing
		If _StreamingLibrary Is Nothing Then
			' First touch can come from concurrent HTTP threads; without this two instances
			' get built and one is discarded, splitting a single operation across both.
			SyncLock _StreamingLibraryLock
				If _StreamingLibrary Is Nothing Then
					Dim instance As New StreamingLibrary
					instance.LoadXML()
					' Publish only once fully loaded, so no other thread can observe a
					' half-initialised instance.
					System.Threading.Volatile.Write(_StreamingLibrary, instance)
				End If
			End SyncLock
		End If
		Return System.Threading.Volatile.Read(_StreamingLibrary)
	End Function
	
	''' <summary>B2: 只在实例已被真正使用过时报告降级状态,避免恢复计时器为了检查
	''' 状态反而创建出一个从未被用户打开的媒体库实例。</summary>
	Public Shared Function HasPendingRecovery() As Boolean
        Dim existing As StreamingLibrary = System.Threading.Volatile.Read(_StreamingLibrary)
        Return existing IsNot Nothing AndAlso (existing.LoadTransientError OrElse existing.SavePending)
	End Function

	Public Shared Function TryRecoverPending() As Boolean
        Dim existing As StreamingLibrary = System.Threading.Volatile.Read(_StreamingLibrary)
        If existing Is Nothing Then Return False
        If existing.LoadTransientError Then Return existing.TryRecoverFromTransientLock()
        ' respectSuspended=True:连续失败达上限后,恢复心跳不再每秒重试落盘;
        ' 新的编辑会经 MarkChanged 清除该状态并重新尝试。
        Return existing.SavePending AndAlso existing.SaveXML(True)
	End Function

    ''' <summary>媒体库保存自动重试是否已因连续失败暂停(状态栏文案区分用)。</summary>
    Public Shared Function HasSuspendedSave() As Boolean
        Dim existing As StreamingLibrary = System.Threading.Volatile.Read(_StreamingLibrary)
        Return existing IsNot Nothing AndAlso existing.SaveSuspended
    End Function

    ''' <summary>磁盘上的媒体库文件是否损坏(主备均无法解析)。损坏时写盘被挂起,等待用户修复或删除文件。</summary>
    Public Shared Function HasCorruptLoadError() As Boolean
        Dim existing As StreamingLibrary = System.Threading.Volatile.Read(_StreamingLibrary)
        Return existing IsNot Nothing AndAlso existing.LoadCorruptError
    End Function

    Private Shared Sub SaveChanges()
        If Not StreamingLibrary.SaveXML() Then Throw New StreamingLibrarySaveException()
    End Sub

    Public Shared Function ProcessByNameAndAddElement(Name As String, Description As String, Comments As String, Poster As String, Link As String, LinkVisible As Boolean, IMDB As String, Allocine As String, Filmaffinity As String) As LibraryElement
        ' Movie info services (IMDB/Allocine/Filmaffinity) have been removed because of API changes.
        ' Only the ID values are kept for manual cataloging.

        Return AddElement(Name, Description, Comments, Poster, Link, LinkVisible, IMDB, Allocine, Filmaffinity)
    End Function
	
	Public Shared Function AddElement(Name As String, Description As String, Comments As String, Poster As String, Link As String, LinkVisible As Boolean, IMDB As String, Allocine As String, Filmaffinity As String) As LibraryElement
		Dim e As New LibraryElement
		e.Name = Name
		e.Description = Description
		e.Comments = Comments
		e.IMDB = IMDB
		e.Allocine = Allocine
		e.Filmaffinity = Filmaffinity
		e.Poster = Poster
		e.LastModification = Now
		e.LinkVisible = LinkVisible
		If Link <> LibraryElement.HIDDEN_LINK_DESC Then
			e.Link = Criptografia.ToSecureString(Link)
		Else
			e.Link = New SecureString
		End If
		
		StreamingLibrary.AddNewElement(e)
		SaveChanges()
		Return e
	End Function
	
	Public Shared Function ModifyElement(ID As String, Name As String, Description As String, Comments As String, Poster As String, Link As String, LinkVisible As Boolean, IMDB As String, Allocine As String, Filmaffinity As String) As LibraryElement
		
		Dim l As IEnumerable(Of LibraryElement) = From e As LibraryElement In StreamingLibrary.Elements Where e.ID = ID
		If l.Count > 0 Then
			Dim e As LibraryElement = l.ToArray(0)
			e.Name = Name
			e.Description = Description
			e.Comments = Comments
			e.IMDB = IMDB
			e.Allocine = Allocine
			e.Filmaffinity = Filmaffinity
			e.Poster = Poster
			e.LastModification = Now
			If Link <> LibraryElement.HIDDEN_LINK_DESC Then
				e.Link = Criptografia.ToSecureString(Link)
				e.LinkVisible = LinkVisible
			End If

			StreamingLibrary.MarkChanged()
			SaveChanges()

			Return e
		Else
			Return Nothing
		End If
		
	End Function
	
	Public Shared Sub RemoveElement(ID As String)
		Dim l As IEnumerable(Of LibraryElement) = From e As LibraryElement In StreamingLibrary.Elements Where e.ID = ID
		If l.Count > 0 Then
			StreamingLibrary.RemoveElement(l.ToArray(0))
			SaveChanges()
		End If
	End Sub
	
	Public Shared Function GetElementByID(ID As String) As LibraryElement
		Dim l As IEnumerable(Of LibraryElement) = From e As LibraryElement In StreamingLibrary.Elements Where e.ID = ID
		If l.Count > 0 Then
			Return l.ToArray(0)
		End If
		Return Nothing
	End Function
	
	Public Shared Function GetElements() As List(Of LibraryElement)
		Return (From e As LibraryElement In StreamingLibrary.Elements Order By e.Name).ToList
	End Function
	
	Public Shared Function IsImportedLibrary(data As String) As Boolean
		Return GetImportedLibrary(data).Count > 0
	End Function
	
	Public Shared Function GetImportedLibrary(data As String) As List(Of String)
		' Detecta:
		' 1) el código entre "<ExportedXML>" Y "</ExportedXML>" (con los tags incluidos)
		' 2) el código entre "{MEGALIBRARY}" y "{:MEGALIBRARY}" (sin los tags)
		Dim Libraries As New List(Of String)
		
		
		Dim regx As New Regex("<(?<Tag>ExportedXML)>(?<Content>.*?)</\1>", RegexOptions.IgnoreCase Or RegexOptions.Singleline)
		Dim matches As MatchCollection = regx.Matches(data)
		
		For Each match As Match In matches
			Dim valor As String = "<ExportedXML>" & match.Groups("Content").Value & "</ExportedXML>"
			Libraries.Add(valor)
		Next
		
		regx = New Regex("[<|{](?<Tag>MEGALIBRARY)[>|}](?<Content>.*?)[<|{][/|:]\1[>|}]", RegexOptions.IgnoreCase)
		matches = regx.Matches(data)
		
		For Each match As Match In matches
			Dim valor As String = match.Groups("Content").Value
			Try
				Dim bytes() As Byte = Criptografia.base64urldecodeBytes(valor)
				valor = UnCompressString(bytes)
				Libraries.Add(valor)
			Catch ex As Exception
				Log.WriteError("Error trying to import library [GetImportedLibrary] - error " & ex.ToString & " - Data: " & valor)
			End Try
			
		Next
		Return Libraries
	End Function
	
	Public Shared Function ImportLibrary(Data As String) As Integer
		Dim Imported As Integer = 0
		For Each library As String In GetImportedLibrary(Data)
			Try
				' Cada library es un nodo  "<ExportedXML>" ... "</ExportedXML>"
				Dim xml As New XmlDocument
				Dim settings As New XmlReaderSettings With {.DtdProcessing = DtdProcessing.Prohibit}
				Using reader As XmlReader = XmlReader.Create(New StringReader(library), settings)
					xml.Load(reader)
				End Using
				
				For Each element As XmlNode In xml.DocumentElement.SelectNodes("Elements/Element")
					Dim ele As New LibraryElement
					ele.LoadXML(element, True)
					
					Dim l As IEnumerable(Of LibraryElement) = From e As LibraryElement In StreamingLibrary.Elements Where _
						Criptografia.ToInsecureString(e.Link).ToUpper.Trim = Criptografia.ToInsecureString(ele.Link).ToUpper.Trim
					If l.Count > 0 Then
						Continue For ' Already exists
					End If
					
					ele.LastModification = Now
					StreamingLibrary.AddNewElement(ele)
					Imported += 1
				Next
				SaveChanges()
			Catch ex As StreamingLibrarySaveException
				Throw
			Catch ex As Exception
				Log.WriteError("Error trying to import library [ImportLibrary] - " & Log.SafeException(ex))
			End Try
			
		Next
		Return Imported
	End Function
	
	Public Shared Function ImportLinks(ByRef Config As Configuracion, ByVal URLs As List(Of String)) As Integer
		
		' Convertimos los links de MegaFolder a links individuales
		Dim URLs2 As New Generic.List(Of String)
		For Each URL As String In URLs
			Try
			If URLExtractor.IsMegaFolder(URL) Then
				Dim FolderID As String = URLExtractor.ExtraerFileID(URL)
				Dim FolderKey As String = URLExtractor.ExtraerFileKey(URL)
				Dim SubFolderID As String = URLExtractor.ExtraerSubFolderID(URL)
				Dim SubFileID As String = URLExtractor.ExtraerSubFileID(URL)
                For Each FileURL In MegaFolderHelper.RetrieveLinksFromFolder(FolderID, FolderKey, SubFolderID, SubFileID)
                    URLs2.Add(FileURL.URL)
                Next
			ElseIf URLExtractor.IsELC(URL) Then
				Dim ELC_exc As Exception = Nothing
                For Each FileURL As String In ServerEncoderLinkHelper.ServerDecode(URL, Config, ELC_exc)
                    If URLExtractor.IsMegaFolder(FileURL) Then
                        Dim FolderID As String = URLExtractor.ExtraerFileID(FileURL)
                        Dim FolderKey As String = URLExtractor.ExtraerFileKey(FileURL)
                        Dim SubFolderID As String = URLExtractor.ExtraerSubFolderID(FileURL)
                        Dim SubFileID As String = URLExtractor.ExtraerSubFileID(FileURL)
                        For Each FileURL2 In MegaFolderHelper.RetrieveLinksFromFolder(FolderID, FolderKey, SubFolderID, SubFileID)
                            URLs2.Add(Fichero.HIDDEN_LINK & FileURL2.URL)
                        Next
                    Else
                        URLs2.Add(Fichero.HIDDEN_LINK & FileURL)
                    End If
                Next
                ' N-P2-5 follow-up: ServerDecode never throws - it swallows the failure into
                ' ELC_exc (ByRef) and returns whatever it managed to decode, possibly nothing.
                ' Without this check a bad ELC imported from the web interface vanished with no
                ' trace at all, so N-P2-5's "fail loudly" only held for the URLProcessor path.
                ' Throwing here lands in the per-link Catch below: it logs the real reason and
                ' keeps the rest of the batch. Links already collected above stay in URLs2.
                If ELC_exc IsNot Nothing Then Throw ELC_exc
			Else
				URLs2.Add(URL)
			End If
			Catch ex As Exception
				' 单条坏链(过期 ELC、读不出文件的文件夹)只跳过该条,不中断整批:
				' 与 URLProcessor.ProcessURLs 的按条隔离一致。否则一条坏文件夹链接
				' 抛出的异常会穿过无 Try/Catch 的 ProcesoAjax,导致整个导入请求无响应
				' (此前 RetrieveLinksFromFolder 永不抛,此处也从不抛)。
				Log.WriteWarning("ImportLinks: skipping failed link, keeping the rest of the batch: " & Log.Redact(URL) & " - " & Log.SafeException(ex))
			End Try
		Next
		URLs = URLs2
		
		' Importamos
		Dim imported As Integer = 0
		For Each URL As String In URLs
						
			Dim URLFile As String = URL
			Dim Visible As Boolean = true
			If Not String.IsNullOrEmpty (URL) AndAlso URL.Contains(Fichero.HIDDEN_LINK) Then
				Visible = False
				URLFile = URLFile.Replace(Fichero.HIDDEN_LINK, "")
			End If
			
			If String.IsNullOrEmpty(URLFile) OrElse String.IsNullOrEmpty(Fichero.ExtraerFileID(URLFile)) Then
				Continue For
			End If
			
			Dim URL2 As String = URLFile
			Dim l As IEnumerable(Of LibraryElement) = From e As LibraryElement In StreamingLibrary.Elements Where Criptografia.ToInsecureString(e.Link).ToUpper.Trim = URL2.ToUpper.Trim
			If l.Count > 0 Then
				Continue For ' Already exists
			End If
			
			Dim FileID As String = Fichero.ExtraerFileID(URLFile)
			Dim FileKey As String = Fichero.ExtraerFileKey(URLFile)
			
			Dim info As Conexion.InformacionFichero = Conexion.ObtenerInformacionFichero(Config, FileID, FileKey, False)
			If info.Err = Conexion.TipoError.SinErrores Then
                ProcessByNameAndAddElement(info.Nombre, "", "", "", URLFile, Visible, "", "", "")
			Else
				AddElement("Imported element #" & imported, "", "", "", URLFile, Visible, "", "", "")
			End If
			imported += 1
			
		Next
		Return imported
    End Function



    Public Shared Function ExportElements(ByVal IDs As Generic.List(Of String), HideLinks As Boolean, ByVal PlainText As Boolean) As String

        Dim Xml As New XmlDocument
        Dim Root As XmlNode = Xml.AppendChild(Xml.CreateElement("ExportedXML"))
        Dim ElementList As XmlNode = Root.AppendChild(Xml.CreateElement("Elements"))

        For Each ele As LibraryElement In StreamingLibrary.Elements
            If IDs.Contains(ele.ID) Then
                If HideLinks Then
                    ' Do not flip the shared element: a concurrent SaveXML would
                    ' persist the temporary hidden state. Save a copy instead.
                    Dim copy As LibraryElement = ele.Copy()
                    copy.LinkVisible = False
                    copy.SaveXML(ElementList, True)
                Else
                    ele.SaveXML(ElementList, True)
                End If
            End If
        Next

        Dim str As String = Xml.DocumentElement.OuterXml
        If PlainText Then Return str

        Return "{MEGALIBRARY}" & Criptografia.base64urlencode(CompressString(str)) & "{:MEGALIBRARY}"

    End Function

    Private Shared Function CompressString(str As String) As Byte()
        Using mem As New IO.MemoryStream
            Using gz As New System.IO.Compression.GZipStream(mem, IO.Compression.CompressionMode.Compress, leaveOpen:=True)
                Using sw As New IO.StreamWriter(gz, System.Text.Encoding.UTF8)
                    sw.Write(str)
                End Using
            End Using
            Return mem.ToArray
        End Using
    End Function

    Private Shared Function UnCompressString(bytes() As Byte) As String
        Using mem2 As New IO.MemoryStream(bytes.ToArray)
            Using gz As New System.IO.Compression.GZipStream(mem2, IO.Compression.CompressionMode.Decompress)
                Using sr As New IO.StreamReader(gz, System.Text.Encoding.UTF8)
                    Return sr.ReadToEnd
                End Using
            End Using
        End Using
    End Function

End Class
