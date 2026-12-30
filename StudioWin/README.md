# NHShelf · Windows 交互样机

在 WinUI3 工作树运行以下命令（Windows x64、.NET 10 SDK、Windows SDK 26100、Rust MSVC 及 C++ 构建工具）。

    cargo build --manifest-path Core/Cargo.toml --release --locked
    dotnet publish StudioWin -c Release -o ../../Preview/WinUI3/$(git rev-parse --short HEAD)

双击输出的 NHShelf.exe。程序向上查找 UI-Reference/Samples，需保留公共工作区目录关系。所有交互状态仅在内存内。--probe 会走固定的窗口交互流程，在程序旁 test 下写整窗 PNG 和 log.txt，随后退出。--visual 在屏幕外生成十二张界面截图及 visual.txt。测试参数不激活前台窗口。默认启动不执行测试。

- Ctrl+F 聚焦搜索，输入编号直达详情。Alt+左、鼠标后退键逐层返回。F5 保留查询。Ctrl 点击和 Shift 点击多选，Esc 清空。右键可直接入队。
- 设置切换外观。详情关注作者，发现页查看关注作品。书库只表示本机副本，入队不产生副本。每本可阅读八页由 WinUI 绘制的合成样页。预览不改进度，点击“从此页开始阅读”才记录。复制链接使用样本 URI，未注册系统协议。
- 独立 WinUI 3 控件树，复用现有旗帜资源和 Rust JSON ABI。每本最多持有一个 272 像素宽的 BitmapImage，仅适合有限样本。opened 统计成功的 SetSourceAsync，hits 是属性缓存命中，包含重复绑定，不能等同 GPU 上传或底层解码事件。Rust 返回的 more 在离线全集无需分页。
- 迁移时应拆出正式 C# 标题解析、队列文件处理和网络层，补齐 DLL 校验、像素预算缓存、阅读解码、真实账户及同步、下载持久化、推荐、本地导入、更新签名和辅助功能。未引用 WPF。直接 NuGet 依赖仅 Microsoft.WindowsAppSDK，运行库随程序分发，Rust 许可见 Core/NOTICE.md。
