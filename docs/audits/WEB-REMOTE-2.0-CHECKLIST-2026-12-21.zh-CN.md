# Web 远控 2.0 执行清单 · 2026-12-21

对象：WinForms 主线（`I:\v1.9`，`main`，基线 `78813c6`）内置 Web 远控（`HttpModule/WebInterfaceModule.vb` + `HttpModule/Template/XmlTemplateData.xml` + `Forms/Main.vb` 的 `ControlRemoto*` 区）。
本文是“还差什么、往哪深做”的执行清单与当前状态；每轮改动以 Release 构建 + 回归套件为准（相关用例 `remote_queue_actions`，全量见第 4 节）。

## 1. 已完成

### 第一批（2026-12-21 前，已落地）

- [x] 页面自包含：去掉 jQuery / jQuery Mobile 的 googleapis、aspnetcdn 引用，改为原生 JS + 内联 CSS（深色跟随系统）；保留模板 XML 节点结构、4 个旧接口与自定义模板路径兼容。
- [x] `/ajax_queue`：登录后返回全局状态、总速度、四个计数、配额倒计时、时间；包与文件的 id、名称、状态、进度、大小、已下载、速度、ETA、错误文本、是否永久失败、是否配额失败、下载身份。
- [x] `/ajax_action`（POST + CSRF）：`pausar` / `reanudar` / `reintentar` / `eliminar`，语义与桌面右键菜单一致（`reanudar` 与「强制下载」共用同一道计划/配置锁闸）。

### 第二批（2026-12-21，本轮）

- [x] 响应加固：`X-Content-Type-Options: nosniff`、`X-Frame-Options: DENY`、`Referrer-Policy: no-referrer`；内置模板下发严格 CSP（`default-src 'none'`，仅同源与内联；自定义模板不套 CSP，避免拦掉旧模板的 CDN 脚本）；动态页面/JSON 一律 `Cache-Control: no-store`，CSS/图标保留 7 天缓存。
- [x] 会话与登录：登录成功轮换 CSRF token；登出改为 POST + CSRF 并清空会话（GET `/logout` 不再登出）；会话改为滑动过期（远程页面轮询期间不会在超时点被踢出，闲置超时才失效）。
- [x] 快照加深：顶层新增 `planActivo` / `planPermitido` / `planTexto` / `limiteKBs`；每个任务新增服务端判定的 `pausable` / `reanudable` / `reintentable`；每个包新增 `carpeta`、`ficherosTotal` / `ficherosCompletados` / `ficherosConError` / `ficherosActivos` 与聚合后的三个标志。
- [x] 远程限速：新接口 `/ajax_limit`（POST + CSRF，`limit` 单位 KB/s，0 = 不限速），立即调用 `ThrottledStreamController.SetMaxGlobalSpeed` 并改内存配置，由主窗体后台存盘周期落盘（避免 Web 线程与 UI 线程并发保存配置）；页面汇总区显示限速并可修改。
- [x] 整包级动作：包卡片头部直接提供暂停 / 继续 / 重试 / 移除（复用包 id，同 `/ajax_action`）。
- [x] 队列级批量动作：`reintentarfallidos`（只重置非永久失败，同「重试全部失败」）、`limpiarcompletados`（仅移出列表，同「清理已完成」）；页面在有可重试失败 / 已完成任务时显示按钮。
- [x] 页面：调度窗口状态行（窗口内/外提示，解释为何现在恢复不了）；状态过滤 chip（全部/进行中/等待/失败/已完成）+ 名称搜索；失败与下载中的包默认展开，展开状态存 `localStorage`；轮询快照比较忽略 `hora` 减少无谓重绘；连续 2 次轮询失败显示「连接断开，重试中」；仍全部 `textContent` 渲染，无 `innerHTML`。

## 2. 待办（按优先级）

### P0 — 下一轮先做

- [ ] **流媒体库两个页面去 CDN**：`HttpModule/Template/StreamingLibraryTemplateData.htm`（jQuery 使用很轻，可直接改原生 fetch/DOM）与 `StreamingLibraryManagerTemplateData.htm`（jQuery + DataTables 1.9 + jquery.cookie + editor.datatables.net CSS，还需替换外链 VLC 图标）。验收：两页无任何外链域名，在断外网环境可用；`/manage`、`/ajax` 的现有回归不断；保留另一条工作线已加的 `dataType: 'json'` / `pendingSave` 处理。
- [ ] **页面文案本地化**：页面目前为英文。服务端已有 `Language.GetText`（`_Language` 字段在模块里已传入），把按钮/状态标签整理成键，渲染主页面时注入 `var L10N = {...}`，JS 按 `L(key, fallback)` 取；缺失键回落英文并逐步补进 11 个语言包。验收：切换应用语言后刷新页面文案随之变化；回归检查 `L10N` 注入与转义。
- [ ] **配额失败的远程处置**：快照里已有 `cuota`（`FailedByQuota`），页面只显示全局倒计时。补：文件行标出「配额失败」、提供「配额恢复后重试（Retry now）」按钮，复用桌面 `Quota_RetryNow` 的语义（清配额标记 + 重置失败文件）；需在 Main 增加一个受控方法，不要在 Web 层直接改 Fichero。

### P1 — 体验与可运维性

- [ ] **远程看失败原因/最近事件**：页面现在只有错误文本。若要排障，在 Main/Log 增加环形缓冲（最近 N 条 Info/Warning/Error）并暴露只读接口 `/ajax_log`，页面加可折叠「最近日志」；注意脱敏（不输出路径口令、不输出分享链接密钥）。
- [ ] **加链反馈加深**：`/ajax_addlink` 目前只回文本结果。可先调用 `URLProcessor.ProcessURLs` 预检并返回展开后的文件数/文件夹名，页面在「添加」前显示预览；失败时给出具体链接行号。
- [ ] **浏览器通知**：页面打开时用 Notification API 在「队列完成 / 新增失败 / 配额恢复」时提醒；需用户手势授权，失败静默回落页面提示。
- [ ] **限速预设与显示**：输入框旁加 0 / 256 KB/s / 512 KB/s / 1 MB/s / 2 MB/s 快捷键；限速生效时在顶部状态 pill 旁显示当前上限。
- [ ] **移动端细节**：大量任务时的列表渲染（当前每次快照重建全部包）；按钮请求中的 loading 态；`aria-live` 提示；安全区（`env(safe-area-inset-*)`）留白。
- [ ] **鉴权深度**：`HttpServer` 旧库的会话 cookie 不支持 `HttpOnly` / `SameSite`（`ResponseCookie` 无这两个属性）。要补需在 `ServidorWebController` 换会话存储/自签 cookie，或升级/替换会话层；同时在页面侧保持所有状态变更 POST + CSRF（现状已满足）。登录失败锁定目前是进程级滑动窗口，可按来源 IP 分开。

### P2 — 架构与长期

- [ ] **接口版本化 + Token 鉴权**：给脚本/手机原生客户端一条可撤销的 Bearer token（独立于网页会话），`/ajax_queue` 等返回结构化版本号；网页会话与 token 分开审计。
- [ ] **推送替代轮询**：`/ajax_queue` 目前 2.5s 轮询；任务多或需要实时进度时可加 SSE（`/events`）或长轮询，保留轮询作降级。
- [ ] **远程操作审计**：在 Main/Log 记录「时间 + 动作 + 任务 id/名称 + 来源 IP」，页面可选查看；删除类动作已有二次确认。
- [ ] **HTTPS**：`HttpServer` 有 `Start(IPAddress, port, X509Certificate, ...)` 重载；LAN 访问时可在设置里提供自签证书选项（手机浏览器需信任提示），默认仍走回环 + 口令。
- [ ] **页面自动化测试**：现在只有 HTTP 层 + 字符串断言；可加无头浏览器（或 jsdom）把「过滤、展开、按钮→POST→刷新」跑一遍，防止 JS 回归。

## 3. 明确没做的

- 流媒体库两个页面的 CDN 去除（P0-1）——本轮聚焦远控，未动；`StreamingLibraryManagerTemplateData.htm` 同时有另一条工作线的未提交改动，重写时需保留。
- 页面本地化（P0-2）。
- 所有 P1/P2 项。
- 未提交到 git；工作区中还包含另一条工作线的未提交改动（`Clases/StreamingLibrary/*`、`Forms/Main.Scheduling.vb`、`Tests/ReviewFixRegressionTests.cs`、语言包等），本清单对应的代码不依赖它们的新增接口。

## 4. 验证记录（2026-12-21）

- Release 构建：`dotnet msbuild MegaDownloader.vbproj -t:Build -p:Configuration=Release -p:Platform=x86 -p:OutputPath=bin/Release/` 通过。
- 页面脚本：`node --check` 通过。
- 回归：`remote_queue_actions` 30 断言、`remote_add_links_error` 3、`remote_start_reasons` 4，共 37 断言通过；全量 **75 用例 / 1702 断言全部通过**（上一版 1682，新增断言来自 `remote_queue_actions`）。
- 涉及文件：`Clases/IDownloaderService.vb`、`Forms/Main.vb`、`HttpModule/WebInterfaceModule.vb`、`HttpModule/Template/XmlTemplateData.xml`、`Tests/DeliveryAuditRegressionTests.cs`、`docs/audits/WEB-REMOTE-2.0-CHECKLIST-2026-12-21.zh-CN.md`、`docs/audits/README.md`。
