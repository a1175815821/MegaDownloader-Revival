<p align="center">
  <img src="screenshots/banner.png" alt="MegaDownloader 复活计划 —— 经典 MEGA 下载器，为今天的链接重建" width="100%">
</p>

<h1 align="center">MegaDownloader 复活计划</h1>

<p align="center">
  <b>经典 MEGA 下载器，为今天的链接重建。</b><br>
  粘贴 <code>mega.nz/file</code> 或 <code>mega.nz/folder</code> 链接，先选文件，再下载；支持续传和配额自动恢复。<br>
  Windows 免安装单文件 · 非官方项目，与 MEGA Ltd. 无关联。
</p>

<p align="center">
  <a href="../../../releases/latest"><img alt="下载最新发行版" src="https://img.shields.io/badge/%E5%85%8D%E8%B4%B9%E4%B8%8B%E8%BD%BD-%E6%9C%80%E6%96%B0%E7%89%88-FF6B1F?style=for-the-badge&logo=windows&logoColor=white"></a>
  <a href="CHANGELOG.md"><img alt="更新日志" src="https://img.shields.io/badge/Changelog-2.7.0-2D333B?style=for-the-badge&logo=gitbook&logoColor=white"></a>
</p>

<p align="center"><sub><a href="../README.md">English</a> · <b>简体中文</b> · <a href="README.ru-RU.md">Русский</a></sub></p>

<p align="center"><sub>如果这个项目帮到了你，欢迎<a href="https://github.com/a1175815821/MegaDownloader-Revival">点个 ⭐ Star</a>，让更多人发现它。</sub></p>

<p align="center">
  <a href="../../../releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/a1175815821/MegaDownloader-Revival?style=flat-square&label=release&color=FF6B1F"></a>
  <a href="../../../releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/a1175815821/MegaDownloader-Revival/total?style=flat-square&label=downloads&color=4E8BFF"></a>
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%207%20SP1%2B-0078D4?style=flat-square">
  <a href="../LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-3DA639?style=flat-square"></a>
  <a href="../../../stargazers"><img alt="Stars" src="https://img.shields.io/github/stars/a1175815821/MegaDownloader-Revival?style=flat-square&label=stars&color=FFC107"></a>
</p>

## 30 秒开始下载

1. 下载 `MegaDownloader.exe`，双击运行；免安装、无需管理员权限。
2. 复制一个 MEGA 链接，程序会自动识别。
3. 确认链接 → 勾选要的文件 → 开始下载。

> 2.7.0 默认打开 WPF 传输中心。添加大型分享前，可以先和本地目录比对，再决定要下哪些文件。

<table>
<tr>
  <td align="center" width="50%"><b>1. 粘贴链接</b><br><img src="screenshots/workspace-add.png" alt="添加链接窗口" width="100%"></td>
  <td align="center" width="50%"><b>2. 预检并选择文件</b><br><img src="screenshots/workspace-preflight.png" alt="文件预检与选择窗口" width="100%"></td>
</tr>
</table>

<p align="center"><sub>界面示例数据，用于说明操作流程。用得上，欢迎<a href="https://github.com/a1175815821/MegaDownloader-Revival">点个 ⭐ Star</a>；更多功能见下方「它能做什么」。</sub></p>

---

## ✨ 2.7.0 新在哪

- **传输中心**可查看近 60 秒速度、队列进度和文件分块。选中任务后点「优先下完这个」，其他任务会暂时让位，手动暂停的文件保持暂停。
- **资源收件箱和我的合集**支持先收集公开分享、收藏和重新检查，再选择要下载的内容。静默收集要单独开启，记录按当前 Windows 用户加密保存。
- **添加前预检**支持按扩展名和大小筛选、撤销勾选、比对本地目录。「只勾选缺失项」会跳过冲突项。比对依据是相对路径和文件大小，内容是否一致仍需另行校验。
- **二级页面**与主界面共用 WPF 主题，覆盖设置、账号、云盘、订阅、定时下载和工具窗口。从「工具 → 恢复推荐窗口大小」可按当前屏幕重置窗口。启动时加 `--classic` 可临时使用经典界面。

## 2.6.9 更新回顾

- **Web 远控 2.0** —— 内置浏览器页面支持全部 11 种界面语言，适配手机（安全区、16px 输入框、aria-live），快照增量渲染；新增加链预览、最近日志、浏览器通知与限速预设。队列动作（暂停 / 继续 / 重试 / 删除、重试全部失败、清理已完成、限速、配额恢复后重试）统一走 POST + CSRF。会话改为 HttpOnly/SameSite cookie，按来源 IP 锁定登录失败，并设绝对上限与闲置滑动超时；页面与接口带安全响应头和 no-store。流媒体库页面改用包内 jQuery/DataTables，不再依赖 CDN。
- **`mega://` 协议改为按需注册** —— 启动时不再静默写注册表，首次启动询问一次（注册 / 跳过 / 不再提示）；设置中提供明确开关，读取与取消注册仅作用于 HKCU。
- **下载与解压** —— 停止/释放会唤醒阻塞在 socket 读上的工作线程；修改限速会唤醒限速休眠，限速窗口与计数改为原子更新；解压暂存文件交付前校验长度，复合压缩格式（`.tar.gz`、`.tgz`、`.tar.bz2`、`.tar.xz`、`.gz`、`.bz2`、`.xz`、`.zst`）走 7-Zip，`.partN.rar` 分卷正确解析，不同密码的同一压缩包分开排队。
- **隐藏链接与剪贴板** —— 隐藏链接 token 按占位符分别跟踪，撤销 / 粘贴回来 / 剪切 / 拖拽换行可从历史快照恢复；重复 URL 的每一处都编码；弹窗打开期间复制的剪贴板内容会排队重放而不再丢失。
- **设置与订阅** —— 保存中途异常或提前退出会回滚配置，从备份恢复只提示一次，ACL 拒绝读取与瞬时占用区分处理，无法解密的 Web 密码要求重填。订阅检查中单项异常不再中断整轮或消耗当日名额，父目录改名后刷新已交付路径。
- **清理与文档** —— 移除未使用的图片资源；同步三语 README、发行说明、CHANGELOG、Web 远控清单与维护者发布流程。
- **验证** —— 回归 79 个用例、**1784 项断言**与界面专项 372 项断言全部通过。[完整变更](CHANGELOG.md)。

## ✨ 2.6.8 新在哪（历史）

- **一轮审查修复（8 个用户可感知缺陷）**：设置窗口取消上次编辑后再打开，不再看到已放弃的修改、点保存也不会落盘；右键「重置」与「全部重试」「强制下载」语义统一——永久失败跳过、配额失败与已交付成品保留断点，不再清零已下进度；删除正在解压的任务会真正停下解压并回滚输出，不再在磁盘上留下孤儿文件；解压中手动关机不再把任务记为失败，重启后重新解压；云盘订阅遇目录冲突只跳过该订阅，不再中断整轮定时检查；磁盘空间检查不再误拒装得下的小文件；同一个压缩包两个任务填了不同解压密码时，密码不再被吞；手动检查更新连点不再排队弹多个结果框。
- **流媒体库管理恢复可用**：管理页的保存、删除、Open VLC 此前一直返回 Forbidden，现改用 POST + CSRF。
- **公开分享链接与订阅完善**：未编码的公开链接（现代、旧版 `#F!`、`mega://`、目录子文件）统一经匿名清单展开，账号下载保留真实 key；文件重命名进入订阅扩展名筛选会按更新处理；订阅标题随分享面包屑同步。
- **失败处理一致化**：Retry All Failed 与失败横幅策略对齐（跳过永久失败、保留配额与已交付进度）；EBLOCKED 显示“文件不可用”而非错误码；「移除全部失败项→删 .part」保留已交付成品。
- **对话框 Enter 键修复**：设置窗口与添加链接预检页搜索框按 Enter 只执行搜索，不再误触保存或添加。
- **验证**：Release 完整回归 66 个用例、**1476 项断言**与界面专项 372 项断言全部通过。[完整变更](CHANGELOG.md)。

## 📦 下载选项与系统要求

从 [Releases](../../../releases/latest) 下载，二选一：

| 文件 | 适合你，如果…… |
| --- | --- |
| **`MegaDownloader.exe`**（单文件） | 下载后直接运行；内嵌 DLL 校验后缓存到磁盘，再从明确路径加载 |
| **`MegaDownloader-Revival-win-x86.zip`**（文件夹便携版） | 完整解压后运行；独立编译的 EXE 使用随包 DLL，账号模块位于 `native/x64` |
| **`SHA256SUMS.txt`** | 可用 PowerShell 的 `Get-FileHash` 核对所下载文件的 SHA-256 |

需要 Windows 7 SP1 及以上、.NET Framework 4.8（Windows 10 1903+ 已内置，旧系统按提示安装）；免安装、无需管理员权限。

除剪贴板自动识别外，还可把链接拖进窗口、使用工具栏「添加链接」，或在浏览器中点击 `mega://` 协议链接。

---

## 🚀 它能做什么

**下载核心**

- **多线程加速** —— 同一文件多路并发连接，吃满带宽
- **真断点续传** —— 暂停 / 恢复 / 出错重试，重启程序接着下，中断的半成品会被复用
- **文件夹下载** —— 递归解析整个分享文件夹，可只选其中部分子文件夹或文件
- **限速** —— 全局限速，匿名任务还可单独限速
- **失败自愈** —— 失败任务定时自动重试，永久失败自动排除（v2.5）
- **配额熔断** —— MEGA 配额耗尽时自动暂停并倒计时，到点自动恢复；旧版「配额突破」持续重试模式仍可开启，默认关闭（v2.5）
- **自动解压** —— 下完自动解压 RAR / 7Z / ZIP，支持分卷与密码，且不会覆盖已有同名文件
- **成品校验** —— 链接包含 MetaMAC 时，下载文件会先经过校验，再标记为完成（v2.5.9）
- **MEGA 账号** —— 登录一个或多个账号，用账号下载公开链接，配额用尽时自动换账号；公开文件夹中的子文件也可指定账号下载（v2.6.5 / v2.6.7）

**链接接入**

- **四种方式** —— 剪贴板自动识别 · 拖拽 · 手动粘贴 · `mega://` 协议
- **批量预检** —— 大型分享先看清再勾选，不再盲下（v2.6）
- **ELC 容器** —— 加密链接容器的导入与导出；`enc` / `enc2` / `fenc` / `fenc2` / `elc` 全支持
- **云盘** —— 浏览我的云盘与分享目录，绑定本地目录后检查新增与更新文件（v2.6.5）
- **目录订阅** —— 按每日计划检查绑定目录，新增与更新的文件可自动入队（v2.6.6）
- **公开分享订阅** —— 预检里选中公开目录即可订阅；可补齐已有文件或只接收今后的更新，按订阅指定的匿名或 MEGA 账号下载（v2.6.7）

**工作台**

- **启动保持响应** —— 队列恢复与文件锁重试放到后台，不再阻塞读 WMI 与性能计数器（v2.6.2）
- **任务搜索** —— 包名、文件名、路径，`Ctrl+F` 直达（v2.6）
- **定时下载** —— 每日时段或一次性预约（v2.6）
- **详情栏可收起** —— 队列统计、任务列表、详情三段式，窄窗口自动让出空间
- **深 / 浅色主题** —— 跟随系统，也可手动指定
- **11 种界面语言** —— English · Español · 简体中文 · 繁體中文 · Русский · Français · Deutsch · Italiano · Português (BR) · Magyar · Română
- **Web 界面 2.0** —— 内置 HTTP 服务，11 种语言、适配手机的远控页；支持队列动作、限速、配额重试、最近日志、加链预览与通知；可开启局域网访问，用手机推送下载（v2.6.9）

**附加能力**

- **边下边播** —— 集成 VLC，流式播放尚未下完的视频
- **流媒体库** —— 可视化管理常看的流媒体资源
- **隐写工具** —— 用图片 / 视频藏文件（F5 隐写）

<details>
<summary><b>支持的全部链接格式</b></summary>

<br>

- 新版：`mega.nz/file/ID#KEY`、`mega.nz/folder/ID#KEY`（v1.9 起），含分享内的子文件夹与单文件链接
- 旧版：`mega.nz/#!ID!KEY`、`mega.co.nz/#F!ID!KEY`
- 加密：`mega://enc?…`、`mega://enc2?…`、`mega://fenc?…`、`mega://fenc2?…`、`mega://elc?…`

```
https://mega.nz/file/abcDEFgh#IjklMNopQRstUVwxYZ1234567890
https://mega.nz/folder/abcDEFgh#IjklMNopQRstUVwxYZ1234567890
https://mega.nz/#!abcDEFgh!IjklMNopQRstUVwxYZ1234567890
mega://enc?_xlPqemSILarh5VBKbhSTFyQQQ0
```

> v2.0 起移除对已下线服务的支持：MegaCrypter、YouPaste、LinkCrypter、EncrypterMe.ga、goo.gl 短链。

</details>

---

## 🖼️ 界面

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="screenshots/workspace-dark.png">
  <img alt="传输中心" src="screenshots/workspace-light.png" width="100%">
</picture>

<table>
<tr>
<td align="center" width="50%"><b>设置</b><br><img src="screenshots/workspace-settings.png" alt="设置" width="100%"></td>
<td align="center" width="50%"><b>我的合集</b><br><img src="screenshots/workspace-collection.png" alt="我的合集" width="100%"></td>
</tr>
<tr>
<td align="center" width="50%"><b>资源收件箱</b><br><img src="screenshots/workspace-inbox.png" alt="资源收件箱" width="100%"></td>
<td align="center" width="50%"><b>我的云盘</b><br><img src="screenshots/workspace-drive.png" alt="我的云盘" width="100%"></td>
</tr>
</table>

<p align="center"><sub>界面来自使用示例数据的离线测试，支持 11 种界面语言。</sub></p>

---

## 📖 这个项目从哪来

MegaDownloader 是西班牙开发者 **Andres Soliño** 制作的 MEGA 下载管理器，以轻量、稳定、多线程著称。原项目在 v1.8 后停止维护，而 MEGA 更换了链接格式（`mega.nz/file/...`、`mega.nz/folder/...`），旧版无法识别新链接，核心功能失效。

本仓库把它救了回来：反编译 v1.8 拿到源码，在此基础上持续修复与重构 —— 至今累计 **200+ 项修复与加固**（崩溃、静默丢数据、安全、兼容性），并按语义化版本持续发布。

|  | 原版 v1.8（2018 年停更） | **本仓库 v2.7.0** |
| --- | --- | --- |
| 新版 `mega.nz/file` / `/folder` 链接 | ❌ 无法识别 | ✅ v1.9 起支持 |
| MEGA 配额耗尽 | 卡死、报错 | ✅ 自动熔断，倒计时恢复（v2.5） |
| 失败任务 | 只能手动重试 | ✅ 定时自愈（v2.5） |
| 添加大型分享 | 粘完就下，全凭运气 | ✅ 批量预检 + 文件夹树（v2.6） |
| 找任务 | 整队翻找 | ✅ 按包名 / 文件 / 路径搜索（v2.6） |
| 无人值守下载 | — | ✅ 每日时段或一次性预约（v2.6） |
| 登录账号下载 | — | ✅ 多账号、云盘、私有文件断点续传（v2.6.5） |
| 启动体验 | 首屏同步阻塞 | ✅ 先显示窗口，再后台恢复队列（v2.6.2） |
| 界面主题 | 仅系统灰 | ✅ 深 / 浅色，跟随系统（v2.0） |
| 稳定性 | — | ✅ 200+ 项崩溃 / 丢数据 / 安全修复 |
| 维护状态 | 已停更 | ✅ 活跃维护，Issue 有响应 |

> ⚠️ **法律声明**：本项目源自对第三方已发布软件的反编译，目的仅在于修复兼容性问题以恢复其可用性。若原作者认为本仓库侵犯其权益，请通过 Issue 联系，我们将配合处理。

---

## ❓ 常见问题

**提示配额不足 / quota exceeded？**
MEGA 对免费账户和 IP 有下载配额限制。v2.5 起程序会自动暂停并倒计时恢复；等不及的话，可在设置中开启「配额突破模式」持续重试。

**能用自己的 MEGA 账号下载吗？**
启用 Windows x64 账号模块后，可以从右上角添加多个 MEGA 账号、设置别名和默认账号，并查看 MEGA 返回的套餐、存储用量和传输配额。添加公开单文件时可选择账号或匿名下载，队列支持查看和批量更改任务身份。当前账号耗尽传输配额时，任务会尝试下一个可用账号。文件夹和 ELC 链接继续使用原有下载流程。见[构建与启用说明](../Native/MegaAccount/README.md)。

**配置和下载队列存在哪？**
`%LOCALAPPDATA%\MegaDownloader\`。程序目录可以随意搬动或删除，配置不受影响；重装系统前备份这个目录即可。

**旧格式链接还能下吗？**
能。新旧格式、`mega://` 加密链接、ELC 容器都支持，完整清单见上方折叠块。

**需要管理员权限吗？**
不需要。免安装、免管理员。

**有 Mac / Linux 版吗？**
桌面客户端使用 WPF 和 WinForms，运行于 Windows。开启内置 Web 界面后，可从其他设备的浏览器管理下载。

**定时下载会唤醒电脑吗？**
不会。程序必须保持运行，不注册唤醒定时器、也不作为后台服务运行。

**发现安全问题？**
请不要公开提 Issue，按 [SECURITY](../SECURITY.md) 里的方式反馈。

---

## 🛠️ 给开发者

<details>
<summary><b>从源码构建</b></summary>

<br>

**环境要求**：Visual Studio 2019 或 2022 · .NET Framework 4.8 开发人员包· Windows 7 SP1+

```bash
git clone https://github.com/a1175815821/MegaDownloader-Revival.git
cd MegaDownloader-Revival
# 用 Visual Studio 打开 MegaDownloader.sln，然后 Ctrl+Shift+B
```

命令行构建：

```bash
msbuild MegaDownloader.sln /p:Configuration=Release /p:Platform=x86
```

产物位于 `bin/<Configuration>/MegaDownloader.exe`。构建配置：`Debug` / `Release`。

回归验证：在 PowerShell 中运行 `.\Tests\Run-RegressionTests.ps1`（需要 .NET SDK）。测试使用临时文件与本机 HTTP 服务，无需 MEGA 账号。详见 [Tests/README.md](../Tests/README.md)。

默认构建内嵌依赖；使用 `/p:EmbedDependencies=false` 生成文件夹便携版，两种构建使用独立中间目录。两者均复用 `Native/MegaAccount/prebuilt/x64/` 中的预构建账号模块。见[双构建打包说明](guides/RELEASE-PACKAGING.zh-CN.md)和[原生模块重建方法](../Native/MegaAccount/README.md)。

**技术栈**：VB.NET · .NET Framework 4.8 · WPF / WinForms · BouncyCastle（加密）· Newtonsoft.Json · ObjectListView · SharpCompress（解压）· HttpServer/Fadd（Web）· F5Lib（隐写）

</details>

<details>
<summary><b>项目结构</b></summary>

<br>

```
MegaDownloader/
├── Clases/                 # 核心类库（加密、下载、配置、主题、预检、定时）
├── Controls/               # 自定义控件
├── Forms/                  # 窗口宿主、操作逻辑与各页内容
├── Workspace/              # WPF 界面布局、主题、对话框和列表
├── HttpModule/             # 内置 Web 服务器模块与 HTML 模板
├── Stegano/                # 隐写术窗体
├── Resources/
│   ├── DLLs/               # 第三方 DLL 依赖
│   ├── Language/           # 多语言 XML（11 种）
│   └── Binaries/           # 内置 7zr.exe
├── docs/                   # 文档、截图
├── Tests/                  # 下载、解压与流媒体回归验证
└── MegaDownloader.sln
```

完整目录树与文件说明见 [CONTRIBUTING](CONTRIBUTING.zh-CN.md)。

</details>

---

## 📚 文档

| 文档 | 内容 |
| --- | --- |
| [CHANGELOG](CHANGELOG.md) | 完整版本历史与每版修复明细（简体中文，权威源） |
| [CONTRIBUTING](CONTRIBUTING.zh-CN.md) | 贡献流程、代码风格、发布流程 |
| [SECURITY](../SECURITY.md) | 安全问题反馈方式 |
| [CODE OF CONDUCT](../CODE_OF_CONDUCT.md) | 社区行为准则 |
| [2.7.0 版本说明](RELEASE-2.7.0.zh-CN.md) | 新版操作、兼容性与离线验证范围 |
| [2.7.0 正式发布](https://github.com/a1175815821/MegaDownloader-Revival/releases/tag/v2.7.0) | v2.7.0 的更新亮点、下载与校验文件 |

README 为三种语言手动维护；CONTRIBUTING 有英文与简体中文两个版本，CHANGELOG 为简体中文。更新时请同步：

| 语言 | README | CHANGELOG | CONTRIBUTING |
| --- | --- | --- | --- |
| English | `README.md`（根目录） | `docs/CHANGELOG.md` | `docs/CONTRIBUTING.md` |
| 简体中文 | `docs/README.zh-CN.md` | `docs/CHANGELOG.md` | `docs/CONTRIBUTING.zh-CN.md` |
| Русский | `docs/README.ru-RU.md` | `docs/CHANGELOG.md` | `docs/CONTRIBUTING.md` |

---

## ⭐ 支持这个项目

如果 MegaDownloader Revival 帮到了你，这几件事最有帮助：

- ⭐ **点个 Star** —— 这是让项目被更多人看到的最直接信号
- 🐛 [提 Issue](../../../issues) —— 近期的多个修复都来自用户报告
- 🌍 帮忙改进 [翻译](CONTRIBUTING.zh-CN.md) —— 已有 11 种语言，缺母语校对
- 🔗 分享给还在找 MEGA 下载工具的朋友

<a href="https://star-history.com/#a1175815821/MegaDownloader-Revival&Date">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=a1175815821/MegaDownloader-Revival&type=Date&theme=dark" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/svg?repos=a1175815821/MegaDownloader-Revival&type=Date" />
   <img alt="Star History Chart" src="https://api.star-history.com/svg?repos=a1175815821/MegaDownloader-Revival&type=Date" />
 </picture>
</a>

---

## 致谢

- 原 MegaDownloader 作者 **Andres Soliño**
- 复活计划维护者 **Yingxue**（v2.0+），以及所有提 Issue、补翻译的贡献者
- 开源依赖：[BouncyCastle](https://www.bouncycastle.org/) · [Newtonsoft.Json](https://www.newtonsoft.com/json) · [SharpCompress](https://github.com/adamhathcock/sharpcompress) · [ObjectListView](http://objectlistview.sourceforge.net/) · [7-Zip](https://www.7-zip.org/)

## 许可

基于 [MIT License](../LICENSE) 发布。原始版权 © 2018 Andres Soliño，复活计划修复版权 © 2026 MegaDownloader Revival Project 贡献者。

> 仓库内第三方 DLL 遵循各自原始许可证，使用者应自行确认合规性。
