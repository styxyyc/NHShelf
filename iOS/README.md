<p align="center"><img src="NHShelf/Resources/Assets.xcassets/PreviewAppIcon.imageset/light.png" width="72" alt="NHshelf"></p>

<h1 align="center">NHshelf · iOS 与 iPadOS</h1>
<p align="center">把自己的漫画带在身边。点封面看详情，点书形键从上次那一页继续。</p>
<p align="center"><a href="../README.md">全部平台</a> · <b>简体中文</b> · <a href="README.en.md">English</a> · <a href="Docs/GUIDE.zh-CN.md">使用说明</a> · <a href="Docs/GUIDE.en.md">User guide</a> · <a href="https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6-r2">下载与版本</a></p>

> [!WARNING]
> **18+ · 仅限成年人。** 在线模式可能显示成人内容。未满 18 周岁或未达到所在地更高年龄要求的人，请勿查看、下载、安装或使用。

> [!IMPORTANT]
> **仅支持 iOS 27.0 或 iPadOS 27.0 及以上版本。** 本版为 **1.5.0（构建 6）**，应用界面为简体中文。
>
> **IPA 未签名，不能直接安装。你需要自行重签后侧载。** [下载未签名 IPA](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6-r2/NHshelf-1.5.0-6-unsigned.ipa) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6-r2/SHA256SUMS.txt)。请先阅读[安装与升级步骤](Docs/GUIDE.zh-CN.md#安装与升级)，更新前备份当前书库并单独保存恢复码。

## 第一次打开

正式版首次启动进入在线访客书库，无需账号。可从「书架」或「下载」导入自己的作品。演示书库仅供开发测试，正式版不包含示例作品。

移动版独立运行，无需启动 Windows 客户端。切换到在线书库后，可用访客模式搜索。以下为模拟器中独立查询 nHentai.net 的真实结果。[截图来源](../docs/Gallery.md)

<p align="center"><img src="../docs/images/guest-ipad.webp" width="54%" alt="iPad">　<img src="../docs/images/guest-phone.webp" width="35%" alt="iPhone"></p>

## 读自己的书

- **添加漫画。** 在「书架 → 本机」导入 CBZ 或图片 ZIP。也可以挂载文件夹或单本，在原位置只读访问。用书单、标签、书签和不同译本整理收藏。
- **按画面阅读。** 单页、双页和条漫可以分别设置。支持左右起读、缩放、裁边、分镜、跳回原页和按书覆盖偏好。
- **离线阅读。** 可以下载整本，或只保存当前页到末尾。下载页能检查缺页和已保存范围。云盘占位文件需要先下载。
- **识别与翻译。** 使用设备上的 Apple Vision 和系统翻译。遇到没变的日文，在「译文对照」补识、框选或校正单段。支持的语种、可用语言包和实际效果取决于设备。导出保留原图。
- **隐私与迁移。** 支持应用锁、单次无痕、全局隐私、备份验证和恢复预览。设备间同步可选择共享目录，文件传送取决于文件服务。它与 Windows 局域网连接相互独立。

## 从源码运行

使用含 iOS 27 SDK 的 Xcode，打开 [NHShelf.xcodeproj](NHShelf.xcodeproj)，选择共享方案 `NHShelf` 和兼容的模拟器，按 ⌘R。真机请在 Signing & Capabilities 里选择自己的团队和相应标识。工程使用 SwiftUI、UIKit 和系统 SDK，未捆绑第三方翻译模型。

[安装与操作指南](Docs/GUIDE.zh-CN.md) · [构建与测试](Docs/BUILD.zh-CN.md) · [1.5 变更和数据范围](Docs/1.5-阅读与书库.md) · [反馈问题](https://github.com/styxyyc/NHShelf/issues/new/choose)

## 免责声明

NHshelf 是独立开发的非官方阅读工具，与 nHentai 没有隶属、合作或背书关系。项目不运营在线目录，不制作、托管或分发第三方站点作品。在线数据由相应服务提供，作品和商标权利归各自权利人。开发版离线演示使用[项目自制样本](Docs/演示画稿.md)。

请遵守所在地法律、网站条款及版权要求，只访问、保存或分享你有权使用的内容。软件按现状提供，无法保证第三方服务、识别和翻译结果、签名有效期或数据恢复结果。请自行妥善保管签名材料、账号和备份。项目不会要求你提交证书、私钥或恢复码。

源码 1.6.0 (7) 构建前请在 iOS 目录运行 `bash Scripts/apple-core.sh`。已发布的 IPA 版本以下载链接为准。新版 Windows 配对支持可选的收藏和待读同步及指定作品进度，隐私模式暂停。
