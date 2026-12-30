# Windows 6.0 下载交接

基线为 prototype/winui3 的 763676f。合并 feature/winui3-downloads 整个分支。主窗口导航和提交接线在 c38ad3f，离屏检查另涉及 Online.cs 和 Probe.cs。稀疏检出需包含 StudioWin 和 DownloadChecks。仓库忽略 downloads/，新增源文件注意显式跟踪。

## 使用与数据

线上列表、详情、批量操作继续调用 IDownloadSubmission.Submit。默认自动开始，两本并发，每本两张图片并发。顶部全部下载与暂停全部始终作用于整队，包括筛选外的作品。暂停全部期间新任务也暂停。失败需单独重试。扩展选择支持 Ctrl、Shift，右键已选行操作选中组。取消和清除记录均不删除已输出的 CBZ。

任务、设置和完成路径原子写入 %LOCALAPPDATA%\NHShelf.WinUI\Downloads6\queue.json。首次只读导入主工程 downloads.json，历史请求置为暂停以免自动发起网络请求。默认输出在 Downloads6\Files。每个任务使用输出目录下 .nh-cache\任务标识 暂存已完成页。运行中的任务下次启动自动恢复，手动暂停保留。切换目录后旧缓存不会迁移。取消和异常退出可能留下缓存，未做目录扫描清理。

更多操作中的下载设置由 Main.EditDownloads 展示，主设置页可直接复用。支持绝对路径、作品及图片并发 1–4、自动启动、编号或作者命名、同名校验复用或保留副本、逐页网络重试及 metadata.json。两种模式均输出 CBZ。按编号去重队列，仅核对当前命名的确切目标，未扫描其他文件名。重复下载前需移除已完成记录。已有文件校验失败时可启用保留两份。

## 接口与复用

- StudioWin/Downloads/Queue.cs 实现队列。DownloadQueue.Completed 在工作线程提供 DownloadResult(Path, Metadata)，Metadata 是 NativeShelf.Core.Book。书库可订阅并按编号及路径幂等入库，UI 更新切回 DispatcherQueue。重启补录可读取 Jobs 中 Completed 的 File 和 Metadata。当前只有应用内提示，未写入书库。
- 逐页使用主工程 OnlineCatalog.ApiClient.Details 和 Media，复用 Core.Book.Validate。Transfer.cs 迁移 App/Bookshelf/Engine.Book 的页缓存、Format、压缩及 QueueFiles.Available。ArchiveCheck.cs 提取 Packages 与 ArchiveReader 的校验部分，依赖 Rust nh_crc32。未迁移 WPF、旧书库数据库、系列智能推断及其自定义模板。
- 直接链接 5.8 的 PackageStream.cs 和 PackageMeter.cs。官网整包由主工程 Catalog.Download 申请，沿用强 ETag、If-Range、Rust nh_range_matches 和一次断流重连。基线未接通账号时开关禁用，使用逐页路径。未引入新凭据系统。签名地址不落盘，整包手动暂停或重启后需重新申请，原始 CBZ 不注入元数据。整包显示字节进度，校验完才标记全部页数。未迁移旧版整包申请历史限额调度，接通账号后需联调服务限流。
- 逐页进度以完成页计速，缓存只复用完整页。打开 CBZ 依赖系统文件关联。未做多实例同时写同一队列协调。

## 验证

使用基线相同的 Core/target/release 两个 Rust DLL。运行 dotnet run --project DownloadChecks -p:UseSharedCompilation=false。临时目录和回环 HTTP 源覆盖暂停、重新构造队列恢复、并发等待、去重、取消、重试、断流续传、损坏拒绝、路径和副本保护。重启验证为同进程销毁并重新加载持久化队列。

运行 NHShelf.exe --download-check 使用隐藏离屏窗口、合成任务及临时目录，结果在程序旁 test/download-check.txt。覆盖空队列禁用、无选择全部下载、多选、筛选后全局暂停及继续。未调用真实账号或公网下载，未操作个人漫画目录，未验证系统文件关联及真实键鼠交互。
