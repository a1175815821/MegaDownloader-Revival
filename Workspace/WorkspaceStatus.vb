Option Explicit On
Imports System.Windows.Forms.Integration
Imports W = System.Windows
Imports WC = System.Windows.Controls

''' <summary>Borderless status windows keep their original lifetime and timers.</summary>
Friend NotInheritable Class WorkspaceStatus
    Private ReadOnly view As WorkspaceUi
    Private ReadOnly window As Form
    Private ReadOnly toast As Boolean
    Private ReadOnly host As ElementHost

    Private Sub New(owner As Form, config As ConfiguracionUI, notification As Boolean)
        window = owner
        toast = notification
        view = New WorkspaceUi("Status", config)
        host = New ElementHost With {.Dock = DockStyle.Fill, .Name = "WorkspaceStatus", .Child = view.Root}
        view.Display("Busy", Not toast)
        view.Display("Dismiss", toast)
        view.Display("StatusTitle", Not toast)
        view.Label("StatusTitle", InternalConfiguration.ObtenerNombreApp & InternalConfiguration.ObtenerValueFromInternalConfig("VERSION_MEGADOWNLOADER"))
        view.Find(Of WC.ProgressBar)("Busy").IsEnabled = W.SystemParameters.ClientAreaAnimation
        If toast Then
            view.Click("Dismiss", AddressOf window.Close)
            AddHandler view.Root.MouseLeftButtonUp, Sub() window.Close()
        Else
            view.Find(Of WC.TextBlock)("StatusText").Foreground = view.Brush("Muted")
        End If
    End Sub

    Public Shared Function Attach(window As Form, config As ConfiguracionUI, text As String, Optional notification As Boolean = False) As WorkspaceStatus
        If config Is Nothing Then Return Nothing
        Try
            Dim surface As New WorkspaceStatus(window, config, notification)
            window.SuspendLayout()
            Try
                window.AutoSize = False
                window.FormBorderStyle = FormBorderStyle.None
                window.MinimumSize = Size.Empty
                window.MaximumSize = Size.Empty
                window.Padding = Padding.Empty
                window.Icon = My.Resources.Resources.icono
                For Each original As Control In window.Controls
                    original.Visible = False
                Next
                window.Controls.Add(surface.host)
                surface.host.BringToFront()
                surface.Update(text, config)
            Finally
                window.ResumeLayout(True)
            End Try
            Return surface
        Catch ex As Exception
            Log.WriteWarning("Could not initialize status window: " & Log.SafeException(ex))
            Return Nothing
        End Try
    End Function

    Public Sub Update(text As String, config As ConfiguracionUI)
        If config IsNot Nothing Then view.SyncTheme(config)
        view.Label("StatusText", text)
        Dim width = If(toast, 402, 372)
        view.Root.Measure(New W.Size(width, Double.PositiveInfinity))
        Dim scale = Math.Max(1.0, window.DeviceDpi / 96.0)
        window.ClientSize = New Size(CInt(width * scale), CInt(Math.Ceiling(view.Root.DesiredSize.Height * scale)))
    End Sub
End Class
