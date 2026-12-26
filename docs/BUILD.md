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

在 Windows 的 PowerShell 7 中运行。首次构建需要联网还原 NuGet 与 Go 依赖，也可使用已准备好的本地包缓存。构建无需站点账号或 API Key。请勿将凭据写入源码或构建参数。

Run in PowerShell 7 on Windows. The first build needs NuGet and Go modules, either from the network or from prepared local caches. No website account or API key is needed. Keep credentials out of source and build arguments.

```powershell
git clone https://github.com/styxyyc/NHShelf.git
Set-Location NHShelf
dotnet --version
go version
pwsh -File .\Build.ps1
```

输出在 `dist\NHShelf-5.4.3-LAN\`。先运行其中的 `Demo.cmd` 使用独立演示书库。正常启动 `NHShelf.exe` 会打开本机正式资料。

The output is in `dist\NHShelf-5.4.3-LAN\`. Run `Demo.cmd` there to try the separate demo profile. Launching `NHShelf.exe` normally opens your main profile.

## 自检与打包 · Checks and packaging

图标源文件位于 `App/Branding`。如果替换两张 1024 × 1024 的 PNG，请先清理附带的个人元数据，再运行 `pwsh -File .\MakeIcon.ps1` 重新生成两套 ICO 和网页图标。常规构建直接使用仓库内已生成的文件。

The two 1024 × 1024 masters live in `App/Branding`. Strip private metadata from replacement PNGs and run `pwsh -File .\MakeIcon.ps1` to regenerate both ICOs and web images. Normal builds use the committed assets.

```powershell
# Quick check of the published executable / 成品快速自检
pwsh -File .\Build.ps1 -Smoke

# Desktop checks with fixtures, local loopback and the executable smoke test
# 用临时数据运行桌面、回环网络和成品自检
pwsh -File .\Build.ps1 -Tests

# Package the tested default build / 打包已验证的默认构建
pwsh -File .\Pack.ps1
```

- 在可用的 Windows 桌面会话中运行界面测试。日志与截图写入 `verification/`，不加入分发包。打包脚本使用固定文件清单，生成 ZIP 和 `SHA256SUMS.txt`，已有同名文件时停止。多次打包前请先移走旧的分发文件。
- Run UI checks in a Windows desktop session. Logs and screenshots under `verification/` stay outside the package. `Pack.ps1` uses an explicit file list and writes a ZIP and `SHA256SUMS.txt`. Move previous archives and checksum files out of `dist/` before packaging again.
- `-BrowserTests` 另需 Node.js、Playwright 和相应浏览器。可选的 `-Compatibility` 需要旧版程序集。二者均不属于默认构建。／ Optional `-BrowserTests` requires Node.js, Playwright and browser binaries. Optional `-Compatibility` requires historical builds. Neither runs by default.

## 源码位置 · Source map

| 路径 / Path | 内容 / Contents |
| --- | --- |
| `App/UI` | 桌面界面、导航、阅读器 / WPF screens, navigation and reader |
| `App/Core` | 目录、媒体、压缩包、演示样本 / Catalog, media, archives and demo samples |
| `App/Bookshelf` | 书库、进度、系列、队列 / Storage, progress, series and queue |
| `App/Mobile` | 局域网服务与手机界面 / LAN host and mobile web client |
| `WebBuild` | 前端打包 / Asset bundling |
| `Checks` | 模拟数据验证 / Fixture-based checks |
