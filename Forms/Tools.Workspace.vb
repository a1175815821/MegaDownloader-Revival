Option Explicit On
Imports W = System.Windows
Imports WC = System.Windows.Controls

Friend Enum SettingsDestination
    General
    Streaming
    Subscriptions
    ElcAccounts
End Enum

Partial Friend NotInheritable Class WorkspaceDialog
    Public Sub CloseAction(Optional caption As String = Nothing, Optional primary As Boolean = False)
        EscapeCommand = Sub() Owner.Close()
        FooterButton(If(caption, Language.GetText("Close")), EscapeCommand, primary, "ClosePage")
    End Sub

    Public Function FooterBound(source As Button, command As Action, Optional primary As Boolean = False) As WC.Button
        Ui.Display("Footer", True)
        Dim button = BoundButton(source, command, If(primary, "Primary", "Outline"))
        button.Margin = New W.Thickness(8, 0, 0, 0)
        button.MinHeight = 35
        button.MaxWidth = 228
        Actions.Children.Add(button)
        Return button
    End Function

    Public Function Lines(source As TextBoxBase, title As String, Optional readOnlyText As Boolean = False) As WC.TextBox
        Dim box = Entry(source, linesHeight:=100)
        box.Height = Double.NaN
        box.IsReadOnly = readOnlyText OrElse source.ReadOnly
        If box.IsReadOnly Then box.IsUndoEnabled = False
        W.Automation.AutomationProperties.SetName(box, title)
        Return box
    End Function

    Public Sub HeadingBand(caption As String, Optional gap As Integer = 0)
        Dim title = Note(caption, False)
        title.FontSize = 15
        title.FontWeight = W.FontWeights.SemiBold
        title.Margin = New W.Thickness(1, gap, 0, 8)
        AddBand(title)
    End Sub

    Public Sub HelpAction(command As Action)
        Head.Children.Add(ActionButton(WorkspaceMenu.Title(Language.GetText("&Help")), command, "Outline", name:="PageHelp"))
    End Sub
End Class

Partial Public Class Credits
    Implements IWorkspacePage

    Private Sub BuildAbout(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Info", 720, 555)
        Dim link = p.ActionButton(lblTitle.Text, Sub() lblTitle_LinkClicked(lblTitle, Nothing), "", name:="ProjectSite")
        link.HorizontalAlignment = W.HorizontalAlignment.Left
        link.FontWeight = W.FontWeights.SemiBold
        link.FontSize = 22
        link.SetResourceReference(WC.Button.ForegroundProperty, "Accent")
        link.Padding = New W.Thickness(0)
        p.Stack.Children.Add(p.Card(Nothing, link, p.Note(lblAutor.Text, False), p.Note(lblEmail.Text)))
        p.Stack.Children.Add(p.Card(lblGraciasA.Text.TrimEnd(":"c), p.Note(lblListaColaboradores.Text.TrimEnd().Replace("* ", "•   "), False), p.Note(Label1.Text)))
        p.Stack.Children.Add(p.Note(Label2.Text))
        p.CloseAction(Button1.Text, True)
    End Sub
End Class

Partial Public Class PantallaMsg
    Implements IWorkspacePage

    Private Sub BuildInformation(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure(If(MostrarCodificarEnlaces, "Link", "Info"), 780, 465)
        p.AddBand(p.Lines(txtDatos, Text, True), 1)
        If MostrarCodificarEnlaces Then
            Dim actions = p.Trailing(p.Toggle(chkCodificarEnlaces), p.ActionButton(lklGenerarELC.Text,
                Sub() lklGenerarELC_Click(lklGenerarELC, EventArgs.Empty), "Outline", name:="OpenELC"))
            actions.Margin = New W.Thickness(0, 10, 0, 0)
            p.AddBand(actions)
        End If
        p.CloseAction(Button1.Text, True)
    End Sub
End Class

Partial Public Class Descompresor
    Implements IWorkspacePage
    Private extractMeter As WC.ProgressBar

    Private Sub BuildExtractor(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Archives", 760, 565, 490, 405)
        extractMeter = p.Identify(New WC.ProgressBar With {.Height = 6, .Minimum = 0, .Maximum = 1}, "ExtractProgress")
        p.AddBand(p.Card(gbEstado.Text, ExtractionLine(p, Label2, lblFichero), ExtractionLine(p, Label4, lblActual),
            ExtractionLine(p, Label6, lblTamano), extractMeter))
        p.HeadingBand(GroupBox2.Text)
        p.AddBand(p.Lines(txtCola, GroupBox2.Text, True), 1)
        p.Notice(Label1.Text.Replace(vbCrLf, " ").Trim())
        p.CloseAction()
    End Sub

    Private Shared Function ExtractionLine(p As WorkspaceDialog, title As Label, source As Label) As WC.Grid
        Dim content = p.BoundNote(source, small:=False)
        content.TextWrapping = W.TextWrapping.NoWrap
        content.TextTrimming = W.TextTrimming.CharacterEllipsis
        AddHandler source.TextChanged, Sub() content.ToolTip = source.Text
        Return p.Pair(p.Note(title.Text.TrimEnd(":"c)), content, 0.18)
    End Function
End Class

Partial Public Class EncodeLinksForm
    Implements IWorkspacePage

    Private Sub BuildEncoder(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Link", 790, 590, 515, 395)
        p.HeadingBand(GroupBox1.Text)
        p.AddBand(p.Lines(txtOriginalLinks, GroupBox1.Text), 1)
        p.HeadingBand(GroupBox2.Text, 15)
        p.AddBand(p.Lines(txtEncodedLinks, GroupBox2.Text, True), 1)
        p.Notice(lblExplanation.Text)
        p.CloseAction(Button1.Text, True)
    End Sub
End Class

Partial Public Class StreamingForm
    Implements IWorkspacePage

    Private Sub BuildStreaming(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Video", 765, 470, 505, 360)
        p.HelpAction(AddressOf HelpButtonPressed)
        p.CloseAction(btnCerrar.Text)
        Dim launch = p.FooterBound(btnLanzarVLC, Sub() btnLanzarVLC_Click(btnLanzarVLC, EventArgs.Empty), True)
        Dim settings = p.ActionButton(Language.GetText("Configuration"),
            Sub()
                MainForm.OpenSettingsAt(Me, SettingsDestination.Streaming)
                Config = MainForm.Config
                txtUrlMEGA.Enabled = Config.ServidorStreamingActivo
                txtUrlStreaming.Enabled = txtUrlMEGA.Enabled
                txtUrlMEGA_TextChanged(txtUrlMEGA, EventArgs.Empty)
                lblInfo.Text = Language.GetText(If(txtUrlMEGA.Enabled, "Streaming Info", "Streaming server not activated"))
                launch.IsEnabled = txtUrlMEGA.Enabled
            End Sub, "Outline", "Gear", "StreamingSettings")
        launch.IsEnabled = txtUrlMEGA.Enabled
        p.Stack.Children.Add(p.Card(Nothing, p.Trailing(p.BoundNote(lblInfo, small:=False), settings)))
        Dim output = p.Entry(txtUrlStreaming)
        output.IsReadOnly = True
        p.Stack.Children.Add(p.Card(Nothing, p.Note(Label1.Text.TrimEnd(":"c)), p.Entry(txtUrlMEGA), p.Note(Label2.Text.TrimEnd(":"c)), output))
    End Sub
End Class

Partial Public Class ELCForm
    Implements IWorkspacePage

    Private Sub BuildContainer(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Box", 836, 690, 580, 465)
        Dim account = p.Choice(comboELCAccounts)
        Dim settings = p.ActionButton(Language.GetText("ELC Accounts"),
            Sub()
                MainForm.OpenSettingsAt(Me, SettingsDestination.ElcAccounts)
                LoadAccounts()
                RefreshAccountHint(p)
            End Sub, "Outline", "Gear", "ContainerSettings")
        p.Head.Children.Add(settings)
        p.AddBand(p.Trailing(account, p.Toggle(chkMultipleELCs)))
        p.HeadingBand(gbMEGAUrl.Text, 13)
        p.AddBand(p.Lines(txtMegaURLs, gbMEGAUrl.Text), 1)
        p.HeadingBand(gbELCLink.Text, 14)
        p.AddBand(p.Lines(txtELCUrl, gbELCLink.Text, True), 0.8)
        Dim browse = p.BoundButton(btnExaminar, Sub() btnExaminar_Click(btnExaminar, EventArgs.Empty))
        Dim save = p.BoundButton(btnSaveFile, Sub() btnSaveFile_Click(btnSaveFile, EventArgs.Empty))
        Dim output = p.Trailing(p.Trailing(p.Entry(txtExaminar), browse), save)
        output.Margin = New W.Thickness(0, 12, 0, 0)
        p.AddBand(output)
        p.CloseAction(btnCerrar.Text)
        p.FooterBound(btnCrearELC, Sub() btnCrearELC_Click(btnCrearELC, EventArgs.Empty), True)
        AddHandler txtELCUrl.TextChanged, Sub() RefreshAccountHint(p)
        RefreshAccountHint(p)
    End Sub

    Private Sub RefreshAccountHint(p As WorkspaceDialog)
        Dim missing = comboELCAccounts.Items.Count = 0
        btnCrearELC.Enabled = Not missing AndAlso Not BackgroundWorkerBusy
        p.Notice(If(missing, Language.GetText("No ELC accounts configured. Go to Configuration in order to add an ELC account"),
                    If(txtELCUrl.TextLength > 0, lblExplanation2.Text, lblExplanation.Text)), missing)
    End Sub
End Class

Partial Public NotInheritable Class MegaProtocolPromptForm
    Implements IWorkspacePage

    Private Sub BuildProtocol(p As WorkspaceDialog) Implements IWorkspacePage.Build
        p.Configure("Link", 574, 290, 440, 256)
        p.Stack.Children.Add(p.Card(Nothing, p.Note(Language.GetText("MegaProtocol_PromptText"), False)))
        p.EscapeCommand = Sub() Finish(PromptChoice.Skip)
        p.FooterButton(Language.GetText("MegaProtocol_DontAskAgain"), Sub() Finish(PromptChoice.NeverAsk), name:="Never")
        p.FooterButton(Language.GetText("MegaProtocol_No"), p.EscapeCommand, name:="Skip")
        p.FooterButton(Language.GetText("MegaProtocol_Yes"), Sub() Finish(PromptChoice.Register), True, "Register")
    End Sub
End Class
