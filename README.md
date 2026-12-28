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

各平台独立发布，点击版本号查看更新说明。应用界面均为简体中文。

| 系统 | 版本 | 下载 | 指南与校验 |
| --- | --- | --- | --- |
| **Windows x64** | [5.6.2](https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2) | [安装版 EXE](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64-Setup.exe) · [免安装 ZIP](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64.zip) | [使用说明](docs/GUIDE.zh-CN.md) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/SHA256SUMS.txt) |
| **iOS / iPadOS 27+** | [1.5.0 (6)](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6-r2) | [未签名 IPA](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6-r2/NHshelf-1.5.0-6-unsigned.ipa) | [使用说明](iOS/Docs/GUIDE.zh-CN.md) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6-r2/SHA256SUMS.txt) |
| **Android 14+** | [1.3.13](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.3.13) | [APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.3.13/NHShelf-Android-1.3.13.apk) | [使用说明](Android/README.md) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/android-v1.3.13/NHShelf-Android-1.3.13-SHA256SUMS.txt) |
| **HarmonyOS 7 ARM64** | [1.4.0 (10)](https://github.com/styxyyc/NHShelf/releases/tag/harmonyos-v1.4.0-10) | [未签名 HAP](https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.4.0-10/NHshelf-1.4.0-10-HarmonyOS-release-unsigned.hap) | [使用说明](HarmonyOS/README.md) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.4.0-10/SHA256SUMS.txt) |

Windows 常规安装选 EXE，免安装选 ZIP 并完整解压。IPA 需要自行重签，HAP 需要签名后安装。鸿蒙手机和平板仍待真机复测。

Windows 发布包未做代码签名，安装前请核对 SHA-256。

<details>
<summary>Android 11–13 旧版与历史兼容包</summary>

| 系统 | 版本 | 下载 | 指南与校验 |
| --- | --- | --- | --- |
| **Android 11–13** | [1.1.0](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.1.0) | [旧版测试 APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.1.0/NHShelf-Android-1.1.0-debug.apk) | [使用说明](Android/README.md) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/android-v1.1.0/NHShelf-Android-1.1.0-SHA256SUMS.txt) |

Android 14 及以上通常安装上表的标准 APK。仅在需要保留旧版功能时，通过「我的 → 检查更新」选择历史兼容包。

</details>

[全部版本](https://github.com/styxyyc/NHShelf/releases) · [Windows 源码 ZIP](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-Source.zip)

[![Windows 最新上架、iPad 横屏探索和 iPhone 作品详情](docs/images/showcase-devices.png)](docs/images/showcase-devices.png)

部分封面、书名和阅读进度已为公开展示调整。榜单仅示意布局。

## 从书架到阅读

打开自己的 CBZ 或图片 ZIP，按封面查找，按页码续读。Windows 上按 `M` 切换单页、双页和连续阅读，按 `T` 查看缩略图。iPhone 和 iPad 可在切换应用时遮盖阅读画面。

<p align="center"><a href="docs/images/showcase-discover.jpg">Windows</a> · <a href="docs/images/showcase-sidebar.jpg">iPad</a> · <a href="docs/images/showcase-detail.jpg">iPhone</a> · <a href="docs/Gallery.md">完整图册</a></p>

首次使用 Windows 版可运行 `Demo.cmd` 体验离线书库。升级前备份书库和原文件，单独保存恢复码。移动端覆盖安装请沿用原应用标识和兼容签名。

## 工具用途与内容来源

**NHShelf 仅提供阅读和书库管理功能。项目不运营 nHentai，不参与站内作品的制作、上传、审核或发行，也不代表该网站或作品作者。**

- **本地阅读**　可以直接打开自己的 CBZ 和图片 ZIP。Windows 发布包不含第三方站点作品，离线演示使用程序生成的示例图。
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
