# 统一内核进度

开发分支 `core-unification`。第二轮从 `939eed5` 接续，正式接入提交 `42f984c`、`aef980e`、`de8d258`、`460a8f8`。Apple 合入 `8af7583`，ABI 与样本 `877f7da`，加密互通 `9112e53`、`88b93fa`。构建与互通方法见 [CORE_HANDOFF.md](CORE_HANDOFF.md)。

| 平台 | Rust 已实现 | 桥接 | 正式业务调用 | 已编译 | 模拟器或主机证据 | 真机 | 保留原生与阻塞 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Windows | CBZ、元数据、搜索、目录、续传、CRC、交换、进度 | DLL + P/Invoke | 阅读器、导入、本地搜索、在线列表、下载、配对进度、程序文件命令 | x64 Debug + Release DLL | Windows 主机导入 2 项，双向文件与配对互通，读取 Android 加密 ZIP 及增量记录 | Windows 主机运行 | UI、排序、旧编码、数据库、联网策略原生。交换仅写新副本 |
| Android | CBZ、元数据、封面、搜索、语言、目录、CRC、交换、进度 | JNI | ComicArchive、Sources、Components、Book、Narrow、Catalog、Transfer、Vault | ARM64 / x86_64，Debug APK 及仪器包 | Android 14 x86_64 正式模块 4 项通过，另通过配对进度和加密交换测试。此前独立 APK 已显示翻页 | 未测 | Compose、手势、排名、账号、逐页续传、SHA-256、SQLite 原生。未实测在线请求与正式 UI 全流程 |
| HarmonyOS | ZIP 解压与 CRC、元数据、搜索、语言、交换 | N-API + ArkTS | ImportService、BookWorker、LibraryModel、BackupFiles | ARM64 .so、entry CompileArkTS | Windows 同源 N-API、ArkTS 交换逻辑及加密封装主机验证通过。无系统镜像 | 未测 | 授权和挂载、索引、封面解码、加密、恢复策略原生。待设备加载验证 |
| Apple | ABI 1、原始 ZIP、目录、元数据、范围校验、交换 | AppleCore.swift 已合入 | 普通目录、ComicInfo、206 校验 | Mac 记录 ARM64 两库及 Xcode Debug 成功 | Mac 首轮 iPhone 11/11，iPad 显示验证 | 未测 | 正式读页仍原生，交换仅独立测试。待 Mac 用 877f7da 复验，见 [CORE_APPLE.md](CORE_APPLE.md) |

合成账号和临时库验证了收藏 42 删除、43 新增、回读 2/最远 8、并发合并到 9/9 和重放。真实 MobileHost 经 adb reverse 配对，过期进度被拒绝。加密往返验证 Android 回读 3/9、鸿蒙主机回读 2/9，收藏均仅剩 43。未做真机 Wi-Fi、后台自动同步或发布回归。
