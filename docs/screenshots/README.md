# 界面截图

2.7.0 的新版截图使用 WPF 的 `RenderTargetBitmap` 从真实视觉树导出。旧版截图使用 WinForms 和 `PrintWindow`。两组图片均来自 Release 构建的隔离窗口，使用示例账号、路径和任务。项目宣传图沿用原素材。

在仓库根目录运行：

```powershell
.\Tests\Run-RegressionTests.ps1 -OutputDirectory bin\Release -UiOnly -Screenshots
```

终端最后会输出截图所在的临时目录。按清单复制图片，不提交整个临时目录：

## 2.7.0 新版界面

| 临时截图 | 文档图片 |
| --- | --- |
| `desktop-transfers.png` | `workspace-light.png` |
| `desktop-dark.png` | `workspace-dark.png` |
| `desktop-collection.png` | `workspace-collection.png` |
| `desktop-inbox.png` | `workspace-inbox.png` |
| `desktop-tools.png` | `workspace-tools.png` |
| `settings-general.png` | `workspace-settings.png` |
| `add-links.png` | `workspace-add.png` |
| `browser-compare.png` | `workspace-preflight.png` |
| `drive.png` | `workspace-drive.png` |
| `subscriptions.png` | `workspace-subscriptions.png` |
| `schedule-once.png` | `workspace-schedule.png` |

## 经典界面存档

| 临时截图 | 文档图片 |
| --- | --- |
| `workbench-tasks-Light.png` | `main-light.png` |
| `workbench-tasks-Dark.png` | `main-dark.png` |
| `workbench-empty-Light.png` | `main-empty.png` |
| `workbench-details-900-Light.png` | `details-bottom.png` |
| `add-links-Light.png` | `add-links.png` |
| `add-preflight-Light.png` | `preflight.png` |
| `settings-loaded-first-open.png` | `settings-general.png` |
| `settings-loaded-dark.png` | `settings-dark.png` |
| `settings-loaded-advanced.png` | `settings-advanced.png` |
| `settings-loaded-connection.png` | `settings-connection.png` |
| `download-schedule.png` | `download-schedule.png` |
| `mega-drive-selected-light.png` | `mega-drive.png` |
| `mega-account-queue.png` | `mega-account.png` |

首页按 GitHub 主题选择主窗口与设置的深浅色图片。其他视图可直接查看：

- [空队列](main-empty.png)
- [窄窗口的底部详情](details-bottom.png)
- [连接设置](settings-connection.png)
- [高级设置](settings-advanced.png)
- [定时下载](download-schedule.png)
- [云盘浏览与批量选择](mega-drive.png)
- [队列中的下载身份](mega-account.png)

`mega-account.png` 与 `mega-drive.png` 使用示例账号与示例节点，不连接真实 MEGA 账号。截图不代表真实网络传输、多显示器切换或其他设备的高 DPI 场景已经验收。
