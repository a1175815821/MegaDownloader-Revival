Partial Public Class Main
    Private activeFocus As DownloadFocus

    Private ReadOnly Property CurrentFocus As DownloadFocus
        Get
            Return Threading.Volatile.Read(activeFocus)
        End Get
    End Property

    Private Shared Function BackendReadyForTransfer(file As Fichero, quotaHold As Boolean) As Boolean
        If Not file.UsesMegaAccount Then Return Not quotaHold
        Return file.HasRecordedMegaAccountOutput OrElse
            (Not file.IsMegaAccountConnecting AndAlso Not file.IsWaitingForFixedAccount AndAlso Not CloudQuotaBlocks(file))
    End Function

    Private Function BeginFocus(item As IDescarga) As String
        If item Is Nothing OrElse EstadoAplicacion <> TipoEstadoAplicacion.Descargando Then Return Language.GetText("Studio_FocusStart")
        Dim package = TryCast(item, Paquete)
        Dim files = If(package Is Nothing, New List(Of Fichero) From {DirectCast(item, Fichero)}, package.SnapshotFicheros())
        Return FocusFiles(WorkspaceUi.DisplayName(item.DescargaNombre()), files)
    End Function

    Private Function FocusFiles(title As String, files As IEnumerable(Of Fichero)) As String
        Dim blocked = ScheduleStartBlockReason()
        If blocked IsNot Nothing Then Return blocked
        If EstadoAplicacion <> TipoEstadoAplicacion.Descargando Then Return Language.GetText("Studio_FocusStart")
        Dim rule As New DownloadFocus(title, files)
        Dim quotaHold = MegaQuotaManager.IsQuarantined()
        Dim snapshot = BuildQueueSnapshot()
        rule.TrackPackages(snapshot)
        If Not rule.CanContinue(snapshot, Function(file) BackendReadyForTransfer(file, quotaHold)) Then Return Language.GetText("Studio_FocusUnavailable")
        SyncLock scheduleActionLock
            If EstadoAplicacion <> TipoEstadoAplicacion.Descargando Then Return Language.GetText("Studio_FocusStart")
            Threading.Interlocked.Exchange(activeFocus, rule)
        End SyncLock
        Return ""
    End Function

    Private Sub EndFocus()
        Threading.Interlocked.Exchange(activeFocus, Nothing)
    End Sub
End Class
