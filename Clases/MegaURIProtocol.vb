Imports Microsoft.Win32
Imports System.Security.Principal
Imports System.IO

Public Class MegaURIProtocol

    ' http://www.openwinforms.com/run_exe_from_javascript.html


    Public Const UrlProtocol As String = "mega"

    ' F5:本应用的协议注册只读写 HKCU\Software\Classes\mega。合并视图(HKCR)里若存在
    ' HKLM 旧项,Windows 已按用户级优先,读时只能看到 HKCU 覆盖项;把 HKCR 也纳入
    ' 判定/删除会让应用去碰自己没写过的 HKLM 键,甚至在注册值恰好指向当前 exe 时
    ' 删掉别人的协议树。所以注销只删 HKCU,而已注册判断只看 HKCU 的确切值。
    Private Const CurrentUserProtocolPath As String = "Software\Classes\" & UrlProtocol

    Private Shared Function ExpectedCommand() As String
        Return """" & Application.ExecutablePath & """ %1"
    End Function

    Private Shared Function ReadCommand(root As RegistryKey, subKeyPath As String) As String
        If root Is Nothing Then Return Nothing
        Using commandKey As RegistryKey = root.OpenSubKey(subKeyPath, False)
            If commandKey Is Nothing Then Return Nothing
            Dim value As Object = commandKey.GetValue("")
            Return If(value Is Nothing, Nothing, CStr(value))
        End Using
    End Function

    ''' <summary>当前 HKCU 注册是否已经指向当前 exe(纯字符串比对,便于单测)。</summary>
    Friend Shared Function CommandMatchesCurrentExe(command As String) As Boolean
        Return command IsNot Nothing AndAlso
               String.Equals(command.Trim(), ExpectedCommand(), StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>
    ''' F5:只读判断当前用户的 mega:// 注册是否指向正在运行的可执行文件。
    ''' 启动流程与设置页都用它决定是否需要询问/显示勾选,绝不写注册表。
    ''' </summary>
    Public Shared Function IsRegisteredForCurrentExe() As Boolean
        Try
            Return CommandMatchesCurrentExe(ReadCommand(Registry.CurrentUser, CurrentUserProtocolPath & "\shell\open\command"))
        Catch ex As Exception
            Log.WriteDebug("Could not read the mega:// protocol registration: " & Log.SafeException(ex))
            Return False
        End Try
    End Function

    ''' <summary>
    ''' F5:注册表是"是否已注册"的唯一真值;NoMostrarAvisoURI 只表示"不要再问"。
    ''' 设置页保存后按结果回算:已注册(或用户在设置里勾着且注册已落地)→ 不再询问;
    ''' 未注册且未勾选 → 不再询问(等价于启动弹窗选"不再提示");未注册但勾选且注册
    ''' 失败 → 仍要问(用户已明确表达要注册,失败不该被写成永久沉默,下次启动会再问)。
    ''' </summary>
    Friend Shared Function ResolveNoMostrarAfterSave(registeredNow As Boolean, checkboxChecked As Boolean) As Boolean
        Return registeredNow OrElse Not checkboxChecked
    End Function

    ''' <summary>
    ''' F5:仅删除本应用写入的 HKCU 注册。命令值不指向当前 exe 时(别的副本/别的程序
    ''' 留下的注册)不动;不碰 HKCR/HKLM,避免删掉不属于本应用的协议树。
    ''' </summary>
    Public Shared Function UnregisterUrlProtocol() As Exception
        Try
            Dim currentUserCommand As String = ReadCommand(Registry.CurrentUser, CurrentUserProtocolPath & "\shell\open\command")
            If CommandMatchesCurrentExe(currentUserCommand) Then
                Registry.CurrentUser.DeleteSubKeyTree(CurrentUserProtocolPath, False)
                Log.WriteInfo("MEGA URI protocol removed from registry (HKCU\Software\Classes).")
            End If
            Return Nothing
        Catch ex As UnauthorizedAccessException
            Log.WriteError("SECURITY ERROR: could not remove the MEGA URI protocol from the registry. Error: " & Log.SafeException(ex))
            Return ex
        Catch ex As Security.SecurityException
            Log.WriteError("SECURITY ERROR: could not remove the MEGA URI protocol from the registry. Error: " & Log.SafeException(ex))
            Return ex
        Catch ex As Exception
            Log.WriteError("Error accessing the registry for removing the MEGA URI protocol. Error: " & Log.SafeException(ex))
            Return ex
        End Try
    End Function

    Public Shared Function RegisterUrlProtocol() As Exception
        Dim rootKey As RegistryKey = Nothing
        Dim rKey As RegistryKey = Nothing
        Try
            ' P1-1:写 HKCU\Software\Classes 而不是 HKCR。HKCR 的写入落到 HKLM 需要
            ' 提权,而 manifest 是 asInvoker——标准用户(以及 -silent 开机自启)下必然抛
            ' UnauthorizedAccessException,导致每次启动弹框、静默模式更会以无属主模态框
            ' 阻塞 Main_Load。HKCU 每用户注册无需提权,且优先级高于 HKLM 旧项,
            ' 便携版挪位置后也不再需要管理员重注册。
            rootKey = Registry.CurrentUser.CreateSubKey("Software\Classes")
            rKey = rootKey.OpenSubKey(UrlProtocol, False)

            If rKey Is Nothing Then
                rKey = rootKey.CreateSubKey(UrlProtocol)
                rKey.SetValue("", "URL: mega Protocol")
                rKey.SetValue("URL Protocol", "")

                If rKey IsNot Nothing Then rKey.Close()

                rKey = rootKey.CreateSubKey(UrlProtocol & "\shell\open\command")
                rKey.SetValue("", ExpectedCommand())
                Log.WriteInfo("MEGA URI protocol added to registry (HKCU\Software\Classes).")
            Else
                rKey.Close()
                Dim val As String = ExpectedCommand()

                Dim subKey As RegistryKey = rootKey.OpenSubKey(UrlProtocol & "\shell\open\command", False)
                If subKey Is Nothing Then
                    subKey = rootKey.CreateSubKey(UrlProtocol & "\shell\open\command")
                End If
                If subKey Is Nothing OrElse subKey.GetValue("") Is Nothing OrElse CStr(subKey.GetValue("")) <> val Then
                    If subKey IsNot Nothing Then subKey.Close()
                    subKey = rootKey.OpenSubKey(UrlProtocol & "\shell\open\command", True)
                    If subKey IsNot Nothing Then subKey.SetValue("", val)
                End If
                If subKey IsNot Nothing Then subKey.Close()
            End If
            Return Nothing
        Catch ex As UnauthorizedAccessException
            Log.WriteError("SECURITY ERROR: could not write HKCU\Software\Classes for the MEGA URI protocol. Check group policy / registry restrictions. Error: " & Log.SafeException(ex))
            Return ex

        Catch ex As Security.SecurityException
            Log.WriteError("SECURITY ERROR: could not write HKCU\Software\Classes for the MEGA URI protocol. Check group policy / registry restrictions. Error: " & Log.SafeException(ex))
            Return ex

        Catch ex As Exception
            Log.WriteError("Error accessing the registry for registering MEGA URI protocol. Error: " & ex.ToString)
            Return ex

        Finally
            If rKey IsNot Nothing Then rKey.Close()
            If rootKey IsNot Nothing Then rootKey.Close()
        End Try
    End Function

End Class
