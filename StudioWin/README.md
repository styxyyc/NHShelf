# NHShelf Windows 6.0 · 在线集成体验版

双击 NHShelf.exe 默认匿名连接站点 v2 接口，不读取正式账户或 5.8 数据库。网络必须可用。发现、热门、关键词、编号、标签、作者、随机、详情、预览和内页来自在线服务。发现和搜索在滚动到底部时补页，也可点击“加载更多”。语言筛选针对已载入的内容。收藏、关注和历史列表只存在于本次运行。封面缓存预算 48 MiB，分页预取继续使用 nh_discovery。探索使用 rank，结合起点特征、关联作品、热门和当前列表的候选项，暂未迁移正式用户画像。

## 操作与存储

- 工具栏“选择”可进入零选中状态。全选范围是已加载且符合筛选的列表和热门行，按作品编号去重。Ctrl 点选、Shift 范围选择、Esc 退出、右键下载保留。
- 在“相似作品”右侧使用“以此探索”。Alt+左或返回按钮恢复原详情及滚动位置。
- 标题栏文件按钮打开 CBZ/ZIP。阅读和预览图点击均进入独立阅读视图并更新进度。阅读器支持单页、双页、连续、缩放、跳页和方向切换。Esc 返回。
- %LOCALAPPDATA%/NHShelf.WinUI/progress 保存阅读位置。downloads.json 保存下载意图，包含编号、标题、缩略图路径、页数及 AutoStart。尚未传输文件。删除这两类数据前先关闭应用。
- 仅显式 --demo 和离线测试模式依赖 UI-Reference/Samples。--online-check 在离屏窗口匿名访问目录并检查正式阅读链路，仅写程序旁 test，另需工作区的 Preview/WinUI3-Reader/Voyage.cbz。--controls-check 使用合成样本验证选择栏和本地阅读界面。

## 构建

Windows x64、.NET 10、Windows SDK 26100、Rust MSVC。运行 Native/Build.ps1 后把 .build/native 下的 nhshelf_core.dll 与 nhshelf_pixels.dll 放入 Core/target/release，再执行 dotnet publish StudioWin -c Release -o ../../Preview/WinUI3/<提交号>。本轮沿用当前工作树的核心 DLL 和 4c16f0f 体验包的图像解码 DLL，未改动 Rust。依赖许可见 Core/NOTICE.md 与 Native/NOTICE.md。

## 模块交接

- 阅读器独立分支继续维护 StudioWin/Reader 下的 Archive.cs、Formats.cs、ReaderView.cs。此三份文件按 4c16f0f 原样接入。Reader/READER-HANDOFF.md 记录当时的独立版，示例 Host.cs、sample.py 不参与集成。后续阅读器只交付核心增量，入口变更请在交接中说明。
- prototype/winui3 维护 ReaderHost.cs、Main.xaml、Main.xaml.cs、Navigation.cs、Preview.cs、Probe.cs、工程文件和在线数据源。ReaderHost 负责 AppWindow、IPageSource、1 起始的页码、ProgressChanged、ReturnRequested、Dispose 和主窗口快捷键。勿从独立分支整文件覆盖公共入口。
- 下载会话可在独立目录实现 IDownloadSubmission，替换 DownloadInbox 并接管持久化意图。以站点 ID 去重，AutoStart 默认开启。接入时先确认引擎接收再移除意图，下载页统一订阅状态并提供开始、暂停、继续和失败重试。所有入口共用 Main.Enqueue。
- 后续体验项包括实际网络下首帧封面和详情进入、退出时序，暂不继续调动画参数。

## 品牌与切页验证

程序图标取自 App/Native.ico。标题栏 Native.png 和 NativeDark.png 是两份原 ICO 内的 96 像素 PNG 帧，未重新绘制。窗口随主题加载对应 ICO。未来接入托盘时复用这两份随程序分发的 ICO，快捷方式指向 NHShelf.exe 的图标索引 0，安装器使用 App/Native.ico。

使用 --record --navigation 在离屏窗口执行导航、标签及筛选检查，请预留 3 GB。test/navigation.csv 记录 Rendering 回调时列表容器与图片源的状态，实际像素另见 test/frames。开头先将列表瞬移 2200 DIP，再切换导航。历史初始为空。标签悬停通过原生 PointerOver 状态模拟，焦点通过 Focus(Keyboard) 设置，标签点击使用自动化 Invoke。导航测试设置侧栏选中项并调用与 ItemInvoked 相同的 SelectPage 入口。
