# 构建与测试 · Building and testing

**18+**　仅限年满 18 周岁的成年人使用和观看。Only adults aged 18 or older may use the software and view its content.

[中文说明](../README.md) · [English README](../README.en.md)

## 环境 · Requirements

| 工具 / Tool | 用途 / Purpose |
| --- | --- |
| Windows x64 | WPF、系统托盘和内置 SQLite / WPF, tray and Windows SQLite |
| [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | 编译应用与测试 / Builds the app and checks |
| [PowerShell 7](https://github.com/PowerShell/PowerShell/releases) | 运行脚本 / Runs the build scripts |
| [Go 1.27.5](https://go.dev/dl/) | 按 `WebBuild/go.mod` 用 esbuild 打包手机网页 / Bundles the mobile web client with esbuild |
| [Rust stable MSVC x64](https://www.rust-lang.org/tools/install), Cargo | 生成并测试原生图像模块。此版使用 Rust 1.101.0 / Builds and tests the native decoder. This build used Rust 1.101.0 |
| MSVC x64 C++ Build Tools, Windows SDK | 编译 libwebp 并链接 DLL / Compiles libwebp and links the DLL |

在 Windows 的 PowerShell 7 中运行。首次构建需要联网还原 NuGet、Go 与 Cargo 依赖，也可使用已准备好的本地包缓存。构建无需站点账号或 API Key。请勿将凭据写入源码或构建参数。

Run in PowerShell 7 on Windows. The first build needs NuGet, Go and Cargo dependencies, either from the network or from prepared local caches. No website account or API key is needed. Keep credentials out of source and build arguments.

```powershell
# From this source folder / 在此版源码目录运行
dotnet --version
go version
rustc --version
cargo --version
pwsh -File .\Build.ps1
```

输出在 `dist\NHShelf-5.8.0-LAN\`。先运行其中的 `Demo.cmd` 使用独立演示书库。正常启动 `NHShelf.exe` 会打开本机正式资料。

The output is in `dist\NHShelf-5.8.0-LAN\`. Run `Demo.cmd` there to try the separate demo profile. Launching `NHShelf.exe` normally opens your main profile.

`Build.ps1` 依照 `Native/Cargo.lock` 构建 x64 DLL，并将散列写入应用元数据。直接运行 `dotnet build Checks -c Release` 也可以调试托管回退路径。只有先生成 `.build/native/nhshelf_pixels.dll`，再构建应用，才会启用匹配的模块。请始终分发完整目录。

`Build.ps1` builds the x64 DLL using `Native/Cargo.lock` and records its hash in the host. A clean `dotnet build Checks -c Release` also works without Rust for testing the fallback. To enable acceleration, build `.build/native/nhshelf_pixels.dll` before building the host. Distribute the entire directory.

## 自检与打包 · Checks and packaging

图标源文件位于 `App/Branding`。如果替换两张 1024 × 1024 的 PNG，请先清理附带的个人元数据，再运行 `pwsh -File .\MakeIcon.ps1` 重新生成两套 ICO 和网页图标。常规构建直接使用仓库内已生成的文件。

The two 1024 × 1024 masters live in `App/Branding`. Strip private metadata from replacement PNGs and run `pwsh -File .\MakeIcon.ps1` to regenerate both ICOs and web images. Normal builds use the committed assets.

```powershell
# Quick check of the published executable / 成品快速自检
pwsh -File .\Build.ps1 -Smoke

# Desktop checks with fixtures, local loopback and the executable smoke test
# 用临时数据运行桌面、回环网络和成品自检
pwsh -File .\Build.ps1 -Tests

# Six themes, light and dark, four sizes / 六款主题的明暗及尺寸检查
pwsh -File .\Build.ps1 -ThemeMatrix

# Package the tested default build / 打包已验证的默认构建
pwsh -File .\Pack.ps1

# ZIP and per-user Setup in one run, in place of the ZIP-only command
# 同时生成 ZIP 与安装包时，改用下面这一条
pwsh -File .\Pack.ps1 -Compiler 'C:\Tools\Inno\ISCC.exe'
```

安装包使用 [Inno Setup 7](https://jrsoftware.org/isdl.php) 的 `ISCC.exe`，包含简体中文和英文界面。脚本在编译前核对 `Installer.iss` 和 ZIP 的文件清单，两个包及解压后的所有分发文件均记录 SHA-256。

For the installer, use Inno Setup 7 with the Simplified Chinese translation installed. The script compares the installer file list with the ZIP payload and hashes both packages and every file in the payload.

- 在可用的 Windows 桌面会话中运行界面测试。日志与截图写入 `verification/`，不加入分发包。打包脚本使用固定文件清单，生成 ZIP 和 `SHA256SUMS.txt`，已有同名文件时停止。多次打包前请先移走旧的分发文件。
- Run UI checks in a Windows desktop session. Logs and screenshots under `verification/` stay outside the package. `Pack.ps1` uses an explicit file list and writes a ZIP and `SHA256SUMS.txt`. Move previous archives and checksum files out of `dist/` before packaging again.
- `-BrowserTests` 另需 Node.js、Playwright 和相应浏览器。可选的 `-Compatibility` 需要旧版程序集。二者均不属于默认构建。／ Optional `-BrowserTests` requires Node.js, Playwright and browser binaries. Optional `-Compatibility` requires historical builds. Neither runs by default.

推荐在独立的 Windows 桌面运行窗口测试，避免原生菜单和对话框出现在工作桌面。脚本在启动和测试进程内各校验一次桌面名称，无法隔离就停止。先构建测试程序，再运行所需的测试组。

```powershell
dotnet build Checks -c Release
pwsh -File .\Checks\PrivateDesktop.ps1 -Task Suites -Suites 'themes,covers,visuals,theme-layout' -Report review
```

`covers` 检查六套主题下五档封面、切换视图、滚动和保存失败回退。`themes` 检查换肤、滚动锚点、设置和持久化。`visuals` 检查交互、折射像素与阅读器，并用 WPF 的渲染结果记录操作。截图在 `verification/screens`，动效帧在 `verification/frames`。在示例书库完成 `themes` 后，可用 `verification/samples` 中的 12 张预览更新 `App/Scenes/Samples` 并重新构建。

Use the isolated runner above for window tests. It creates a private Win32 desktop, verifies it before opening windows and never switches the interactive desktop. The captures only show offline fixtures. The compatibility suite can use `NHSHELF_561_DLL`, `NHSHELF_560_DLL`, `NHSHELF_550_DLL` and `NHSHELF_543_DLL` to test older releases. The base compatibility fixtures require the 4.5 assembly. Real notification-area integration requires an interactive Windows shell.

<a id="gallery"></a>
## 离线主题对照 · Offline theme gallery

在默认明暗对比度且启用 Windows 窗口动画的环境下，先运行上方的 `themes,covers,visuals,theme-layout` 四组检查。要在本地查看 96 张主题截图、65 张封面尺寸截图和八段交互回放，可用 Node.js 将时间戳写入独立预览页。回放使用离线示例书库的 WPF 采样帧，不能用作帧率基准。客户端本身不依赖此网页。

```powershell
node Checks/ThemeGallery.cjs --build-only
# Optional validation with Playwright and Chrome in the private desktop
pwsh -File .\Checks\PrivateDesktop.ps1 -Task Gallery -Report gallery
```

打开 `verification/主题对照.html` 或 `verification/封面大小对照.html`。如需复制预览页，请保留 `verification/gallery-files.json` 中所有文件的相对路径。照片取景与许可详见[来源说明](THIRD-PARTY.md)。

Run the four isolated suites above with Windows animations enabled and High Contrast off. The Node.js builder embeds capture times and validates the asset list. Open `verification/主题对照.html` for the themes and motion or `verification/封面大小对照.html` for five cover sizes. To move the gallery, retain all relative paths from `verification/gallery-files.json`. The native app does not depend on the gallery. Check [photo permissions](THIRD-PARTY.md) before sharing.

## 安装包验证 · Installer checks

`pwsh -File .\Checks\PrivateDesktop.ps1 -Task Installer -Report setup` 使用 `dist` 中的安装包和 SHA-256 清单，在测试目录静默安装、覆盖安装、自检并卸载。只在没有安装过该版本的测试用户环境运行。检查会短暂注册当前用户的卸载信息，禁止创建快捷方式，并保留一个用于验证的自建文件。

The installer test requires an account without an existing Setup registration for this product. It verifies the release hash, installs into a temporary folder with shortcuts disabled, compares every file with the portable build, reinstalls in English and runs the installed app's self-check. It uninstalls the test copy and checks that a user-created marker remains.

## 源码位置 · Source map

| 路径 / Path | 内容 / Contents |
| --- | --- |
| `App/UI` | 桌面界面、导航、阅读器 / WPF screens, navigation and reader |
| `App/Core` | 目录、媒体、压缩包、演示样本 / Catalog, media, archives and demo samples |
| `App/Bookshelf` | 书库、进度、系列、队列 / Storage, progress, series and queue |
| `App/Mobile` | 局域网服务与手机界面 / LAN host and mobile web client |
| `WebBuild` | 前端打包 / Asset bundling |
| `Checks` | 模拟数据验证 / Fixture-based checks |

## Shared Rust Core

Windows Build.ps1 调用 Native/Build.ps1 生成两个 DLL。移动端从仓库根运行以下适用命令，先为 Rust 安装对应目标，并设置 NDK 或 OpenHarmony native SDK 路径。Apple 在 Mac 的 iOS 目录先执行 bash Scripts/apple-core.sh，再按 [Xcode 指南](../iOS/Docs/BUILD.zh-CN.md) 构建。

    ./Core/BuildMobile.ps1 -AndroidNdk $env:ANDROID_NDK_HOME
    ./Core/BuildMobile.ps1 -AndroidNdk $env:ANDROID_NDK_HOME -AndroidAbi x86_64
    ./Core/BuildMobile.ps1 -OhosNative $env:OHOS_NATIVE

Android 目标为 aarch64-linux-android、x86_64-linux-android，鸿蒙为 aarch64-unknown-linux-ohos。详见 [Android](../Android/README.md)、[HarmonyOS](../HarmonyOS/BUILD.md) 和 [公共接口](CORE.md)。

## Windows 6.0 WinUI 3

Use a clean x64 checkout with Windows SDK 26100 and .NET 10. Follow Native/Build.ps1 to build the two Rust libraries. Copy nhshelf_core.dll and nhshelf_pixels.dll into Core/target/release. Use PowerShell 7 to run Pack6.ps1 with -Compiler pointing to Inno Setup ISCC.exe and -Crt pointing to the x64 Microsoft Visual C++ redistributable CRT folder. Outputs are in dist6. The older App and Pack.ps1 instructions describe the 5.x WPF client.
