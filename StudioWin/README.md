# NHShelf · Windows 交互样机

在 WinUI3 工作树运行以下命令（Windows x64、.NET 10 SDK、Windows SDK 26100、Rust MSVC 及 C++ 构建工具）。

    cargo build --manifest-path Core/Cargo.toml --release --locked
    dotnet publish StudioWin -c Release -o ../../Preview/WinUI3/$(git rev-parse --short HEAD)

双击输出的 NHShelf.exe。程序向上查找 UI-Reference/Samples，需保留公共工作区目录关系。所有交互状态仅在内存内。--probe 会走固定的窗口交互流程，在程序旁 test 下写整窗 PNG 和 log.txt，随后退出。--visual 在屏幕外生成十二张界面截图及 visual.txt。测试参数不激活前台窗口。默认启动不执行测试。

- Ctrl+F 聚焦搜索，输入编号直达详情。Alt+左、鼠标后退键逐层返回。F5 保留查询。Ctrl 点击和 Shift 点击多选，Esc 清空。右键可直接入队。
- 设置切换外观。详情关注作者，发现页查看关注作品。书库只表示本机副本，入队不产生副本。每本可阅读八页由 WinUI 绘制的合成样页。预览不改进度，点击“从此页开始阅读”才记录。复制链接使用样本 URI，未注册系统协议。
- 独立 WinUI 3 控件树，复用现有旗帜资源和 Rust JSON ABI。窗口按 48 MiB 解码像素预算淘汰最久未用的位图。尺寸取实际 DIP × DPI 档位，最高为样本原宽 420。opened 为 SetSourceAsync 成功次数，hits 为已有合适位图重新赋给视图的次数。预算不含显存、控件及解码中间缓冲。Rust 返回的 more 在离线全集无需分页。
- 迁移时应拆出正式 C# 标题解析、队列文件处理和网络层，补齐 DLL 校验、远程缓存隔离、阅读解码、真实账户及同步、下载持久化、推荐、本地导入、更新签名和辅助功能。未引用 WPF。直接 NuGet 依赖仅 Microsoft.WindowsAppSDK，运行库随程序分发，Rust 许可见 Core/NOTICE.md。

--motion 在屏幕外验证导航、返回锚点、快速切换、滚动和缓存预算，记录 test/motion.txt。handler 从卡片命令入口计到同步处理结束，rendering 到下一个 CompositionTarget.Rendering 回调，不能当作显示器呈现时间。--record 单独录制自己的离屏窗口到 test/frames，请预留 2 GB 临时空间，不用于计时。所有测试参数忽略物理 Ctrl 和 Shift 键状态。

## 独立阅读视图接入点

保留 Main.xaml.cs 的 Read 和 Preview.cs 的缩略图点击入口。整合时在 Reader(int page, bool reading) 处转交独立视图，传入当前作品 ID、从 1 开始的页码、阅读或预览模式及页面数据源。Read 使用 LastPage，缩略图使用所选页码。

独立视图需回传开始阅读、阅读进度和关闭事件。仅正式阅读更新对应作品的历史与 LastPage，预览不写进度。关闭时恢复原详情的滚动位置和入口焦点，保留列表返回栈。正式页数由数据源提供，勿沿用演示的 SampleCount。

## 品牌与切页验证

程序图标取自 App/Native.ico。标题栏 Native.png 和 NativeDark.png 是两份原 ICO 内的 96 像素 PNG 帧，未重新绘制。窗口随主题加载对应 ICO。未来接入托盘时复用这两份随程序分发的 ICO，快捷方式指向 NHShelf.exe 的图标索引 0，安装器使用 App/Native.ico。

使用 --record --navigation 在离屏窗口执行导航、标签及筛选检查，请预留 3 GB。test/navigation.csv 记录 Rendering 回调时列表容器与图片源的状态，实际像素另见 test/frames。开头先将列表瞬移 2200 DIP，再切换导航。历史初始为空。标签悬停通过原生 PointerOver 状态模拟，焦点通过 Focus(Keyboard) 设置，标签点击使用自动化 Invoke。导航测试设置侧栏选中项并调用与 ItemInvoked 相同的 SelectPage 入口。
