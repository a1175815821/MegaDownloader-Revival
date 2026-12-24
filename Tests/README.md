# 回归验证

## 运行

在 Windows 项目根目录运行（需本项目已有的 .NET SDK 与 .NET Framework 4.8 构建环境及资源依赖，无需测试框架、不连接 MEGA、不读取真实账户或队列）：

```powershell
.\Tests\Run-RegressionTests.ps1                  # 构建 Release 并跑完整回归
.\Tests\Run-RegressionTests.ps1 -NoBuild         # 复用已有构建，跳过 msbuild
.\Tests\Run-RegressionTests.ps1 -Configuration Debug
.\Tests\Run-RegressionTests.ps1 -List            # 列出全部用例（类别 + 名称）
.\Tests\Run-RegressionTests.ps1 -Cases failure_banner,quota   # 只跑名称匹配的用例
.\Tests\Run-RegressionTests.ps1 -Category ui,download         # 按类别跑（core/download/archive/queue/preflight/language/ui/startup/audit）
.\Tests\Run-RegressionTests.ps1 -UiOnly          # 界面专项夹具
.\Tests\Run-RegressionTests.ps1 -StartupOnly     # 启动专项夹具
.\Tests\Run-RegressionTests.ps1 -Screenshots     # 额外输出文档截图 PNG（更新 docs/screenshots 时用）
```

## 套件特性

- **逐用例计时与隔离**：每个命名用例独立 try/catch 并计时；单个失败不中断整轮，结尾汇总通过/失败数、断言总数、总耗时与最慢用例。
- **编译缓存**：测试程序按（测试源码 + 应用二进制 + app.config）内容哈希缓存于 `%TEMP%\MegaDownloader-regression-cache`；构建未变时重复轮跳过 csc，`-NoBuild` 再跳过 msbuild。每轮仍把 exe 复制到独立临时目录运行。
- **截图按需**：常规轮不做 PrintWindow 渲染与 PNG 写盘；更新文档截图时加 `-Screenshots`。
- **UTF-8 输出**：控制台与 `results.txt` 均为 UTF-8。
- **端口稳健**：`FreePort()` 与 `LocalFileServer` 用真实 `HttpListener` 探测并重试绑定，避开 Hyper-V/WinNAT 保留端口段。
- **不访问真实 MEGA**：测试使用临时文件、回环 HTTP 服务与离线夹具；不读取用户配置或真实下载队列。

## 当前基线

Release 完整回归通过 **79 个用例、1784 项断言**（全部通过）；界面专项 `-UiOnly` 通过 372 项（截图关闭；加 `-Screenshots` 会恢复 PrintWindow 捕获校验并重生成文档截图）。常规一轮约 60–75 秒，重复轮因缓存省去构建与编译。

当前用例覆盖：下载断点续传与同名冲突、解压事务与分卷等待、路径与长名安全、公开分享订阅（含重命名进入扩展名筛选、标题同步、账号身份）、MEGA 账号队列与云盘订阅、批量预检与十万条选择、定时下载、失败横幅与 Retry All Failed、EBLOCKED 错误文案、自动重试成员检查、Web/流媒体、主题对比度、11 个语言包键集合与简中字形守卫、启动性能与文件锁恢复；2.6.8 起新增 `review_fixes_december` 覆盖设置重开重填、重置语义三分支、同包双密码不合并、关机取消解压语义与磁盘准入边界；2.6.9 起新增 `final_review_round`（备份/ACL 标记、Web 密码重填、订阅名额恢复、隐藏 token 对账、AbortRead、复合归档路由与设置回滚）以及 `mega_protocol_review`、`library_save_suspend`、`web_session_absolute_cap`、`remote_start_reasons`、`settings_reopen_values`、`library_http_json` 等用例。历史发布检查记录见 [CHANGELOG](../docs/CHANGELOG.md) 与 git 历史。

## 测试数据

测试数据及日志保留在系统临时目录，控制台会输出位置；不读取真实账户或下载队列。界面夹具禁止业务 `Load` / `Shown`，并校验构造与缩放不会启动真实应用；截图使用屏幕外的原生界面夹具及 `PrintWindow`。

更新文档截图时，运行完整或界面专项检查，从输出的临时目录按 [截图清单](../docs/screenshots/README.md) 复制精选图片；不要把整个临时目录提交到仓库。

也可以验证 Debug：

```powershell
.\Tests\Run-RegressionTests.ps1 -Configuration Debug
```
