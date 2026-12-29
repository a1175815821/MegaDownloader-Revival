# Issue #9：Bitdefender 启动告警排查

> 后续状态：已按用户授权实施双构建与加载调整。下文是最初审查快照；其中旧产物版本和代码行号对应当时基线。当前实现与验收记录见文末及[双构建打包说明](../guides/RELEASE-PACKAGING.zh-CN.md)。是否消除 Bitdefender 告警仍需实际复测。

核对日期：2026-12-29。代码基线：本地 HEAD `2cbf571`。本次只审查、核对产物，不修改运行代码，不关闭防护、不添加排除项、不上传样本。

## 结论

2.7.0 保留了 2.6.9 的 `mega://` 按需注册修复，能移除一个候选触发行为；目前没有足够证据认定 issue #9 已解决。压缩内嵌依赖、内存加载、按需释放原生模块和未签名发布仍存在。最值得优先验证的工程方向是提供采用常规 DLL 加载的独立文件夹便携包，并用原报告环境复测，配合向 Bitdefender 提交疑似误报。

截至核对时，GitHub 公开最新 Release 为 `v2.6.9`，发布时间 `2026-12-24T11:10:55Z`。本地 2.7.0 是未发布构建，`docs/CHANGELOG.md:138` 也如此标记。

## 已确认的 issue 证据

- 原报告是 2.6.8 / Windows 10。2026-12-21 用户澄清使用下载的 ZIP / EXE，表单中的 Built from source 是误选。
- 用户报告 Bitdefender Antivirus Free `27.0.67.381`，检测名 `SuspiciousBehavior.DF4772366C906386`，一打开 EXE 就触发。
- 用户五张图片分别显示处置 EXE、DownloadList.xml、Configuration.xml、日志和注册表记录，文字是按用户请求删除；它们没有展示完整的首次行为触发链。
- 注册表图片的路径是 `HKEY_USERS\<SID>\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store\<exe path>`。**图片并不是 `HKCU\Software\Classes\mega`，不能拿它证明是协议注册引发检测。** 审查的应用源码也没有出现 AppCompatFlags / Compatibility Assistant 路径。
- 截至核对时，用户没有贴出 2.7.0 的复测结果，也没有确认原告警样本的 SHA-256。

检测名和启动时机支持优先排查行为检测，但现有通知截图的功能栏显示防毒；不能仅凭名称断言具体是 Advanced Threat Defense 的哪条规则。配置、日志和注册表都被处置，也不能说明这些文本文件或注册表记录本身含恶意程序。需要厂商详细事件或受控复现才能归因。

早期维护者回复中的 VirusTotal 0/51 和沙箱结果是其当时报告的扫描结果，本次没有独立重扫。它们不能证明用户本机的行为检测已放行，也不能独立证明所有版本或产物的安全性。

## 代码证据

| 行为 | 位置 | 对本问题的意义 |
| --- | --- | --- |
| 2.6.8 启动直接注册协议 | `git show v2.6.8:Forms/Main.vb` 第 376 行 | 无条件调用 RegisterUrlProtocol；候选触发点之一 |
| 当前启动按选择注册 | `Forms/Main.vb:385`、`:540` | 当前只有用户选择 Register 才写协议；该修复从 2.6.9 已有 |
| DLL 压缩内嵌 | `MegaDownloader.vbproj:609` | PackEmbeddedDlls 仍把托管依赖和原生模块压缩为资源 |
| 解压资源 | `Clases/ResourceHelper.vb:14` | OpenBundledDll 返回 GZipStream |
| 从字节数组加载程序集 | `ApplicationEvents.vb:38`、`:85` | 启动注册 AssemblyResolve，解析时 Assembly.Load(byte[])；并非本次发现使用 Costura/Fody |
| 原生模块优先内嵌资源 | `Clases/MegaAccountService.vb:948` | 有资源时优先释放它，只有没有内嵌资源才尝试旁置 DLL |
| 释放后动态加载 | `Clases/MegaAccountService.vb:971`、`:1007` | 释放到 LocalAppData/native/版本目录，再调用 LoadLibraryExW |
| 启动恢复账号 | `Forms/Main.vb:503`、`Clases/MegaAccountService.vb:194` | 没有账号存储时提前返回；有存储时会调用 Availability，不能把原生释放笼统归因于每次首次启动 |
| 7zr 按解压需求释放 | `Clases/DescompresorController.vb:913`、`:1110` | 应在恢复解压或执行解压场景单独验证，不能只凭启动报毒认定为主因 |
| ZIP 打包同一个 EXE | `Tests/Stage-ReleaseAssets.ps1:22` | 便携 ZIP 仅打包 EXE、config、许可证，未提供独立的普通 DLL 加载构建 |
| 登录启动项仍可能写入 | `Forms/Main.vb:368`、`Clases/Configuracion.vb:945` | 只在已有 IniciarConWindows 配置开启时启动调用，SetValue 尚未比较是否变化 |
| CI 无 Authenticode 签名步骤 | `.github/workflows/build.yml:50` | 构建、打包、上传；SHA256SUMS 不是发布者签名 |

上述打包和加载行为均可能服务正常功能，不能仅凭这些 API 判定恶意或判定一定触发 Bitdefender。

## 本地产物核对：复测前先避免混用旧包

通过解析 EXE 自身的 PE VERSIONINFO 资源及证书目录、读取 ZIP 条目，得到：

| 文件 | 文件版本 | SHA-256 |
| --- | --- | --- |
| `bin/Release/MegaDownloader.exe` | 2.7.0.0 | `8208a7de6b23d232eb6e5fd9bfb079ca12de68690e25aa1bc2a9b25973c9d714` |
| `artifacts/MegaDownloader.exe` | 2.6.9.0 | `12606541c74f307d1df66a71d4b97a77803c0576b30e0221dc09e5906bd00de8` |
| `artifacts/MegaDownloader-Revival-win-x86.zip` 内 EXE | 2.6.9.0 | 与上行完全一致，已逐字节比较 |

两个 EXE 的 PE Authenticode 证书表均为空。ZIP 中只有 `MegaDownloader.exe`、`MegaDownloader.exe.config`、`MEGA-SDK-LICENSE.txt`。以上是本地文件，不能把它们的哈希当作 GitHub 官方 2.6.9 Release 哈希。此次没有重新构建或重新打包，文件不会因审查被替换。

## 建议修改顺序

1. **优先增加真正的文件夹便携构建。**
   - `MegaDownloader.vbproj`：新增明确的构建属性来控制 PackEmbeddedDlls；文件夹构建使用常规复制的托管 DLL、native/x64 模块和必要工具。
   - `ApplicationEvents.vb`：文件夹构建使用 CLR 的常规依赖解析，无需挂载字节数组加载器；单文件构建可保留现有兼容路径。
   - `Clases/MegaAccountService.vb`：文件夹构建从明确的应用目录加载原生模块及运行库；只把有完整性校验的内嵌释放用于单文件模式。仅将 DLL 复制到当前 ZIP 并不足够，因为现有原生加载器仍优先使用内嵌资源。
   - `Clases/DescompresorController.vb`：文件夹包可附带官方来源的 7zr，优先使用明确路径，保留系统 7-Zip 选项；同步维护来源、许可证和完整性校验。
   - `Tests/Stage-ReleaseAssets.ps1` 与 `.github/workflows/build.yml`：独立构建、验证和发布两种产物；不再把同一 EXE 的重新压缩称为另一种加载方案。对文件夹构建检查缺失依赖并实际验证账号和解压功能。
2. **补齐发布签名和厂商误报复核。**
   - 在发布流水线使用有效的 Authenticode 发布者签名和时间戳，检查签名结果后才制作 ZIP、计算最终哈希。
   - 原生桥接模块也纳入发布来源核验；保留第三方文件原有签名和许可证。
   - 将能重现的正式构建哈希、检测名、Bitdefender 产品/引擎信息和触发步骤提交厂商复核。签名和结构调整都不能承诺消除误报。
3. **收紧额外启动副作用。**
   - 保留协议显式授权，不恢复启动静默注册。
   - `Configuracion.RegisterInStartup` 先读旧值，只有用户更改设置或既有自启路径需要更新时才写；无变化不重复写。
   - 账号缓存存在不等于需要启动原生模块：LoadSavedAccounts 可先读取会话元数据，有需要恢复的非空会话时再初始化 SDK；账号页面的纯状态显示也避免触发加载。

## 验收条件

使用隔离测试系统或用户环境，记录 Windows、Bitdefender 产品、引擎/病毒库版本和每个样本 SHA-256；不以添加白名单后的启动成功作为通过。先重新打包并核对版本，避免上述旧 artifacts 混入测试。

在相同防护配置和测试起点下，分别复测 2.6.8、当前 2.7.0 单文件、拟新增的文件夹构建：首次启动且跳过协议；显式注册协议；存在和不存在账号存储；账号登录/恢复；匿名下载；7z 解压；开启和关闭原有开机自启。发生告警时记录被检测对象、最早事件、模块和具体检测名。

验收应同时满足原报告场景不再触发、相关下载/账号/解压功能正常，并有可追溯的样本哈希和厂商或用户复测记录。本次没有具备相同 Bitdefender 环境的动态复现，因此结论是“未证实解决，存在需要验证和调整的发布加载路径”，不是“确认必报”或“确认无毒”。

## 外部来源

- [Issue #9 及全部评论](https://github.com/a1175815821/MegaDownloader-Revival/issues/9)
- [用户检测名与版本说明](https://github.com/a1175815821/MegaDownloader-Revival/issues/9#issuecomment-7914823682)
- [用户五张处置截图](https://github.com/a1175815821/MegaDownloader-Revival/issues/9#issuecomment-7914944387)
- [GitHub Releases API](https://api.github.com/repos/a1175815821/MegaDownloader-Revival/releases?per_page=5)

## 后续实施与验证

按用户授权实施，运行代码的变更不再停留于上面的建议：

- 项目增加 EmbedDependencies 构建属性，使用分开的 single / portable 中间目录。文件夹版无内嵌 DLL 资源，不注册程序集解析器；ZIP 内 EXE 与单文件资产不同。
- 新增 DependencyLoader：构建时生成嵌入依赖哈希清单；单文件依赖按内容哈希缓存、校验后从文件加载，替换字节数组加载。缓存交付原子化，发现同长度损坏会修复；校验加载间持有只读文件句柄，拒绝重解析点缓存路径。
- 文件夹原生组件只从应用自身 native/x64 路径加载，两种版本均检查四个原生组件的字节哈希，并限制 LoadLibraryEx 搜索目录。SDK 初始化条件改为存在需要恢复的非空会话。
- CI 分别构建两个版本。打包脚本核对版本、构建类型、依赖清单、许可证和 ZIP 条目；使用分开的验证进程和应用域，避免同名程序集混用以及 PowerShell 宿主绑定配置干扰。

实际执行结果：

| 验证 | 结果 |
| --- | --- |
| Release 单文件完整回归 | 97 / 97 用例，4,078 项断言通过 |
| Release 文件夹完整回归 | 97 / 97 用例，4,078 项断言通过 |
| Debug / Release，两种构建 | 四种组合均构建成功 |
| 两种包独立运行时检查 | 文件程序集加载、四种 WPF 视图、原生模块确切路径、SDK 客户端创建、登录窗口和主窗口构造均通过 |
| 单文件分发条件 | 独立目录中仅有单 EXE，无旁置 DLL、无外部配置文件，检查通过 |
| 文件夹原生 DLL 故障检查 | 同长度内容损坏、文件缺失均拒绝加载，未回退其他模块 |
| 带空格的发布路径 | 两种包隔离检查通过 |

新包位于 artifacts，均为 2.7.0；ZIP 共 23 个文件，其 EXE 不再与单文件相同。当前 bin/Release 中仍运行着旧程序，因此这轮验证使用 bin/Issue9 下的独立构建输出，没有终止用户程序。详细命令与签名顺序见[双构建打包说明](../guides/RELEASE-PACKAGING.zh-CN.md)。

本轮没有真实账号登录、公网下载、Windows 7 实机或 Bitdefender 环境验证；离线回归和打包检查不能代替这些结果。安全 DLL 搜索在 Windows 7 上需要 KB2533623 或后续更新。Authenticode 仍等待用户证书，不使用替代或模拟签名。
