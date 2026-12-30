# Windows 6.0 本地阅读 · feature/winui3-reader

基线 1e0cbc0。仅在独立树开发。先合入 Reader 下的源和视图，再手动对照 Host.cs 与公共入口提交。主会话有自己的过渡和导航修改，不要覆盖其文件。

- Reader/Archive.cs 实现 IPageSource，ReadAsync 接受 1 起始页。nh_open / nh_count / nh_get / nh_close 复用排序、解压、CRC 和同一文件句柄。锁内复制借用缓冲区，UI 不直接持有指针。Formats.cs 源自 5.8 PageDecoder.Select，符合条件的大图走 Rust Pixels，其余走 Windows BitmapDecoder。超大图系统路径按约 1200 万像素缩放。WebP、AVIF 受系统解码器影响，未验证，GIF 不播放动画。
- ReaderView(AppWindow, IPageSource, progressFile) 挂到根 Grid。Show(页码)、Jump、ProgressChanged(Position)、ReturnRequested、Dispose。关闭窗口也要 Dispose。每个实例占用自己的来源。Host.cs 提供 OpenArchive 和 CloseReader。进入时隐藏 Bar、Nav 和暂停主快捷键，返回后重用原界面。测试入口依赖现有 Probe.cs 的 Shot 和 output，正式集成时可拆出 CheckReader。
- App/UI/Reader.cs、ReaderLayout.cs 对照 5.8 的单页、双页、Strip、适合宽度、左右方向和按页预读。缓存同页共享任务，最多并行两次解码，默认相邻两页，反向复用。保留 SoftwareBitmap 与显示源共同生命周期，否则复用可能导致 XAML 崩溃。连续布局按当前页加视口准备后续图，未解码页暂估高宽比。
- 点击左右翻页、中间切工具栏。滚轮先滚长页再翻页，Ctrl+滚轮缩放，左键拖动。方向键、Space、PgUp/Dn、Home/End、加减和 0、M 模式、R 方向、H 工具栏、G 跳页、F11、Esc。进度条和页码输入可跳转。
- nh_progress 维护最远页。文件路径、大小和写入时间哈希作为演示键，数据在 %LOCALAPPDATA%/NHShelf.ReaderPreview/progress，500 ms 合并保存，关闭立即写。非正式书库 ID。正式接入时由主端提供已授权的来源、独立进度读写与隐私策略。未接入在线鉴权、正式数据库、跨设备同步、5.8 缩略图总览 T、ComicInfo 关联和完整阅读偏好。双页进度目前记录起页。
- 体验版需保留工作区 UI-Reference/Samples 和 Preview/WinUI3-Reader/Voyage.cbz。顶栏打开 CBZ 支持选择 CBZ/ZIP。试读、详情和页预览均指向同一 36 页示例，并非当前在线作品。生成样本用 Reader/sample.py 加输出路径。
- 构建需在当前树 Core/target/release 放 x64 nhshelf_core.dll 与 nhshelf_pixels.dll。本轮分别复用 WinUI 原型和 5.8 Release 现有 DLL。StudioWin 目录 dotnet publish -c Release -o ../../../Preview/WinUI3-Reader/<短提交>。--reader-check 离屏检查，追加 --strip-only 仅复测连续页。测试进度仅写输出目录 test。点击、键盘、滚轮和拖动验证调用处理函数，不注入物理输入。全屏截图在隐藏窗口切换 FullScreen 后用 RenderTargetBitmap 生成。真鼠标、文件选择器、跨屏 DPI 和实际前台全屏仍需体验。
