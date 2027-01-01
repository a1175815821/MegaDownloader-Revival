# 单文件与文件夹便携版打包

两种发行方式使用同一份业务代码和用户配置。单文件 EXE 和 ZIP 内 EXE 是独立编译的不同文件；文件夹版需要完整解压、完整升级，不能只复制其中的 EXE。

## 构建

在项目根目录使用现代 MSBuild 或 dotnet msbuild：

    dotnet msbuild MegaDownloader.vbproj /p:Configuration=Release /p:Platform=x86
    dotnet msbuild MegaDownloader.vbproj /p:Configuration=Release /p:Platform=x86 /p:EmbedDependencies=false
    .\Tests\Stage-ReleaseAssets.ps1 -TestStartup

默认输出为 bin/Release 和 bin/Release/portable；中间文件分别位于 obj/single/Release 与 obj/portable/Release，避免来回切换时混用内嵌资源和编译常量。自定义输出目录时，为打包脚本同时指定 -BuildOutput 和 -PortableBuildOutput。

发布输出保持原文件名：

- artifacts/MegaDownloader.exe：单文件版。
- artifacts/MegaDownloader-Revival-win-x86.zip：真正的文件夹便携版，含独立 EXE、运行配置、15 个托管 DLL、native/x64 中的账号模块和三个运行库、SDK 许可证、包内 SHA256SUMS.txt，共 23 个文件。
- artifacts/SHA256SUMS.txt：上述 EXE 和 ZIP 的最终哈希。

脚本先在临时目录核对两个包：版本、构建类型、依赖哈希、内嵌资源、ZIP 条目和许可证；再在独立 .NET Framework 进程与独立应用域中验证文件加载、四种 WPF 视图、原生模块实际加载路径、SDK 客户端创建和登录窗口。-TestStartup 还会构造主窗口，不加载用户设置、不启动队列、不注册协议、不显示应用窗口。便携包额外测试同长度原生 DLL 损坏和文件缺失时拒绝加载。通过后才替换正式 artifacts。

## 加载方式

文件夹版由 CLR 正常解析应用目录中的托管 DLL，不安装 AssemblyResolve 加载器。原生模块只接受应用目录下 native/x64 中与构建清单匹配的四个 DLL；缺失或校验失败时禁用账号后端，不回退到当前工作目录、PATH 或另一个内嵌副本。

单文件版保留内嵌依赖，通过 AssemblyResolve 按需求释放并校验，再使用 Assembly.LoadFrom 从磁盘加载，移除 Assembly.Load(byte[]) 路径。缓存位于 %LOCALAPPDATA%\MegaDownloader\dependencies：托管 DLL 按各自内容哈希分目录，原生组件按整组哈希分目录。同版本重建不会误用旧文件；有效缓存不重复写；同长度损坏也会被发现。先校验临时文件，原子交付后在最终校验和加载期间持有只读句柄；拒绝重解析点缓存目录和文件。

单文件版首次使用依赖需要写入本机缓存，写权限或磁盘不足会影响对应功能；这不等于零落盘执行。它仍包含内嵌组件，因此不能承诺消除行为检测告警。

两种构建的原生加载均限制为模块目录与 System32。Windows 7 需要 KB2533623 或包含该能力的后续更新；缺少支持时安全失败并记录错误，不回退为宽松搜索。

启动恢复账号时，无账号存储、空账号列表或仅保存账号别名且会话为空，都不初始化 SDK；存在非空的记住登录会话时保留自动恢复行为。

## 签名顺序

GitHub Actions 已接入 SignPath，可手动测试签名；正式标签发布必须使用可用的正式证书。参数、Token 设置与审批步骤见 [SignPath 接入](SIGNPATH.zh-CN.md)。

1. 如需签名自有 MegaAccountBridge.dll，先签名并加时间戳，再构建。构建清单记录的是此时 DLL 的最终字节。保留第三方文件原签名与许可证。
2. 分别构建单文件与文件夹版，完成回归。
3. 分别签名两个构建输出中的 MegaDownloader.exe，验证发布者证书、签名及时间戳。
4. 运行 Stage-ReleaseAssets；此时生成包内校验清单、ZIP 及包外最终哈希。
5. 不在生成 ZIP/哈希后修改或签名包内文件，否则必须重新打包校验。

源码内嵌哈希用于依赖完整性检查，不是发布者身份证明。Authenticode 与哈希校验也不替代 Bitdefender 的实际复测和疑似误报复核。
