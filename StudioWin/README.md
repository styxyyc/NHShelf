# NHShelf Windows 6.0 · 在线集成体验版

双击 NHShelf.exe。初次使用可匿名浏览，左下角“账户”或“设置”可登录。仅验证本开发版自行保存的密钥，不导入 5.8 的账号、正式数据或旧体验版的无归属进度。

## 账户与书架

- 输入网站 API Key 验证身份。添加另一个账号后可在账户框中选择已保存账号。下次启动验证上次活动账号，失败时可继续匿名浏览并从账户重新登录。退出时删除本机当前账号密钥，网站上的密钥不变。
- 在收藏页用顶栏搜索网站收藏。分页滚动和“加载更多”按需读取，语言筛选针对已载入内容。启动后先更新第一页，使用“同步全部收藏”读取完整集合，点击停止可中断。仅在核对完整列表后清理已不在网站的旧成员。批量写入按站点额度排队，取消选择可停止后续请求，已提交项等待确认。
- 发现页“关注作者”按网站作者 ID 管理，点击姓名浏览其作品。多作者可单独关注。历史支持继续阅读、当前页、最远页、读完标记及右键删除。清除历史同时重置对应阅读进度，不删除原始漫画。
- 探索使用 nh_discovery rank。收藏、阅读达到四分之一的最近 40 本在线作品、最近 80 项推荐反馈参与排序。详情更多菜单与探索右键可给出或撤销反馈，重新进入探索生效。匿名和各账号独立保存。
- %LOCALAPPDATA%/NHShelf.WinUI/winui-v1.sqlite 存储身份、Windows 当前用户 DPAPI 加密的密钥和按身份分区的书架元数据。其他元数据与图片不加密。guest 与 account-<ID> 子目录各自保存阅读状态和缩略图。在线进度采用站点 ID、媒体标识和页数，本地归档沿用阅读器的文件键。位图预算 48 MiB，缩略图磁盘按最近使用时间定期清理至 256 MiB。

## 设置

侧栏“设置”按当前身份保存外观、封面尺寸、缓存上限及首次阅读默认值。已有阅读记录的作品优先使用原设置。下载页“更多操作”可直达下载设置。清理缩略图不会删除下载内容。

## 加密备份与本机恢复

登录后在设置底部选择“导出备份”，选择文件夹，单独妥善保存本次恢复码并确认。应用不保存恢复码，丢失后无法恢复。备份只包含当前账号已保存在本机的在线作品收藏和阅读进度。需要更完整的收藏时，请先在收藏页完成同步。不会包含账号凭据、本机漫画、下载队列或偏好设置。

在同一账号选择 .nhbackup 文件，输入对应恢复码并核对预览，确认后才合并。恢复只更新本机书架，后续官网同步仍以网站为准。缺少作品元数据的旧包只恢复本机已知作品。仅支持 NHSF1，最大 32 MiB。设备管理尚未开放。

## 操作与存储

- 工具栏“选择”可进入零选中状态。全选范围是已加载且符合筛选的列表和热门行，按作品编号去重。Ctrl 点选、Shift 范围选择、Esc 退出、右键下载保留。
- 在“相似作品”右侧使用“以此探索”。Alt+左或返回按钮恢复原详情及滚动位置。
- 标题栏文件按钮打开 CBZ/ZIP。阅读和预览图点击均进入独立阅读视图并更新进度。阅读器支持单页、双页、连续、缩放、跳页和方向切换。Esc 返回。
- “下载”页的“全部下载”和“暂停全部”不依赖选择，也不受当前筛选影响。首次接管旧版下载请求时保持暂停。下载完成后自动登记到该身份的书库。
- “书库”可添加本机 CBZ、图片 ZIP 或文件夹。顶栏按标题、文件名、作者或站点编号搜索。点击封面续读，右键移出只删除索引，保留文件和阅读进度。
- 下载接口及边界见 DOWNLOAD-HANDOFF.md，已接入逐页打包和授权整包下载。
- 仅显式 --demo 和离线测试模式依赖 UI-Reference/Samples。--online-check 在离屏窗口匿名访问目录并检查正式阅读链路，仅写程序旁 test，另需工作区的 Preview/WinUI3-Reader/Voyage.cbz。--controls-check 使用合成样本验证选择栏和本地阅读界面。

--profile-check 使用随机临时目录、合成身份和完全隔离的 HTTP 处理器测试账号与书架，不发站点请求。--images-check 仅匿名访问一页目录和四张缩略图，不打开个人数据目录。两者均使用不激活的离屏窗口，日志在程序旁 test。

## 构建

Windows x64、.NET 10、Windows SDK 26100、Rust MSVC。运行 Native/Build.ps1 后把 .build/native 下的 nhshelf_core.dll 与 nhshelf_pixels.dll 放入 Core/target/release，再执行 dotnet publish StudioWin -c Release -o ../../Preview/WinUI3/<提交号>。本轮沿用当前工作树的核心 DLL 和 4c16f0f 体验包的图像解码 DLL，未改动 Rust。依赖许可见 Core/NOTICE.md 与 Native/NOTICE.md。

## 模块交接

- 阅读器独立分支继续维护 StudioWin/Reader 下的 Archive.cs、Formats.cs、ReaderView.cs。ReaderView 构造函数新增可选首次阅读默认值。Reader/READER-HANDOFF.md 记录当时的独立版，示例 Host.cs、sample.py 不参与集成。后续阅读器只交付核心增量，入口变更请在交接中说明。
- prototype/winui3 维护 ReaderHost.cs、Main.xaml、Main.xaml.cs、Navigation.cs、Preview.cs、Probe.cs、工程文件和在线数据源。ReaderHost 负责 AppWindow、IPageSource、1 起始的页码、ProgressChanged、ReturnRequested、Dispose 和主窗口快捷键。勿从独立分支整文件覆盖公共入口。
- 后续体验项包括实际网络下首帧封面和详情进入、退出时序，暂不继续调动画参数。

## 品牌与切页验证

程序图标取自 App/Native.ico。标题栏 Native.png 和 NativeDark.png 是两份原 ICO 内的 96 像素 PNG 帧，未重新绘制。窗口随主题加载对应 ICO。未来接入托盘时复用这两份随程序分发的 ICO，快捷方式指向 NHShelf.exe 的图标索引 0，安装器使用 App/Native.ico。

使用 --record --navigation 在离屏窗口执行导航、标签及筛选检查，请预留 3 GB。test/navigation.csv 记录 Rendering 回调时列表容器与图片源的状态，实际像素另见 test/frames。开头先将列表瞬移 2200 DIP，再切换导航。历史初始为空。标签悬停通过原生 PointerOver 状态模拟，焦点通过 Focus(Keyboard) 设置，标签点击使用自动化 Invoke。导航测试设置侧栏选中项并调用与 ItemInvoked 相同的 SelectPage 入口。
