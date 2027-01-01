<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="App/Branding/mark-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="App/Branding/mark-light.png">
    <img src="App/Branding/mark-light.png" width="76" height="76" alt="NHShelf">
  </picture>
</p>

<h1 align="center">NHShelf</h1>
<p align="center"><strong>在 Windows、iPhone、iPad、Android 和鸿蒙设备上管理漫画，接着上次的页码阅读。</strong></p>
<p align="center"><b>简体中文</b> · <a href="README.en.md">English</a> · <a href="README.ja.md">日本語</a></p>
<p align="center"><a href="#按系统下载">下载</a> · <a href="COMPATIBILITY.md">平台对比</a> · <a href="PRIVACY.md">数据与隐私</a> · <a href="https://github.com/styxyyc/NHShelf/issues/new/choose">问题反馈</a></p>

> **18+ · 仅限成年人。** 在线目录可能包含成人内容。未满 18 岁或未达当地更高年龄要求者，请勿查看预览、下载、安装或使用。

## 按系统下载

**[查看最新发布](https://github.com/styxyyc/NHShelf/releases/latest) · [按平台查找全部版本](https://github.com/styxyyc/NHShelf/releases)**

各平台独立发版。点击版本号打开对应发布页，在 **Assets** 中选择安装包。应用界面为简体中文。 [版本兼容矩阵](COMPATIBILITY.md) · [JSON](versions.json)

| 系统 | 版本 | 在 Assets 中选择 | 使用说明 |
| --- | --- | --- | --- |
| **Windows x64** | [6.1.2](https://github.com/styxyyc/NHShelf/releases/tag/v6.1.2) | `Setup.exe` / `Windows-x64.zip` | [使用说明](docs/Windows6.md) |
| **iOS / iPadOS 27+** | [1.7.0](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.7.0) | `unsigned.ipa` | [使用说明](iOS/Docs/GUIDE.zh-CN.md) |
| **Android 14+** | [1.5.0](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.5.0) | 标准 APK（不含 `compat`） | [使用说明](Android/README.md) |
| **HarmonyOS 7 ARM64** | [1.6.0](https://github.com/styxyyc/NHShelf/releases/tag/harmonyos-v1.6.0) | `unsigned.hap` | [使用说明](HarmonyOS/README.md) |

**从收藏发现下一本。** 四端共享推荐引擎，结合收藏和近期兴趣，在熟悉的作者和新题材之间穿插推荐。网络和设置允许时，浏览列表会提前加载后续封面和下一页，探索时也会预备下一批作品。

Windows 6.1.2 相比 6.1.1，点击相似作品时，封面会从卡片展开到详情页。点击预览图从指定页开始阅读，返回时优先缩回当前页的可见缩略图。安装和卸载向导更新了图标与配色。安装时可选创建开始菜单快捷方式，需要固定时请右键手动操作。

Windows 6.1.0 可以把常用筛选保存为智能书架。同一作品的不同版本分别记录进度。登录后可在设置中手动同步 WebDAV 书架，漫画原件请另行备份。

**跨设备续读**　清除进度后再读，旧记录不会把最远页带回来。普通回翻仍保留最远页。建议各端一起升级。首次同步或漏收增量时请使用[完整交换](docs/CORE.md)。Windows 配对仅限可信局域网，Android 前台自动同步可选。

Windows 常规安装选 EXE，免安装选 ZIP 并完整解压。IPA 需要自行重签，HAP 需要签名后安装。鸿蒙手机和平板仍待真机复测。
Windows 包未签名。安装或重签前，请在同一发布页下载文件名以 `SHA256SUMS.txt` 结尾的清单，核对原包。不要把 Source code 当作安装包。[安装与升级自查](COMPATIBILITY.md#安装与升级自查)

<details>
<summary>Android 11–13 旧版与历史兼容包</summary>

| 系统 | 版本 | 在 Assets 中选择 | 使用说明 |
| --- | --- | --- | --- |
| **Android 11–13** | [1.1.0](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.1.0) | `debug.apk` | [使用说明](Android/README.md) |

Android 14 及以上通常安装上表的标准 APK。1.3.13 的历史兼容包保留在旧发布页，不能直接覆盖安装 1.5.0。

</details>

[首次贡献](CONTRIBUTING.md) · [新手任务](https://github.com/styxyyc/NHShelf/labels/good%20first%20issue)

[![Windows 最新上架、iPad 横屏探索和 iPhone 作品详情](docs/images/showcase-devices.png)](docs/images/showcase-devices.png)

部分封面、书名和阅读进度已为公开展示调整。榜单仅示意布局。

## 从书架到阅读

打开自己的 CBZ 或图片 ZIP，按封面查找，按页码续读。Windows 上按 `M` 切换单页、双页和连续阅读，按 `T` 查看缩略图。iPhone 和 iPad 可在切换应用时遮盖阅读画面。

<p align="center"><a href="docs/images/showcase-discover.jpg">Windows</a> · <a href="docs/images/showcase-sidebar.jpg">iPad</a> · <a href="docs/images/showcase-detail.jpg">iPhone</a> · <a href="docs/Gallery.md">完整图册</a></p>

| 探索 | 作品详情 |
| --- | --- |
| [![探索](docs/images/showcase-windows-explore.jpg)](docs/images/showcase-windows-explore.jpg) | [![作品详情](docs/images/showcase-windows-detail.png)](docs/images/showcase-windows-detail.png) |
| 在「探索」里左右切换推荐，遇到感兴趣的作品就能直接阅读。 | 打开作品详情，查看作者和标签，点击预览页即可从那一页开始读。 |

*Windows 6.1.0 的发现和探索截图使用示例数据，作品详情为实机截图。*

升级前备份书库和原文件，单独保存恢复码。移动端覆盖安装请沿用原应用标识和兼容签名。

## 工具用途与内容来源

**NHShelf 仅提供阅读和书库管理功能。项目不运营 nHentai，不参与站内作品的制作、上传、审核或发行，也不代表该网站或作品作者。**

- **本地阅读**　可以直接打开自己的 CBZ 和图片 ZIP。Windows 发布包不含第三方站点作品。
- **在线浏览**　作为非官方客户端，NHShelf 按用户操作和设置向 nHentai 请求数据。在线目录、作品、封面和评论由第三方网站提供并管理。项目不运行公共漫画库或站点镜像。
- **局域网阅读**　仅在用户主动开启后，由用户自己的电脑向配对设备提供书库访问。

**免责声明**　NHShelf 独立开发，与 nHentai 无隶属或合作关系。作品及商标归各自权利人所有。页面截图仅用于说明界面和操作。请遵守所在地法律、站点条款和版权要求，仅访问、保存或分享有权使用的内容。软件按现状提供，无法保证第三方服务持续可用或数据始终完整。请备份重要文件。

桌面界面为**简体中文**，项目首页提供简体中文、英文和日文三种版本。

## 数据与联网

- 正式书库在 `%LOCALAPPDATA%\NHShelf`。快照包含历史和路径，漫画原文件要另行备份。请勿将数据目录、快照或密钥上传到 Issues。
- 浏览公开目录和阅读可用访客模式。官网收藏与官网整包下载需要你自己的 API Key。应用通过 Windows 当前用户的 DPAPI 保护本机保存的密钥。联网时，站点会收到相应的查询、作品或图片请求。
- 手机访问默认关闭。配对设备可以操作电脑书库。局域网传输使用**未加密 HTTP**，仅限可信家庭网络，切勿把端口转发到公网。

iPhone 和 iPad 上的访客和各账号书库分别保存。请勿公开备份文件或恢复码。[移动端数据与备份说明](iOS/Docs/GUIDE.zh-CN.md)

## 开发与反馈

[贡献指南](CONTRIBUTING.md) · [Windows](docs/BUILD.md) · [iOS / iPadOS](iOS/README.md) · [Android](Android/README.md) · [HarmonyOS](HarmonyOS/README.md)

[安全反馈](SECURITY.md) · [第三方组件](docs/THIRD-PARTY.md) · [CHANGELOG](CHANGELOG.md) · [主题与封面对照](docs/BUILD.md#gallery) · [Rust 组件声明](Native/NOTICE.md)

项目原创代码采用 [Apache-2.0](LICENSE)。随附依赖和素材请参阅[第三方声明](docs/THIRD-PARTY.md)。
