# 统一内核进度

第五轮 654949c 合入 Apple a4d9422，保留 272c848。Windows x64 Release 便携、ZIP 及安装包，Android Debug APK，HarmonyOS ARM64 未签名 HAP 已生成。第四轮 core-unification。正式同步 73d5a8c、0a204ce、e0ae5f2，阅读器 04e5539，交换 afdbb0d、272c848，Apple ff45088、4b084ba。详见 [CORE_HANDOFF.md](CORE_HANDOFF.md)。

| 平台 | Rust 已实现 | 桥接 | 正式业务调用 | 已编译 | 模拟器或主机证据 | 真机 | 保留原生与阻塞 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Windows | CBZ、元数据、搜索、目录、续传、CRC、交换、进度 | DLL + P/Invoke | 阅读器、导入、本地搜索、在线列表、下载、配对进度、shelfSync、程序文件命令 | x64 Release 自包含 | Release 演示库 CBZ 翻页、设备信任恢复、Apple 两样本、真实 MobileHost，双向文件与配对互通，读取 Android 加密 ZIP 及增量记录 | Windows 主机运行 | UI、排序、旧编码、数据库、联网策略原生。交换仅写新副本 |
| Android | CBZ、元数据、封面、搜索、语言、目录、CRC、交换、进度 | JNI | ComicArchive、Sources、Components、Book、Narrow、Catalog、Transfer、Vault、LanSync、阅读器复用句柄 | ARM64 / x86_64，Debug APK 及仪器包 | 新 APK 冷启动并加载 JNI。Android 14 x86_64 正式模块 4 项通过，另通过配对进度和加密交换测试。另通过手动和前台自动同步、复用读页、Apple fixture。account-77 新样本在 JVM + JNI 验证 | 未测 | Compose、手势、排名、账号、逐页续传、SHA-256、SQLite 原生。未实测在线请求与正式 UI 全流程 |
| HarmonyOS | ZIP 解压与 CRC、元数据、搜索、语言、交换 | N-API + ArkTS | ImportService、BookWorker、LibraryModel、BackupFiles | ARM64 .so、entry CompileArkTS | Windows 同源 N-API、ArkTS 交换逻辑及Apple 样本及加密封装主机验证通过。无系统镜像 | 未测 | 授权和挂载、索引、封面解码、加密、恢复策略原生。待设备加载验证 |
| Apple | ABI 1、解压、CRC、元数据、搜索、续传、交换 | AppleCore.swift | CBZ 导入、挂载阅读、手动交换、WindowsPeer 单本 shelfSync | Mac 已有构建记录 | Mac 模拟器记录见 [CORE_APPLE.md](CORE_APPLE.md) | 未测 | Swift 句柄、目录、排序及界面保留。待 Mac 以 654949c 或更高版本重建复验 |

Android 14 经 adb reverse 连接隔离 Windows 服务，验证离线冲突、回读、收藏增删和解绑。自动同步限启用后的前台事件。无真实 Wi-Fi、真机或发布回归。
