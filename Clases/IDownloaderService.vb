''' <summary>
''' Web 远程控制对外契约。P0-3：把原来 Web 层对 Main 窗体的直接依赖
'''（Public Downloader As Main）收敛到这 9 个 ControlRemoto* 方法 + 1 个枚举。
''' 实现仍留在 Main 里，行为不变；Web/HttpModule 层只依赖本接口，不再引用 Main 类型。
''' 注意：Main.TipoEstadoAplicacion（Friend，定义在 Main.vb:215）保留作内部状态，
''' 其成员顺序与 DownloaderEstado 保持一致，可用 CType 直接映射。
''' </summary>
Public Enum DownloaderEstado
    Descargando = 0
    Pausa = 1
    Parado = 2
End Enum

Public Interface IDownloaderService
    Function ControlRemotoObtenerVelocidad() As Decimal?
    Function ControlRemotoObtenerDescargasActivas() As Integer?
    Function ControlRemotoObtenerDescargasCompletadas() As Integer?
    Function ControlRemotoObtenerDescargasErroneas() As Integer?
    Function ControlRemotoObtenerDescargasEnCola() As Integer?
    Function ControlRemotoObtenerEstado() As DownloaderEstado
    ' Empty on success; otherwise the user-facing reason the queue could not start.
    Function ControlRemotoDescargar() As String
    Sub ControlRemotoParar()
    Function ControlRemotoAgregarLinks(ByVal Links As String, ByVal NombrePaquete As String, ByVal CrearDirectorio As Boolean) As String

    ' Web 远控 2.0: 队列快照与单任务动作。
    ' ControlRemotoObtenerCola 返回 JSON 文本 {"ok":true,...,"paquetes":[...]};
    ' 每个任务带一个会话内稳定的 id(RuntimeHelpers 身份哈希),动作接口用它定位。
    ' ControlRemotoAccionCola 的 Accion 取 "pausar" / "reanudar" / "reintentar" / "eliminar";
    ' 成功返回空串,失败返回用户可读的原因(找不到任务、无事可做、计划拦截等)。
    Function ControlRemotoObtenerCola() As String
    Function ControlRemotoAccionCola(ByVal Id As String, ByVal Accion As String) As String

    ' Web 远控 2.0: 远程调整全局限速(KB/s, 0 = 不限速)。
    ' 立即生效并写入内存配置,由主窗体的周期存盘落盘;成功返回空串,失败返回原因。
    Function ControlRemotoFijarLimite(ByVal KBs As Integer) As String

    ' Web 远控 2.0: 配额失败处置(清配额熔断 + 唤醒配额失败项),与桌面「立即重试」同语义。
    Function ControlRemotoReintentarCuota() As String

    ' Web 远控 2.0: 加链预览(只解析/展开,不创建包或文件)。
    ' 返回 JSON: {"ok":true,"total":N,"folders":[...],"files":[...],"invalid":[行号...]}
    ' 或 {"ok":false,"error":"..."}。
    Function ControlRemotoPrevisualizarLinks(ByVal Links As String) As String
End Interface
