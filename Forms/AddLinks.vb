Imports System.Text.RegularExpressions

Public Class AddLinks

    Public Sub New()
        ' Build the complete hierarchy before the first automatic font/DPI scaling pass.
        SuspendLayout()
        Try
            InitializeComponent()
            UiStyles.InitializeForm(Me)
            InitAddLinksLayout()
        Finally
            ResumeLayout(True)
        End Try
    End Sub
	
	Public Main As Main
	Public Config As Configuracion
	Private _hiddenLinksJoined As String = String.Empty
    Public ReadOnly Property HiddenLinks As String
        Get
            EnsureHiddenLinksSynced()
            Return _hiddenLinksJoined
        End Get
    End Property
    ' 隐藏链接与可见占位符一一对应：_hiddenTokens(i) 是文本中第 i 个占位符所代表的 mega://elc?...。
    ' 用户只删掉部分占位行时，只移除被删占位符对应的 token，绝不清空整批隐藏链接。
    Private ReadOnly _hiddenTokens As New Generic.List(Of String)()
    Private _lastSyncedText As String = String.Empty
    Private _syncingHiddenText As Boolean = False
    ' 近期「文本 → token 列表」快照：Ctrl+Z 撤销、剪切后粘贴回、拖拽换行都让文本
    ' 精确回到某个历史状态，占位符文本又全相同，纯首尾 diff 无法恢复当初的对应
    ' （会把已删行的链接错配给别的行、并丢掉一条）。先按文本命中快照恢复，
    ' 命中不了（真正的新编辑）才落到 diff 同步。
    Private ReadOnly _hiddenHistory As New Generic.List(Of Tuple(Of String, Generic.List(Of String), Integer))()
    Public ReadOnly Property LastImportedPackage As Paquete

	' P0-6 UI:链接计数 debounce(300ms,避免大文本每次击键跑正则)+输入框水印
	Private WithEvents _linkCountTimer As Timer
	Private _cueFallbackLabel As Label = Nothing

	Private Const EM_SETCUEBANNER As Integer = &H1501
	<System.Runtime.InteropServices.DllImport("user32.dll", CharSet:=System.Runtime.InteropServices.CharSet.Unicode)>
	Private Shared Function SendMessage(hWnd As IntPtr, msg As Integer, wParam As Integer, lParam As String) As IntPtr
	End Function
	
	Private Sub AddLinks_Load(sender As Object, e As System.EventArgs) Handles Me.Load
		Translate()
		ThemeManager.ApplyTheme(Me)
		ApplyPreflightProgressTheme()
		
		txtRuta.Text = Config.RutaDefecto
		chkCrearDirectorio.Checked = Config.CrearDirectorioPaquete
        chkUnZip.Checked = Config.ExtraerAutomaticamente
        chkStartDownload.Checked = True
		
		'OpcionesPaquete 常显(历史条件已废弃,见 git)。
		OpcionesPaquete.Visible = True
		
		If Config.MantenerUltimaConfiguracion And UltimaConfiguracionUsada.ExisteUltimaConfiguracion Then
			chkCrearDirectorio.Checked = UltimaConfiguracionUsada.CrearDirectorioPaquete
			chkUnZip.Checked = UltimaConfiguracionUsada.ExtraerAutomaticamente
            txtRuta.Text = UltimaConfiguracionUsada.RutaDescarga
            chkStartDownload.Checked = UltimaConfiguracionUsada.IniciarDescarga
        End If

        chkUnZip_CheckedChanged(Nothing, Nothing)

		' P0-6:计数 Timer 挂 components,随窗体释放(本窗体每次打开新建,防泄漏)
		If Me.components IsNot Nothing Then
			_linkCountTimer = New Timer(Me.components)
		Else
			_linkCountTimer = New Timer()
		End If
		_linkCountTimer.Interval = 300
		
		FitAddLinksToWorkingArea(True)
        addLinksLayoutReady = True
        ObserveDownloadIdentities()
        UpdateAddLinksInputHeight()
		
    End Sub

    <System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet:=System.Runtime.InteropServices.CharSet.Unicode)>
    Private Shared Sub SetWindowTheme(hwnd As IntPtr, pszSubAppName As String, pszSubIdList As String)
    End Sub

    Private Sub ApplyPreflightProgressTheme()
        Try
            If preflightProgressBar IsNot Nothing AndAlso preflightProgressBar.IsHandleCreated Then
                SetWindowTheme(preflightProgressBar.Handle, "", "")
            End If
            If preflightProgressBar IsNot Nothing Then
                preflightProgressBar.BackColor = ThemeManager.GetColor("ControlBack")
                preflightProgressBar.ForeColor = ThemeManager.GetColor("Selection")
            End If
        Catch
        End Try
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        ApplyPreflightProgressTheme()
    End Sub

    Public Function AgregarEnlaces(texto As String, limpiarContenidoAnterior As Boolean, ByVal ExtraerURLs As Boolean, EsconderLinks As Boolean, Optional parsed As Generic.List(Of String) = Nothing) As Boolean

        If importBusy OrElse onSelectionPage Then
            deferredInputs.Add(Tuple.Create(texto, ExtraerURLs, EsconderLinks, parsed))
            If preflightView IsNot Nothing Then preflightView.ShowNotice(Language.GetText("AddLinks_Deferred"))
            Return False ' Keep the current selection stable; merge new links on return.
        End If
        If parsed IsNot Nothing AndAlso Not limpiarContenidoAnterior AndAlso Not EsconderLinks Then
            If parsed.Count = 0 Then Return False
            Dim addition As String = If(ExtraerURLs, String.Join(vbNewLine, parsed), texto)
            If txtLinks.TextLength > 0 Then txtLinks.AppendText(vbNewLine)
            txtLinks.AppendText(addition)
            Return True
        End If

        Dim previousText As String = Me.txtLinks.Text
        If limpiarContenidoAnterior Then
            ClearHiddenLinks()
        Else
            texto = Me.txtLinks.Text & vbNewLine & texto
        End If

        Dim URLs As Generic.List(Of String) = If(parsed IsNot Nothing AndAlso Not EsconderLinks, parsed, URLExtractor.ExtraerURLs(texto))
        If URLs IsNot Nothing AndAlso URLs.Count > 0 Then

            If ExtraerURLs Then
                texto = String.Join(vbNewLine, URLs)
                If parsed IsNot Nothing AndAlso Not limpiarContenidoAnterior Then texto = previousText & vbNewLine & texto

            End If

            If EsconderLinks Then
                ' 每个链接独立编码为一个 token，与文本中的每个占位符一一对应，
                ' 这样后续删除任意一行占位符都能精确移除对应链接。
                If Not limpiarContenidoAnterior Then
                    SyncHiddenTokensWithText(Me.txtLinks.Text)
                    ' 仅当旧文本整体保留在输出开头时，旧占位符才仍然排在新增占位符前面。
                    If Not texto.StartsWith(previousText, StringComparison.Ordinal) Then _hiddenTokens.Clear()
                End If
                Dim sourceUrls As Generic.List(Of String) = URLExtractor.ExtraerURLs(texto)
                ' Retain sourceUrls order for display, but scan the raw text for
                ' every occurrence: ExtraerURLs de-duplicates, so a repeated
                ' URL must not leave its second plaintext occurrence visible.
                Dim tokenByUrl As New Generic.Dictionary(Of String, String)(StringComparer.Ordinal)
                If sourceUrls IsNot Nothing Then
                    For Each url In sourceUrls
                        Dim h As New ServerEncoderLinkHelper.MegaLink
                        h.FileID = URLExtractor.ExtraerFileID(url)
                        h.FileKey = URLExtractor.ExtraerFileKey(url)
                        h.MegaFolder = URLExtractor.IsMegaFolder(url)
                        h.SubFolderID = URLExtractor.ExtraerSubFolderID(url)
                        h.SubFileID = URLExtractor.ExtraerSubFileID(url)
                        Dim singleLink As New Generic.List(Of ServerEncoderLinkHelper.MegaLink) From {h}
                        tokenByUrl(url) = "mega://elc?" & ServerEncoderLinkHelper.ServerEncode("HIDDEN", singleLink, Me.Config)
                    Next
                End If
                Dim newTokens As New Generic.List(Of String)()
                If sourceUrls IsNot Nothing Then
                    Dim searchFrom As Integer = _hiddenTokens.Count * Math.Max(1, Fichero.HIDDEN_LINK_DESC.Length)
                    ' Appended source comes after the previously synced visible
                    ' text; existing placeholders have already been replaced.
                    Dim scan As Integer = 0
                    While scan < texto.Length
                        Dim matchedUrl As String = Nothing
                        For Each url In sourceUrls
                            If scan + url.Length <= texto.Length AndAlso
                               String.Compare(texto, scan, url, 0, url.Length, StringComparison.Ordinal) = 0 Then
                                matchedUrl = url
                                Exit For
                            End If
                        Next
                        If matchedUrl Is Nothing Then
                            scan += 1
                        Else
                            ' The first _hiddenTokens.Count placeholders were
                            ' already in the previous batch; skip encoding a
                            ' token for them again.
                            Dim placeholderIndex As Integer = CountHiddenPlaceholders(texto.Substring(0, scan))
                            texto = texto.Substring(0, scan) & Fichero.HIDDEN_LINK_DESC & texto.Substring(scan + matchedUrl.Length)
                            If placeholderIndex >= _hiddenTokens.Count Then newTokens.Add(tokenByUrl(matchedUrl))
                            scan += Fichero.HIDDEN_LINK_DESC.Length
                        End If
                    End While
                End If
                _hiddenTokens.AddRange(newTokens)
                Dim reconciled As Generic.List(Of String) = ReconcileDuplicateHiddenTokens(texto, _hiddenTokens)
                _hiddenTokens.Clear()
                _hiddenTokens.AddRange(reconciled)
                RebuildHiddenLinksString()
            End If

            SetHiddenSourceText(texto)

            Return True
        Else
            Return False
        End If
    End Function

    Private Sub Translate()
        Me.Text = Language.GetText("Add links")
        Me.OpcionesPaquete.Text = Language.GetText("Options")
        Me.chkUnZip.Text = Language.GetText("Automatic extraction")
        Me.chkCrearDirectorio.Text = Language.GetText("Create directory")
        Me.btnExaminar.Text = Language.GetText("Browse")
        Me.Label2.Text = Language.GetText("Name") & ":"
        Me.Label1.Text = Language.GetText("Path") & ":"
        Me.btnAgregar.Text = Language.GetText("AddLinks_SelectFiles")
        Me.btnWatchOnline.Text = Language.GetText("Watch Online")
        Me.chkStartDownload.Text = Language.GetText("Start download")
        Me.lblPassword.Text = Language.GetText("Password") & ":"
        Me.linkStegano.Text = Language.GetText("Retrieve links from an image")
        'Me.LinkLabel1.Text = Language.GetText("Watch Online help link")
    End Sub

    Private Sub AddLinks_Shown(sender As Object, e As System.EventArgs) Handles Me.Shown
        If inputView Is Nothing Then TrySetCueBanner()
        UpdateLinkCount()
        PonerFoco()
        If TryReviewOnShown() Then Return
        If inputView IsNot Nothing Then
            If txtLinks.TextLength > 0 Then inputView.Ui.Button("SelectFiles").Focus() Else FocusInput()
        ElseIf Not String.IsNullOrEmpty(txtLinks.Text) Then
            btnAgregar.Focus()
        Else
            txtLinks.Focus()
        End If
    End Sub

    Public Sub PonerFoco()
        ' The modal owner keeps this window above Main without making it globally topmost.
        Me.Activate()
    End Sub

    Private Shared Function CountHiddenPlaceholders(text As String) As Integer
        If String.IsNullOrEmpty(text) Then Return 0
        Dim count As Integer = 0
        Dim index As Integer = 0
        While True
            index = text.IndexOf(Fichero.HIDDEN_LINK_DESC, index, StringComparison.Ordinal)
            If index < 0 Then Exit While
            count += 1
            index += Fichero.HIDDEN_LINK_DESC.Length
        End While
        Return count
    End Function

    Private Sub RebuildHiddenLinksString()
        _hiddenLinksJoined = String.Join(vbNewLine, _hiddenTokens)
    End Sub

    Public Shared Function ReconcileDuplicateHiddenTokens(text As String, tokensInOrder As Generic.List(Of String)) As Generic.List(Of String)
        If tokensInOrder Is Nothing Then Return New Generic.List(Of String)()
        Dim result As New Generic.List(Of String)(tokensInOrder)
        If String.IsNullOrEmpty(text) Then Return result
        Dim count As Integer = CountHiddenPlaceholders(text.Replace(vbCr, String.Empty))
        If count = 0 OrElse result.Count = 0 Then Return result
        ' Group identical tokens, preserve first occurrence order.
        Dim seen As New Generic.HashSet(Of String)(StringComparer.Ordinal)
        Dim unique As New Generic.List(Of String)()
        For Each token As String In result
            If token Is Nothing Then Continue For
            If seen.Add(token) Then unique.Add(token)
        Next
        If unique.Count = 0 Then Return result
        If unique.Count >= count Then
            ' Enough distinct tokens are already present in a different order;
            ' keep their existing relative order and extend/truncate to the
            ' number of visible placeholders.
            If unique.Count > count Then unique.RemoveRange(count, unique.Count - count)
            Return unique
        End If
        ' Fewer distinct tokens than visible rows means sourceUrls de-duping
        ' omitted a repeated line. Duplicate the last distinct token for the
        ' remaining rows: identical source URLs were already encoded identically
        ' upstream, and this keeps every visible row hidden instead of leaking
        ' the second plaintext URL.
        While unique.Count < count
            unique.Add(unique(unique.Count - 1))
        End While
        Return unique
    End Function

    ' Remember text -> token snapshots (latest 512). The third element is the
    ' RichTextBox undo stack position: exact-text restore is only trusted when
    ' the current text was reached by moving the undo cursor back to that same
    ' point, not by typing/pasting a coincidentally identical string.
    Private Sub RememberHiddenState()
        If _hiddenTokens.Count = 0 Then Return
        Dim text As String = If(txtLinks.Text, String.Empty).Replace(vbCr, String.Empty)
        If CountHiddenPlaceholders(text) <> _hiddenTokens.Count Then Return
        Dim undoPos As Integer = GetHiddenUndoPosition()
        _hiddenHistory.RemoveAll(Function(h) String.Equals(h.Item1, text, StringComparison.Ordinal) AndAlso h.Item3 = undoPos)
        _hiddenHistory.Add(Tuple.Create(text, New Generic.List(Of String)(_hiddenTokens), undoPos))
        While _hiddenHistory.Count > 512
            _hiddenHistory.RemoveAt(0)
        End While
    End Sub

    Private Function GetHiddenUndoPosition() As Integer
        If linkEditor IsNot Nothing Then Return editorVersion
        Try
            If txtLinks Is Nothing OrElse txtLinks.IsDisposed OrElse Not txtLinks.IsHandleCreated Then Return -1
            ' EM_GETUNDOPOS (0xC7): first undo position in the edit buffer.
            ' Undo/redo restore changes this value; typing/pasting a copied
            ' placeholder does not move it back to the recorded point.
            Return CInt(SendMessage(txtLinks.Handle, &HC7, 0, Nothing))
        Catch
            Return -1
        End Try
    End Function

    ' 文本回到历史状态时按快照整表恢复（undo/redo、剪切粘贴回、拖拽换行）。
    Private Function TryRestoreHiddenFromHistory(newText As String) As Boolean
        If linkEditor IsNot Nothing AndAlso Not editorUndo Then Return False
        If CountHiddenPlaceholders(newText) <= 0 Then Return False
        For i As Integer = _hiddenHistory.Count - 1 To 0 Step -1
            Dim h = _hiddenHistory(i)
            If h.Item3 >= 0 AndAlso h.Item3 = GetHiddenUndoPosition() AndAlso
               String.Equals(h.Item1, newText, StringComparison.Ordinal) AndAlso
               CountHiddenPlaceholders(newText) = h.Item2.Count AndAlso
               Not h.Item2.SequenceEqual(_hiddenTokens) Then
                _hiddenTokens.Clear()
                _hiddenTokens.AddRange(h.Item2)
                RebuildHiddenLinksString()
                Return True
            End If
        Next
        Return False
    End Function

    Private Sub ClearHiddenLinks()
        _hiddenTokens.Clear()
        _hiddenLinksJoined = String.Empty
        ' 新一轮输入的入口：清掉历史快照，防止之后出现同文本新占位符被误命中。
        _hiddenHistory.Clear()
    End Sub

    Private Sub SetHiddenSourceText(value As String)
        _syncingHiddenText = True
        Try
            Me.txtLinks.Text = value
        Finally
            _syncingHiddenText = False
        End Try
        ' 记录规范化后的文本作为下次 diff 的基准。
        _lastSyncedText = Me.txtLinks.Text
        RememberHiddenState()
    End Sub

    Private Sub EnsureHiddenLinksSynced()
        Dim current As String = If(txtLinks.Text, String.Empty).Replace(vbCr, String.Empty)
        Dim baseline As String = If(_lastSyncedText, String.Empty).Replace(vbCr, String.Empty)
        If Not String.Equals(current, baseline, StringComparison.Ordinal) Then
            SyncHiddenTokensWithText(txtLinks.Text)
        End If
    End Sub

    ''' <summary>把文本框编辑同步到隐藏链接列表：只移除被本次编辑覆盖/删除的占位符所对应的 token。</summary>
    Private Sub SyncHiddenTokensWithText(newText As String)
        ' 统一换行为 \n 再 diff，避免 RichTextBox 在句柄创建前后对 \n / \r\n 的规范化差异造成伪差异。
        Dim oldText As String = If(_lastSyncedText, String.Empty).Replace(vbCr, String.Empty)
        newText = If(newText, String.Empty).Replace(vbCr, String.Empty)
        If newText = oldText Then
            _lastSyncedText = txtLinks.Text
            Return
        End If
        ' 历史命中（undo/redo 回到旧文本、剪切行粘贴回、拖拽换行）：按当初的
        ' token 列表整表恢复，而不是让首尾 diff 在全同文本下猜对应关系。
        ' 必须放在下面的空文本/空列表提前返回之前：清空后 Ctrl+Z 回到旧文本时
        ' token 列表已空，这条路径是唯一能恢复的机会。
        If TryRestoreHiddenFromHistory(newText) Then
            _lastSyncedText = txtLinks.Text
            RememberHiddenState()
            Return
        End If

        If String.IsNullOrWhiteSpace(newText) OrElse _hiddenTokens.Count = 0 Then
            _hiddenTokens.Clear()
            RebuildHiddenLinksString()
            _lastSyncedText = txtLinks.Text
            Return
        End If

        ' 计算新旧文本的公共前后缀。连续占位符文本完全相同，纯前缀贪心会把“删掉第 1 行”
        ' 误当成“删掉最后 1 行”；删除后光标总是停留在实际编辑位置，用光标位置对前缀做截断消歧。
        Dim minLen As Integer = Math.Min(oldText.Length, newText.Length)
        Dim prefixLen As Integer = 0
        While prefixLen < minLen AndAlso oldText(prefixLen) = newText(prefixLen)
            prefixLen += 1
        End While
        Dim cursorPos As Integer = newText.Length
        Try
            If txtLinks IsNot Nothing AndAlso Not txtLinks.IsDisposed AndAlso txtLinks.IsHandleCreated Then
                cursorPos = txtLinks.SelectionStart
            End If
        Catch
            cursorPos = newText.Length
        End Try
        If editorOffset >= 0 Then cursorPos = editorOffset
        If cursorPos >= 0 AndAlso cursorPos < prefixLen Then prefixLen = cursorPos

        Dim suffixLen As Integer = 0
        While suffixLen < minLen - prefixLen AndAlso oldText(oldText.Length - 1 - suffixLen) = newText(newText.Length - 1 - suffixLen)
            suffixLen += 1
        End While
        Dim oldEditEnd As Integer = oldText.Length - suffixLen

        ' 按占位符在旧文本中的起始位置依次对应 _hiddenTokens 下标。
        ' 注意：连续多个占位符文本完全相同，前缀匹配可能跨过边界上同名的占位符，
        ' 因此先收集完全落在编辑区间之外的占位符，再按剩余名额从区间内的占位符顺序补足，
        ' 确保“屏幕上剩几个占位符，HiddenLinks 里就有几个对应链接”。
        Dim oldStarts As New Generic.List(Of Integer)()
        Dim search As Integer = 0
        While True
            Dim idx As Integer = oldText.IndexOf(Fichero.HIDDEN_LINK_DESC, search, StringComparison.Ordinal)
            If idx < 0 Then Exit While
            oldStarts.Add(idx)
            search = idx + Fichero.HIDDEN_LINK_DESC.Length
        End While

        Dim outsideKept As New Generic.List(Of Integer)()
        Dim insideBoundary As New Generic.List(Of Integer)()
        For i As Integer = 0 To oldStarts.Count - 1
            Dim startPos As Integer = oldStarts(i)
            Dim endPos As Integer = startPos + Fichero.HIDDEN_LINK_DESC.Length
            If endPos <= prefixLen OrElse startPos >= oldEditEnd Then
                outsideKept.Add(i)
            Else
                insideBoundary.Add(i)
            End If
        Next

        Dim remainingCount As Integer = CountHiddenPlaceholders(newText)
        Dim needFromInside As Integer = Math.Max(0, remainingCount - outsideKept.Count)
        Dim chosen As New Generic.List(Of Integer)(outsideKept)
        Dim taken As Integer = 0
        For Each idx As Integer In insideBoundary
            If taken >= needFromInside Then Exit For
            chosen.Add(idx)
            taken += 1
        Next
        chosen.Sort()

        Dim kept As New Generic.List(Of String)()
        For Each idx As Integer In chosen
            If idx < _hiddenTokens.Count Then kept.Add(_hiddenTokens(idx))
        Next
        _hiddenTokens.Clear()
        _hiddenTokens.AddRange(kept)
        RebuildHiddenLinksString()
        _lastSyncedText = txtLinks.Text
        RememberHiddenState()
    End Sub

	''' <summary>P0-6:输入变化只重启 debounce 计时,真正的正则解析在 Tick 里跑一次。</summary>
	Private Sub txtLinks_TextChanged(sender As Object, e As System.EventArgs) Handles txtLinks.TextChanged
        ' RichEdit may report a formatting-only change on a system theme update.
        If onSelectionPage AndAlso Not _syncingHiddenText AndAlso String.Equals(txtLinks.Text, _lastSyncedText, StringComparison.Ordinal) Then Return
		' 同步与 HiddenLinks 的对应关系：只丢弃被用户删掉的占位符对应的隐藏链接，
		' 文本框中仍保留的占位符必须继续指向它自己的隐藏链接。
		If Not _syncingHiddenText Then
			SyncHiddenTokensWithText(txtLinks.Text)
		End If
		PreflightInputChanged()
		If _linkCountTimer IsNot Nothing Then
			_linkCountTimer.Stop()
			_linkCountTimer.Start()
		End If
	End Sub

	Private Sub _linkCountTimer_Tick(sender As Object, e As System.EventArgs) Handles _linkCountTimer.Tick
		_linkCountTimer.Stop()
		UpdateLinkCount()
	End Sub

	Private Sub AddLinks_FormClosed(sender As Object, e As System.Windows.Forms.FormClosedEventArgs) Handles Me.FormClosed
		DisposePreflight()
		Try
			If _linkCountTimer IsNot Nothing Then _linkCountTimer.Dispose()
		Catch
		End Try
	End Sub

	''' <summary>
	''' P0-6:RichTextBox 水印。EM_SETCUEBANNER 在部分 RichEdit 版本上返回 0,
	''' 此时使用带主题色的提示 Label，点击交还输入焦点，随 Shown 只建一次。
	''' </summary>
	Private Sub TrySetCueBanner()
		Try
			Dim cue As String = Language.GetText("AddLinks_CueBanner")
			Dim ok As Boolean = False
			If txtLinks.IsHandleCreated AndAlso Not String.IsNullOrEmpty(cue) Then
				ok = (SendMessage(txtLinks.Handle, EM_SETCUEBANNER, 0, cue) <> IntPtr.Zero)
			End If
			If Not ok Then
				If _cueFallbackLabel Is Nothing OrElse _cueFallbackLabel.IsDisposed Then
					_cueFallbackLabel = New Label()
					_cueFallbackLabel.AutoSize = True
					_cueFallbackLabel.Enabled = True
					_cueFallbackLabel.BackColor = txtLinks.BackColor
					' RC:深色下水印此前默认黑字不可见,固定灰字。
					UiStyles.SetRole(_cueFallbackLabel, UiStyles.Role.Muted)
					_cueFallbackLabel.Location = New Point(4, 3)
					_cueFallbackLabel.Text = cue
					txtLinks.Controls.Add(_cueFallbackLabel)
					AddHandler _cueFallbackLabel.Click, Sub() txtLinks.Focus()
					_cueFallbackLabel.BringToFront()
				End If
				UpdateAddLinksCueBounds()
				_cueFallbackLabel.Visible = (txtLinks.TextLength = 0)
			End If
		Catch ex As Exception
			Log.WriteError("TrySetCueBanner failed: " & ex.ToString)
		End Try
	End Sub


    Private Sub btnExaminar_Click(sender As System.Object, e As System.EventArgs) Handles btnExaminar.Click

        Dim ExaminarDirectorio As New FolderBrowserDialog
        ExaminarDirectorio.Description = Language.GetText("Select directory")

        If ExaminarDirectorio.ShowDialog = Windows.Forms.DialogResult.OK Then
            txtRuta.Text = ExaminarDirectorio.SelectedPath
        End If

        ExaminarDirectorio.Dispose()

    End Sub

    Private Function ExtraerURLs() As Generic.List(Of String)
        EnsureHiddenLinksSynced()
        Return URLExtractor.ExtraerURLs(txtLinks.Text & vbNewLine & HiddenLinks)
    End Function

    Private Sub btnAgregar_Click(sender As System.Object, e As System.EventArgs) Handles btnAgregar.Click
        ShowSelectionPage()
    End Sub

    ''' <summary>v2.5 beta: 文件夹读取进度窗(常亮计数 + 取消=丢弃结果)。</summary>
    Private Class FolderResolveProgressForm
        Inherits Form
        Implements IWorkspacePage

        Private Sub BuildProgress(p As WorkspaceDialog) Implements IWorkspacePage.Build
            p.Configure("Folder", 480, 251, 380, 225)
            p.Stack.Children.Add(p.Card("", p.BoundNote(lbl, "Reading", False), New System.Windows.Controls.ProgressBar With {.IsIndeterminate = True}))
            p.EscapeCommand = Sub() OnCancel(Me, EventArgs.Empty)
            p.FooterButton(Language.GetText("Cancel"), p.EscapeCommand)
        End Sub

        Public Cancelled As Boolean = False
        Public ReadOnly CancelSource As New System.Threading.CancellationTokenSource()
        Private ReadOnly lbl As New Label()
        Private ReadOnly bar As New ProgressBar()
        ' 卡住可感知：解析主体是同步阻塞 I/O（单次 60s+），计数可能几分钟不动。
        ' 用 1s 滴答刷"已用秒数"，转圈 freeze 时用户能区分"还活着"与"死了"，取消键也敢点。
        ' 后缀纯数字+s，无需进语言系统。
        Private ReadOnly _started As Date = Now
        Private _lastCount As Integer = 0
        Private WithEvents _elapsedTimer As New System.Windows.Forms.Timer()

        <System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet:=System.Runtime.InteropServices.CharSet.Unicode)>
        Private Shared Sub SetWindowTheme(hWnd As IntPtr, appName As String, idList As String)
        End Sub

        Public Sub New()
            Me.Text = Language.GetText("Add links")
            Me.FormBorderStyle = FormBorderStyle.FixedDialog
            Me.MaximizeBox = False
            Me.MinimizeBox = False
            Me.ShowInTaskbar = False
            Me.StartPosition = FormStartPosition.CenterParent
            Me.Icon = Global.MegaDownloader.My.Resources.Resources.icono
            Me.Size = New System.Drawing.Size(380, 130)
            lbl.Left = 12
            lbl.Top = 12
            lbl.Width = 340
            lbl.Height = 40
            bar.Left = 12
            bar.Top = 58
            bar.Width = 250
            bar.Height = 23
            bar.Style = ProgressBarStyle.Marquee
            Dim btn As New Button()
            btn.Text = Language.GetText("Cancel")
            If String.IsNullOrEmpty(btn.Text) Then btn.Text = "Cancel"
            btn.Left = 270
            btn.Top = 56
            btn.Width = 82
            btn.Height = 25
            AddHandler btn.Click, AddressOf OnCancel
            Me.Controls.Add(lbl)
            Me.Controls.Add(bar)
            Me.Controls.Add(btn)
            ThemeManager.ApplyTheme(Me)
            ApplyProgressTheme()
            SetCount(0)
            Try
                _elapsedTimer.Interval = 1000
                _elapsedTimer.Start()
            Catch
            End Try
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            Try
                If disposing Then
                    Try
                        _elapsedTimer.Stop()
                    Catch
                    End Try
                    _elapsedTimer.Dispose()
                    Try
                        CancelSource.Cancel()
                    Catch
                    End Try
                    CancelSource.Dispose()
                End If
            Finally
                MyBase.Dispose(disposing)
            End Try
        End Sub

        ''' <summary>原生 ProgressBar 在视觉样式下忽略 Back/ForeColor(主列表靠 OLV 自绘才解决)。
        ''' 此处去视觉样式走经典绘制,颜色跟主题,Marquee 照常滚动。</summary>
        Private Sub ApplyProgressTheme()
            Try
                If bar.IsHandleCreated Then
                    SetWindowTheme(bar.Handle, "", "")
                End If
                bar.BackColor = ThemeManager.GetColor("ControlBack")
                bar.ForeColor = ThemeManager.GetColor("Selection")
            Catch
            End Try
        End Sub

        Protected Overrides Sub OnHandleCreated(e As EventArgs)
            MyBase.OnHandleCreated(e)
            ApplyProgressTheme()
        End Sub

        Private Sub OnCancel(sender As Object, e As EventArgs)
            Cancelled = True
            ' 真取消:此前只关窗丢结果,后台把整个文件夹解析跑完,熔断期也在耗 API。
            Try
                CancelSource.Cancel()
            Catch
            End Try
            Me.Close()
        End Sub

        Public Sub SetCount(n As Integer)
            If Me.InvokeRequired Then
                Me.BeginInvoke(New Action(Of Integer)(AddressOf SetCount), n)
                Return
            End If
            _lastCount = n
            RenderLabel()
        End Sub

        Private Sub _elapsedTimer_Tick(sender As Object, e As EventArgs) Handles _elapsedTimer.Tick
            Try
                If Me.IsDisposed OrElse Me.Disposing Then Return
                RenderLabel()
            Catch
            End Try
        End Sub

        Private Sub RenderLabel()
            Dim base As String
            If _lastCount <= 0 Then
                base = Language.GetText("Folder_Reading")
            Else
                base = Language.GetText("Folder_Reading_Count").Replace("%N%", _lastCount.ToString())
            End If
            Dim secs As Long = CLng(Now.Subtract(_started).TotalSeconds)
            If secs < 0 Then secs = 0
            lbl.Text = base & " (" & secs & "s)"
        End Sub
    End Class

    ''' <summary>P0-2:解析取消/完成的统一复位。ResolveUrlsAsync 被 Add 与 Watch 共用,
    ''' 取消分支必须同时复位两个按钮 + _watchResolving,否则 Watch 取消一次就永久锁死。</summary>
    Private Sub ResetResolveButtons()
        _watchResolving = False
        Try
            If btnAgregar IsNot Nothing AndAlso Not btnAgregar.IsDisposed Then
                btnAgregar.Enabled = True
                btnAgregar.Text = Language.GetText("AddLinks_SelectFiles")
            End If
        Catch
        End Try
        Try
            If btnWatchOnline IsNot Nothing AndAlso Not btnWatchOnline.IsDisposed Then
                btnWatchOnline.Enabled = True
            End If
        Catch
        End Try
    End Sub

    Private Sub ResolveUrlsAsync(URLs As Generic.List(Of String), onDone As Action(Of Generic.List(Of URLProcessor.FileURL), Exception, FolderResolveProgressForm))
        Dim dlg As New FolderResolveProgressForm()
        WorkspaceDialog.Prepare(dlg, Me)
        dlg.Show(Me)
        Dim prog As New Progress(Of Integer)(Sub(n) dlg.SetCount(n))
        Dim cfg As Configuracion = Me.Config
        Dim ct As System.Threading.CancellationToken = dlg.CancelSource.Token
        Dim ui As System.Threading.Tasks.TaskScheduler = System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext()
        System.Threading.Tasks.Task.Run(Function() URLProcessor.ProcessURLs(URLs, cfg, prog, ct), ct).ContinueWith(
            Sub(t)
                Dim wasCancelled As Boolean = dlg.Cancelled
                Try
                    dlg.Close()
                Catch
                End Try
                dlg.Dispose()
                If Me.IsDisposed Then Return
                If wasCancelled Then
                    ResetResolveButtons()
                    Return
                End If
                If t.IsFaulted Then
                    Dim inner As Exception = If(t.Exception IsNot Nothing AndAlso t.Exception.InnerException IsNot Nothing, t.Exception.InnerException, DirectCast(t.Exception, Exception))
                    onDone(Nothing, inner, Nothing)
                ElseIf t.IsCanceled Then
                    ResetResolveButtons()
                Else
                    onDone(t.Result, Nothing, Nothing)
                End If
            End Sub, ui)
    End Sub

    ''' <summary>N-P2-1: in breakthrough mode nothing is quarantined and the Retry-now
    ''' banner never appears, so the standard Quota_Error text would promise pause/resume/
    ''' retry mechanisms that do not exist in that mode. Shared by OnResolveForAdd and
    ''' OnResolveForWatch, where this block was duplicated verbatim.</summary>
    Private Shared Function GetQuotaErrorMessage() As String
        If Not MegaQuotaManager.IsBreakthroughMode() Then Return Language.GetText("Quota_Error")
        Dim quotaMsg As String = Language.GetText("Quota_Error_Breakthrough")
        If String.IsNullOrEmpty(quotaMsg) OrElse quotaMsg = "Quota_Error_Breakthrough" Then
            quotaMsg = "MEGA transfer quota exceeded while reading the shared folder (HTTP 509 / -17). Breakthrough mode is on: the queue is not paused automatically - change IP or proxy and try again."
        End If
        Return quotaMsg
    End Function


    Private Async Function FinishAddPackageAsync(urls As Generic.List(Of URLProcessor.FileURL), megaAccountEmail As String) As System.Threading.Tasks.Task(Of Boolean)
        Dim name As String = txtNombre.Text
        Dim path As String = txtRuta.Text
        Dim create As Boolean = chkCrearDirectorio.Checked
        Dim extract As Boolean = chkUnZip.Checked
        Dim password As String = txtPassword.Text
        Dim token As System.Threading.CancellationToken = importCancellation.Token
        Dim progress As New PreflightProgress.ItemReporter(Sub(count) System.Threading.Volatile.Write(importCompleted, count))
        Dim package As Paquete = Await System.Threading.Tasks.Task.Run(Function() DownloadPackageBuilder.Build(urls, name, path, create, extract, password, token, progress, megaAccountEmail), token)
        importCommitting = True
        RefreshImportProgress()
        ' Give the final stage a paint turn before the synchronous queue publication.
        Await System.Threading.Tasks.Task.Yield()
        If preflightDisposed OrElse token.IsCancellationRequested Then
            For Each file As Fichero In package.ListaFicheros
                file.Dispose()
            Next
            token.ThrowIfCancellationRequested()
            Return False
        End If
        Try
            Main.AgregarPaquete(package, False, True)
        Catch ex As Exception
            If Not Main.IsPackageQueued(package) Then
                For Each file As Fichero In package.ListaFicheros
                    file.Dispose()
                Next
                Throw
            End If
            ' Queue ownership has already transferred. A later refresh/notification
            ' failure must not report this batch as uncommitted or dispose its files.
            Log.WriteError("Imported tasks were queued, but post-add updates failed: " & Log.SafeException(ex))
            Main.SaveImportedQueueInBackground()
        End Try
        _LastImportedPackage = package
        Return True
    End Function


    ' 在线观看解析进行中标记：ResolveUrlsAsync 是异步的，连点/双击会并发跑两次
    ' 解析，同样的链接被解析两次还可能弹两个 VLC。进行中直接忽略新的点击。
    Private _watchResolving As Boolean = False

    Private Sub btnWatchOnline_Click(sender As System.Object, e As System.EventArgs) Handles btnWatchOnline.Click
        If Not Config.ServidorStreamingActivo Then
            WorkspacePrompt.Ask(Me, Language.GetText("Streaming server not activated"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If

        If String.IsNullOrEmpty(Config.VLCPath) Then
            WorkspacePrompt.Ask(Me, Language.GetText("Missing VLC Path"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If
        Dim URLs As Generic.List(Of String) = ExtraerURLs()
        If URLs.Count = 0 Then
            WorkspacePrompt.Ask(Me, Language.GetText("Links not valid"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
            Exit Sub
        End If

        If _watchResolving Then Return
        _watchResolving = True
        btnWatchOnline.Enabled = False
        btnAgregar.Enabled = False

        ResolveUrlsAsync(URLs, AddressOf OnResolveForWatch)
    End Sub

    Private Sub OnResolveForWatch(URLs2 As Generic.List(Of URLProcessor.FileURL), err As Exception, unused As FolderResolveProgressForm)
        Try
            If err IsNot Nothing Then
                If TypeOf err Is MegaQuotaExceededException Then
                    WorkspacePrompt.Ask(Me, GetQuotaErrorMessage(), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Warning)
                ElseIf TypeOf err Is ApplicationException Then
                    ' Localized ApplicationException (folder network errors etc.): safe to show.
                    Log.WriteError("Error resolving links for streaming: " & err.ToString)
                    WorkspacePrompt.Ask(Me, err.Message, Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                Else
                    ' Generic errors may contain raw English/technical text: log full detail,
                    ' show sanitized first line (redacted) per DownloadAdvice pattern.
                    Log.WriteError("Error resolving links for streaming: " & err.ToString)
                    WorkspacePrompt.Ask(Me, DownloadAdvice.FirstLine(Log.Redact(err.Message)), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                End If
                Return
            End If
            If URLs2 Is Nothing OrElse URLs2.Count = 0 Then
                WorkspacePrompt.Ask(Me, Language.GetText("Links not valid"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                Return
            End If
            Dim link As String = StreamingHelper.CreateStreamingLink(URLs2(0).URL, Config.ServidorStreamingPuerto, Config)
            If String.IsNullOrEmpty(link) Then
                WorkspacePrompt.Ask(Me, Language.GetText("Links not valid"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                Return
            End If
            If Not StreamingHelper.WatchOnline(Config.VLCPath, link) Then
                WorkspacePrompt.Ask(Me, Language.GetText("VLC could not be started"), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
                Return
            End If
            Me.Close()
        Catch ex As Exception
            Log.WriteError("Error resolving links for streaming: " & ex.ToString)
            ' Generic catch: don't leak raw exception text; show sanitized first line.
            WorkspacePrompt.Ask(Me, DownloadAdvice.FirstLine(Log.Redact(ex.Message)), Language.GetText("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error)
        Finally
            _watchResolving = False
            If btnWatchOnline IsNot Nothing AndAlso Not btnWatchOnline.IsDisposed Then btnWatchOnline.Enabled = True
            If btnAgregar IsNot Nothing AndAlso Not btnAgregar.IsDisposed Then btnAgregar.Enabled = True
        End Try
    End Sub



    Private t As ToolTip
    Private Function MsgVerOnline() As String
        Return Language.GetText("Watch Online Note")
    End Function
    Private Function MsgPasswordZip() As String
        Return Language.GetText("MsgPasswordZip")
    End Function

    Private Sub LinkLabel1_MouseHover(sender As Object, e As System.EventArgs) Handles LinkLabel1.MouseHover
        If t Is Nothing Then t = New ToolTip
        ThemeManager.ApplyThemeToToolTip(t)
        t.SetToolTip(LinkLabel1, MsgVerOnline)
    End Sub

    Private Sub LinkLabel1_MouseLeave(sender As Object, e As System.EventArgs) Handles LinkLabel1.MouseLeave
        If t IsNot Nothing Then t.Hide(LinkLabel1)
    End Sub

    Private Sub LinkLabel1_Click(sender As Object, e As System.EventArgs) Handles LinkLabel1.Click
        WorkspacePrompt.Ask(Me, MsgVerOnline, Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub


    Private Sub chkUnZip_CheckedChanged(sender As Object, e As EventArgs) Handles chkUnZip.CheckedChanged
        txtPassword.Enabled = chkUnZip.Checked
        ' Labels are not interactive; use themed muted text instead of native disabled ink.
        UiStyles.SetRole(lblPassword, If(chkUnZip.Checked, UiStyles.Role.BodyText, UiStyles.Role.Muted))
    End Sub

    Private Sub LinkLabel2_MouseHover(sender As Object, e As System.EventArgs) Handles LinkLabel2.MouseHover
        If t Is Nothing Then t = New ToolTip
        ThemeManager.ApplyThemeToToolTip(t)
        t.SetToolTip(LinkLabel2, MsgPasswordZip)
    End Sub

    Private Sub LinkLabel2_MouseLeave(sender As Object, e As System.EventArgs) Handles LinkLabel2.MouseLeave
        If t IsNot Nothing Then t.Hide(LinkLabel2)
    End Sub

    Private Sub LinkLabel2_Click(sender As Object, e As System.EventArgs) Handles LinkLabel2.Click
        WorkspacePrompt.Ask(Me, MsgPasswordZip, Language.GetText("Note"), MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

 
    Private Sub linkStegano_LinkClicked(sender As Object, e As LinkLabelLinkClickedEventArgs) Handles linkStegano.LinkClicked
        OpenSteganoLoadOnExit = True
        Me.Close()
    End Sub

    ' Tell the Main form to open de stegano form
    Public OpenSteganoLoadOnExit As Boolean = False
End Class
