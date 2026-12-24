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

## 2. 后续批次（2026-12-24 收口）

### P0 / P1 — 已全部完成（2.6.9）

- [x] **流媒体库两个页面去 CDN**：`StreamingLibraryTemplateData.htm` 与 `StreamingLibraryManagerTemplateData.htm` 改为引用包内 `HttpModule/Template/vendor/`（jQuery 1.8.2 / DataTables / jquery.cookie），模块无需会话即可下发静态资源，登录页也能加载；DataTables 排序图标改为内联 SVG，移除 `/images/*.png` 外链。
- [x] **页面文案本地化**：渲染主页面与登录页时注入 `L10N`；新增 82 个 `WebRemote_*` 键并同步到 11 个语言包；缺失键回落英文。
- [x] **配额失败的远程处置**：快照标记配额失败文件；新增受控远程动作「配额恢复后重试」，复用 `ClearQuota + WakeQuotaFailedItems` 语义。
- [x] **远程看失败原因 / 最近事件**：`Log` 增加脱敏环形缓冲，新增只读接口 `/ajax_log`，页面提供可折叠「最近日志」。
- [x] **加链反馈加深**：新增 `/ajax_preview`，返回展开后的文件数 / 文件夹名，页面在添加前显示预览。
- [x] **浏览器通知**：队列完成 / 新增失败 / 配额恢复时通过 Notification API 提醒，授权失败静默回落页面提示。
- [x] **限速预设与显示**：页面提供 0 / 256 KB/s / 512 KB/s / 1 MB/s / 2 MB/s 快捷键与当前上限 pill。
- [x] **移动端细节**：快照增量渲染与请求中 guard；`aria-live` 提示；安全区留白；16px 输入框。
- [x] **鉴权深度**：`HttpModule/WebAuthSession.vb` 自管 `HttpOnly + SameSite=Lax` 会话 cookie（远控与流媒体库共用），按来源 IP 锁定登录失败，会话绝对上限 + 闲置滑动超时；流媒体库超时可通过 `ServidorStreamingTimeout` 配置。

### P2 — 架构与长期（未做，保留记录）

- [ ] **接口版本化 + Token 鉴权**：给脚本/手机原生客户端一条可撤销的 Bearer token（独立于网页会话），`/ajax_queue` 等返回结构化版本号；网页会话与 token 分开审计。
- [ ] **推送替代轮询**：`/ajax_queue` 目前 2.5s 轮询；任务多或需要实时进度时可加 SSE（`/events`）或长轮询，保留轮询作降级。
- [ ] **远程操作审计**：在 Main/Log 记录「时间 + 动作 + 任务 id/名称 + 来源 IP」，页面可选查看；删除类动作已有二次确认。
- [ ] **HTTPS**：`HttpServer` 有 `Start(IPAddress, port, X509Certificate, ...)` 重载；LAN 访问时可在设置里提供自签证书选项（手机浏览器需信任提示），默认仍走回环 + 口令。
- [ ] **页面自动化测试**：现在只有 HTTP 层 + 字符串断言；可加无头浏览器（或 jsdom）把「过滤、展开、按钮→POST→刷新」跑一遍，防止 JS 回归。

## 3. 没做的部分

- 仅保留上面的 P2 长期项；P0 / P1 已在 2.6.9 全部落地并随版本发布。
- `HttpServer` 本身的旧会话层未替换：新会话 cookie 由 `WebAuthSession` 自行管理，页面侧仍保持所有状态变更 POST + CSRF。

## 4. 验证记录（2026-12-21）

- Release 构建：`dotnet msbuild MegaDownloader.vbproj -t:Build -p:Configuration=Release -p:Platform=x86 -p:OutputPath=bin/Release/` 通过。
- 页面脚本：`node --check` 通过。
- 回归：`remote_queue_actions` 30 断言、`remote_add_links_error` 3、`remote_start_reasons` 4，共 37 断言通过；全量 **75 用例 / 1702 断言全部通过**（上一版 1682，新增断言来自 `remote_queue_actions`）。
- 涉及文件：`Clases/IDownloaderService.vb`、`Forms/Main.vb`、`HttpModule/WebInterfaceModule.vb`、`HttpModule/Template/XmlTemplateData.xml`、`Tests/DeliveryAuditRegressionTests.cs`、`docs/audits/WEB-REMOTE-2.0-CHECKLIST-2026-12-21.zh-CN.md`、`docs/audits/README.md`。

## 5. 收口验证（2026-12-24）

- 2.6.9 发布前 Release 完整回归通过 **79 个用例、1784 项断言**；界面专项 372 项断言通过。
- Web 远控相关用例：`remote_queue_actions`（队列 / 动作 / 限速 / 本地化 / 预览 / 日志）、`remote_add_links_error`、`remote_start_reasons`、`web_session_absolute_cap`、`library_save_pending`、`library_http_json`、`library_save_suspend`。
