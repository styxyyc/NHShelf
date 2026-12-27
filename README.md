<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="App/Branding/mark-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="App/Branding/mark-light.png">
    <img src="App/Branding/mark-light.png" width="76" height="76" alt="NHShelf">
  </picture>
</p>

<h1 align="center">NHShelf</h1>
<p align="center"><strong>Windows、iOS 与 iPadOS 原生漫画阅读器</strong><br>找书、整理书库，从上次读到的那一页继续。</p>
<p align="center"><b>简体中文</b> · <a href="README.en.md">English</a> · <a href="docs/GUIDE.zh-CN.md">Windows 使用说明</a> · <a href="https://github.com/styxyyc/NHShelf/blob/main/iOS/Docs/GUIDE.zh-CN.md">iOS 使用说明</a></p>

> [!WARNING]
> **18+｜仅限年满 18 周岁的成年人使用和观看。**
> 本项目可访问成人内容。未满 18 周岁者禁止下载、安装、使用本软件或查看下方预览及相关内容。所在地规定的最低年龄更高时，请遵守当地要求。不符合条件请立即离开。

## 选择版本

| 平台 | 发布与下载 | 使用与开发 |
| --- | --- | --- |
| Windows x64 | [v5.6.2 · 安装包与免安装 ZIP](https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2) | [使用说明](docs/GUIDE.zh-CN.md) · [从源码构建](docs/BUILD.md) |
| iOS 与 iPadOS | [1.5.0（6）· 未签名 IPA](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6) | [功能与截图](https://github.com/styxyyc/NHShelf/blob/main/iOS/README.md) · [重签、升级与操作](https://github.com/styxyyc/NHShelf/blob/main/iOS/Docs/GUIDE.zh-CN.md) · [构建](https://github.com/styxyyc/NHShelf/blob/main/iOS/Docs/BUILD.zh-CN.md) |

**移动版仅支持 iOS 27.0 或 iPadOS 27.0 及以上版本。IPA 未签名，不能直接安装，需要自行重签后侧载。** 更新前请备份书库并单独保存恢复码。要保留旧书库，请使用相同的应用标识和兼容的签名覆盖安装。

移动版可独立使用，首次启动进入离线演示书库。Windows 的「手机访问」通过浏览器配对到自己的电脑。两版使用简体中文界面。下文介绍 Windows 版，移动版请看 [iOS 快速入门](https://github.com/styxyyc/NHShelf/blob/main/iOS/README.md)。

## 工具用途与内容来源

**NHShelf 仅提供阅读和书库管理功能。项目不运营 nHentai，不参与站内作品的制作、上传、审核或发行，也不代表该网站或作品作者。**

- **本地阅读**　可以直接打开自己的 CBZ 和图片 ZIP。Windows 发布包不含第三方站点作品，离线演示使用程序生成的示例图。
- **在线浏览**　作为非官方客户端，NHShelf 按用户操作和设置向 nHentai 请求数据。在线目录、作品、封面和评论由第三方网站提供并管理。项目不运行公共漫画库或站点镜像。
- **局域网阅读**　仅在用户主动开启后，由用户自己的电脑向配对设备提供书库访问。

**免责声明**　NHShelf 独立开发，与 nHentai 无隶属或合作关系。作品及商标归各自权利人所有。下方截图仅用于说明界面和操作。请遵守所在地法律、站点条款和版权要求，仅访问、保存或分享有权使用的内容。软件按现状提供，无法保证第三方服务持续可用或数据始终完整。请备份重要文件。

桌面界面为**简体中文**，文档提供中文和英文两版。

## Windows x64 下载

**NHShelf 5.6.2**　[**下载安装包**](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64-Setup.exe)　·　[**下载免安装 ZIP**](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64.zip)　·　[源码 ZIP](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-Source.zip)　·　[SHA-256 校验和](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/SHA256SUMS.txt)

[本版更新说明](https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2)　·　[全部版本](https://github.com/styxyyc/NHShelf/releases)　·　[自行构建](docs/BUILD.md)

两种版本都带 .NET 运行时。安装包会添加开始菜单入口，可选桌面快捷方式。ZIP 完整解压后即可使用。两者共用当前 Windows 用户的正式书库。升级前请备份书库，并从托盘选择「退出并保存」。

## 5.6.2 · 启动与翻页

- ZIP 版请完整解压，保留主程序旁的 DLL、图标和许可文件。运行时组件随程序提供，启动时无需再解包。
- 本地 CBZ 或图片 ZIP 在单页和双页模式下，优先预读翻页方向的图片，反向保留一页。可在「设置 → 阅读预载页数」调整。在线预读的请求间隔和并发保持原样。
- 大图按格式选择解码方式。原尺寸 8 位 RGB PNG 和常规 WebP 可以直接写入阅读位图。特殊格式及解码失败时会自动回退。
- 海雾保留实时玻璃折射，指针附近按需重绘。连续调整窗口大小时会合并布局更新。

## 调整封面与切换主题

拖动作品区上方的「封面」滑块，或按住 `Ctrl` 滚动鼠标，可在迷你、较小、标准、较大、特大之间切换。单击尺寸名称或按 `Ctrl+0` 还原。列表也能调整。切换时会尽量保留当前作品和筛选条件。极光的每行封面现在等宽对齐。

[查看极光的五档封面大小](docs/images/cover-sizes.png)

运行 `Demo.cmd` 可在独立示例书库体验。打开「设置 → 主题外观」，点击预览卡，再点「查看首页」。主题会一起切换导航、书卡排版、首页、阅读工具栏和操作动效。明暗模式保留浅色、深色与跟随系统。

经典保留原有书架，漫刊以封面组成分镜，夜航采用宽幅放映画面，海雾把玻璃展台和底栏放在实拍湖岸与海岸上，极光在叠放推荐下方排列等宽书卡，墨线提供可锁定的检视栏。详见[桌面外观使用说明](docs/GUIDE.zh-CN.md)和[照片来源](docs/THIRD-PARTY.md)。

[![六款主题的原生首页，使用内置离线示例书库](docs/images/themes.png)](docs/images/themes.png)

[查看主题设置截图](docs/images/theme-settings.png) · [在本地生成可回放的对照页](docs/BUILD.md#gallery)

<p align="center"><a href="https://github.com/styxyyc/NHShelf/releases/latest"><strong>已公开发布的版本</strong></a> · <a href="CHANGELOG.md">更新记录</a> · <a href="docs/BUILD.md">从源码构建</a></p>

<details>
<summary>18+ · 查看真实网站封面与搜索结果（访客模式 · 网格与列表）</summary>

下图来自 NHShelf 的独立访客窗口。六张缩略图由 nHentai 公开目录提供，选自标记为 <code>non-h</code> 的作品，已逐图检查。部分作品以首页作为封面。截图仅展示界面排版，相关作品归各自权利人所有。

![访客搜索结果，四列网格展示封面、标题、语言和页数](docs/images/guest-grid.png)

![访客搜索结果，列表展示小封面、作品信息和阅读入口](docs/images/guest-list.png)

</details>

<details>
<summary>18+ · 查看深色书架和继续阅读（离线演示）</summary>

![离线演示中的深色书架，顶部是继续阅读，下方是作品网格](docs/images/dark.png)

</details>

## 第一次使用

1. 运行安装向导，或完整解压 ZIP。两种版本都无需另装 .NET 或 WebView2。
2. 双击 **`Demo.cmd`** 试读内置样本。它使用独立的演示书库，收藏和下载均由本机模拟。
3. 退出演示，打开 **`NHShelf.exe`**。按 `Ctrl+O` 打开本地文件，或按 `Ctrl+K` 搜索在线目录。已有用户升级前请退出旧版托盘程序并备份书库。

发布包未做代码签名。可按[使用说明](docs/GUIDE.zh-CN.md)核对 SHA-256。

## 适合怎样使用

| 你要做的事 | 在 NHShelf 里怎么做 |
| --- | --- |
| 先看看内容 | 悬停在线封面看三张内页，横向移动定位。中键在新标签页打开，保留原列表。 |
| 专心阅读 | `M` 切换单页、双页、连续阅读，`T` 打开内页总览，`F11` 进入专注模式。 |
| 管理本地文件 | 按原路径收录 CBZ 和图片 ZIP。可校验文件、在资源管理器中定位、从上次页码续读。 |
| 整理收藏和系列 | 关注作者，核对同系列与不同译本，先跨页挑选，再确认加入下载队列。 |
| 在手机上接着读 | 在可信家庭网络开启「手机访问」，用手机浏览器配对。可共用电脑进度，也可将副本保存在手机上。 |

<details>
<summary>18+ · 查看浅色书架和阅读总览（离线演示）</summary>

![浅色主题的离线示例书架](docs/images/catalog.png)

![阅读器右侧的内页总览](docs/images/overview.png)

</details>

## 数据与联网

- 正式书库在 `%LOCALAPPDATA%\NHShelf`。快照包含历史和路径，漫画原文件要另行备份。请勿将数据目录、快照或密钥上传到 Issues。
- 浏览公开目录和阅读可用访客模式。官网收藏与官网整包下载需要你自己的 API Key。应用通过 Windows 当前用户的 DPAPI 保护本机保存的密钥。联网时，站点会收到相应的查询、作品或图片请求。
- 手机访问默认关闭。配对设备可以操作电脑书库。局域网传输使用**未加密 HTTP**，仅限可信家庭网络，切勿把端口转发到公网。

## 开发与反馈

Windows x64 · .NET 10 WPF · Windows SQLite · Go / esbuild。准备好[构建环境](docs/BUILD.md)后，在仓库根目录运行 `pwsh -File .\Build.ps1`。

[报告问题](https://github.com/styxyyc/NHShelf/issues/new/choose)时请优先用演示书库复现。提供版本、操作步骤和预期结果即可。[隐私与安全反馈](SECURITY.md) · [第三方组件](docs/THIRD-PARTY.md)
