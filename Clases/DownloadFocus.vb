''' <summary>
''' A temporary admission rule for the existing scheduler. Never writes to the
''' persisted individual pause/force flags. A newly added file also waits its turn.
''' </summary>
Public NotInheritable Class DownloadFocus
    Private ReadOnly packages As New HashSet(Of Paquete)()
    Private ReadOnly targets As HashSet(Of Fichero)
    Public ReadOnly Property Title As String

    Public Sub New(name As String, files As IEnumerable(Of Fichero))
        Title = name
        targets = New HashSet(Of Fichero)(files.Where(Function(file) IsCandidate(file)))
    End Sub

    Public Shared Function IsCandidate(file As Fichero) As Boolean
        If file Is Nothing OrElse file.PausaIndividual Then Return False
        Select Case file.DescargaEstado()
            Case Estado.EnCola, Estado.Pausado, Estado.Descargando, Estado.CreandoLocal, Estado.Verificando
                Return True
            Case Else
                Return False
        End Select
    End Function

    Public Sub TrackPackages(queue As IEnumerable(Of KeyValuePair(Of Paquete, List(Of Fichero))))
        For Each pair In queue
            If pair.Value.Any(Function(file) Includes(file)) Then packages.Add(pair.Key)
        Next
    End Sub

    Public Function Includes(package As Paquete) As Boolean
        Return packages.Contains(package)
    End Function

    Public Function Includes(file As Fichero) As Boolean
        Return targets.Contains(file)
    End Function

    Public Function CanContinue(queue As IEnumerable(Of KeyValuePair(Of Paquete, List(Of Fichero))),
                                backendReady As Func(Of Fichero, Boolean)) As Boolean
        ' Removed, failed, individually paused or unavailable targets must not
        ' indefinitely starve other accounts. A running transfer may finish.
        For Each package In queue
            For Each file In package.Value
                If Not Includes(file) OrElse Not IsCandidate(file) Then Continue For
                If file.DescargaEstado() = Estado.Descargando OrElse file.DescargaEstado() = Estado.CreandoLocal OrElse
                   (file.DescargaProcesada AndAlso backendReady(file)) Then Return True
            Next
        Next
        Return False
    End Function
End Class
