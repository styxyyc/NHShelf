# NHShelf 平台对比

[按系统下载](README.md#按系统下载) · [数据与隐私](PRIVACY.md) · [全部版本](https://github.com/styxyyc/NHShelf/releases)

## 正式版兼容矩阵

[机器可读 JSON](versions.json) · [发版规则](docs/release/versioning.md)

| 客户端 | 正式版 | 系统或架构 | Rust Core | ABI | 书架交换 |
| --- | --- | --- | --- | --- | --- |
| Windows | [6.0.0](https://github.com/styxyyc/NHShelf/releases/tag/v6.0.0) | Windows x64 | 0.2.0 | 1 | 1 |
| Android | [1.5.0](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.5.0) | Android 14+ | 0.2.0 | 1 | 1 |
| iOS / iPadOS | [1.7.0](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.7.0) | iOS / iPadOS 27+ arm64 | 0.2.0 | 1 | 1 |
| HarmonyOS | [1.6.0](https://github.com/styxyyc/NHShelf/releases/tag/harmonyos-v1.6.0) | HarmonyOS 7 arm64 | 0.2.0 | 1 | 1 |

以上为正式标签对应的源码接口。相同书架协议允许交换约定字段，仍需账号和作品版本匹配。各端完整备份、局域网功能和签名要求独立，未进行全部设备组合的实机互测。Android 11–13 的历史测试包不计入当前正式版。

各端升级后，清除阅读记录会重置最远页，正常回读则保留最远页。旧客户端已丢弃的重置信息无法补回。

## 选择安装包

| 平台 | 常规安装 | 更新前注意 |
| --- | --- | --- |
| [Windows x64](docs/GUIDE.zh-CN.md) | EXE 安装或完整解压 ZIP | 退出托盘程序，备份书库和原件，核对未签名包的 SHA-256 |
| [iPhone / iPad](iOS/README.md) | iOS / iPadOS 27+，自行重签 IPA | 沿用原应用标识和兼容签名，保管恢复码 |
| [Android](Android/README.md) | Android 14+ 选择标准 APK | 11–13 使用首页折叠区的旧测试包。历史兼容包用于保留旧功能 |
| [HarmonyOS](HarmonyOS/README.md) | HarmonyOS 7 ARM64，签名后安装 HAP | 沿用原签名身份，手机与平板均待[真机复测](HarmonyOS/docs/RETEST.md) |

## 安装与升级自查

| 遇到的情况 | 建议操作 |
| --- | --- |
| 最新发布没有自己的系统 | 从[下载表](README.md#按系统下载)点击对应平台的版本号。仓库的 Latest 指向 Windows。 |
| 摘要不一致 | 在 Windows PowerShell 运行 `Get-FileHash -Algorithm SHA256 "文件路径"`，或在 Mac 终端运行 `shasum -a 256 "文件路径"`。对照同一版本、同一文件名的摘要。若不一致，停止安装并重新下载原包。 |
| Windows 解压后无法启动 | 确认下载的是 Windows x64 便携包，完整解压后再启动。更新前先退出托盘程序。 |
| Android 有多个 APK | Android 14+ 优先选择文件名不含 compat 的标准包。Android 11–13 请查看历史测试版。 |
| IPA 或 HAP 无法覆盖旧版 | 保留旧应用，先备份并单独保存恢复码。核对系统要求、应用标识与签名身份，不要通过卸载清库来排查。 |

仍有问题时，用演示库或自制样书[提交反馈](https://github.com/styxyyc/NHShelf/issues/new/choose)。不要上传个人书库、恢复码或签名材料。

## 阅读与书库

以下依据各平台指南和测试记录整理。未列明表示当前资料不足以确认。不同平台的版本号独立递增。

| 使用场景 | Windows | iOS / iPadOS | Android | HarmonyOS |
| --- | --- | --- | --- | --- |
| 发现与探索 | 今日推荐、根据收藏、以这本书探索 | 按兴趣推荐，预载不计入历史 | 收藏与相似作品，按网络条件预取 | 主题推荐与下一批预载 |
| 本地 CBZ、图片 ZIP 与续读 | 支持 | 支持 | 支持 | 有实现，待真机复测 |
| 书库迁移 | 快照，原件另存 | 备份校验、恢复预览 | ZIP、增量目录 | 备份与合并，待真机复测 |
| 隐私控制 | 手机访问默认关闭 | 应用锁、无痕、切换遮盖 | 应用锁、隐藏记录 | 无痕阅读 |
| 文字识别与翻译 | 未列明 | Apple Vision 与系统翻译，取决于设备和语言包 | 未列明 | 主机测试与设备验证分开，见[测试报告](HarmonyOS/TEST_REPORT.md) |

## 在另一台设备阅读

- **使用电脑上的书库**　Windows 开启手机访问后，在手机浏览器配对。此功能使用未加密 HTTP，只在可信家庭网络使用。
- **在 Apple 设备间同步记录**　可选择共享目录，传送取决于文件服务。它独立于 Windows 手机访问。
- **迁移到其他平台**　原始 CBZ 或图片 ZIP 和应用的书库备份用途不同。请保留原件，不要假设备份能在不同客户端之间直接恢复。确认文件、页码与收藏完整后再处理旧设备数据。
