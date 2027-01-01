# SignPath 接入

## 当前参数

- Organization ID：`3ea8eafd-0128-4de8-b643-d4f8f0fd3472`。
- Project slug：`MegaDownloader-Revival`。
- 正式签名策略：`release-signing`；测试策略：`test-signing`。
- Artifact Configuration：省略 slug，使用项目当前默认的单个 Portable Executable 配置。

GitHub Actions 使用 `actions/upload-artifact@v7` 的 `archive: false` 分别上传两个 EXE，再通过 `signpath/github-action-submit-signing-request@v3` 签名，并以 `skip-decompress: true` 下载。单文件上传会忽略 artifact 的 name 参数、直接使用文件名，因此两个待签副本临时命名为 `MegaDownloader-single.exe` 和 `MegaDownloader-portable.exe`。验证后恢复构建目录中的原名；正式发布文件名保持不变。这种接法不需要将默认配置改为 ZIP。

## 配置 Token

先在 GitHub 安装并授权 [SignPath GitHub App](https://github.com/apps/signpath)，选择 **Only select repositories**，仅授权 `a1175815821/MegaDownloader-Revival`。如果已经安装，检查该仓库在授权范围内且 App 未暂停。SignPath 项目关联 GitHub.com 后，GitHub 端仍需完成 App 安装授权；缺失时连接器会返回 `Failed to retrieve GitHub App token`。

1. 在 SignPath 打开正式签名策略的 Submitters 中的 `CI builds` 用户。API Token 只在生成时显示一次，后续页面只显示生成时间。使用当时保存的值；若未保存，需重新生成并更新使用旧 Token 的配置。
2. GitHub 仓库 → Settings → Secrets and variables → Actions → New repository secret。
3. Name 填 `SIGNPATH_API_TOKEN`，Secret 填 Token。Token 不写入源码或 workflow，也不需要发到聊天中。
4. 核对 `test-signing` 的 Submitters 也包含这个 CI 用户；项目已关联的 GitHub.com trusted build system 仍需允许访问对应仓库。

工作流已为构建 job 配置 `contents: read` 和 `actions: read`，供检出代码和 SignPath 验证 GitHub 构建来源。

## 先验证测试签名

将工作流提交并推送到 GitHub 后，打开 Actions → Build and Release → Run workflow，选择 `main` 或 `master` 分支，将 `signing_policy` 设为 `test-signing`。测试证书与正式证书独立；正式策略仍不可用时，可以先测试集成。

流程为：构建两种版本 → 上传两个待签 EXE → 分别签名 → 校验签名、时间戳、证书一致性及文件版本 → 替换构建输出 → 原有打包和运行检查 → 上传测试产物。测试产物命名为 `MegaDownloader-Revival-test-signed-build`，不会从分支手动运行创建 GitHub Release。

测试证书可能不受 Windows 信任；测试模式允许 `NotTrusted`，仍要求存在嵌入式 Authenticode 签名与时间戳，并拒绝其他验证错误。该模式仅用于集成测试，不能代替正式发布签名。

## 正式发布

2027-01-01 用户提供的后台页面显示：`release-signing` 为 `INVALID`，关联正式证书为 `CSR PENDING`。CSR 是证书签发申请，该状态还不是可用的正式证书。先按 SignPath OSS 开通邮件完成签发流程；若邮件确认已签发但后台仍 pending，向 SignPath 确认该证书状态。

确认正式证书可用、`release-signing` 有效后，按原方式推送 `v*` 标签。标签构建固定使用 `release-signing`，不受手动输入影响；缺少 Token、签名失败或签名验证失败都会停止，不会回退为未签名或测试签名的 Release。普通 main/master 推送仍只构建未签名产物；手动运行可选择 `unsigned`、`test-signing` 或 `release-signing`。

当前正式策略要求 1 次审批，审批人为 Yu ki，允许自批。两个 EXE 各自形成一个请求，工作流先等待单文件版，再提交便携版；在 SignPath Signing Requests 中逐个审批本人确认的请求。每个请求最多等待 30 分钟，整个构建 job 最长 90 分钟。

`Tests/Install-SignPathExecutables.ps1` 在替换任何文件前验证两个结果。正式模式要求 Windows 返回 `Valid`，并检查时间戳、两个文件使用同一证书以及版本与构建输入一致。随后才运行 `Stage-ReleaseAssets.ps1`，其包内清单、ZIP 和包外 SHA256SUMS 均根据签名后的最终字节生成。

这里只签两个主 EXE。若未来也签自有 `MegaAccountBridge.dll`，应先签 DLL 再构建两种主程序，让内嵌依赖及哈希清单记录签名后的 DLL 字节；第三方 DLL 保留原签名和许可证。

## 本地验证范围

已通过 YAML 解析、PowerShell 语法检查，以及使用本机真实签名样本的 8 项检查：正式/测试模式接受有效签名、两种模式拒绝未签名和被修改的文件、拒绝证书不一致、拒绝版本不一致。拒绝时还核对两个构建目标的内容和修改时间均未变化。测试样本位于系统临时目录，没有覆盖项目构建产物。

2027-01-01 的 [GitHub Actions 测试运行](https://github.com/a1175815821/MegaDownloader-Revival/actions/runs/53152422264) 已读取 Secret、成功构建两个版本并上传两个原始 EXE。测试签名请求被连接器以 HTTP 400 拒绝，具体原因是 `Failed to retrieve GitHub App token`；需完成上述 App 安装授权后再次验证，当前未生成签名产物。

actionlint 因 GitHub/Go 下载连接失败未运行，本地 YAML 解析不能替代 GitHub 上的实际执行。

## 官方参考

- [SignPath GitHub Actions 接入](https://docs.signpath.io/trusted-build-systems/github)
- [SignPath 证书管理](https://docs.signpath.io/managing-certificates)
- [SignPath API Token 管理](https://docs.signpath.io/users#api-tokens)
- [actions/upload-artifact 单文件上传](https://github.com/actions/upload-artifact#upload-without-archiving)
