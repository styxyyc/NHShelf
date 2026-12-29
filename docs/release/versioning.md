# 版本与发布

各平台独立发布。面向用户的版本只写 X.Y.Z，例如 NHShelf Android 1.4.0。主版本用于不兼容变更，次版本用于向后兼容的新增功能，补丁版本用于修复。正式发布后需要更换安装包时递增补丁版本，保留原始附件。同一版本号只在同一平台内比较。

| 平台 | 新正式标签 | 内部编号 |
| --- | --- | --- |
| Windows | `vX.Y.Z` | 保留工程文件版本 |
| Android | `android-vX.Y.Z` | versionCode |
| iOS / iPadOS | `ios-vX.Y.Z` | CFBundleVersion |
| HarmonyOS | `harmonyos-vX.Y.Z` | versionCode |

内部编号按各平台的升级要求递增，不拼入公开版本。既有标签和附件名保持原样。首次切换标签格式前核对客户端更新识别与打包脚本。发行标题统一为 NHShelf、平台名、版本号，以空格分隔。系统要求、签名和升级注意事项写入正文。预发布使用 GitHub 的 Pre-release 标记，不写入稳定版矩阵。

## 发布清单

1. 从待发布提交核对工程版本、内部编号、Core/Cargo.toml、nh_abi_version 和交换格式。打标签后由对应平台构建，检查安装、升级及恢复路径。
2. 上传安装包和 SHA256SUMS.txt，确认可下载、签名状态及校验结果。保留 Windows 的 Latest 入口，其他平台通过各自的标签定位。
3. 正式发布后更新 [versions.json](../../versions.json)、[平台对比](../../COMPATIBILITY.md)、三语首页和对应客户端指南。运行 `node scripts/check-versions.mjs`，已登录 GitHub CLI 时加 `--github` 核对发布标题、标签提交和附件信息。该命令不下载或验签安装包。

## JSON 读取约定

schemaVersion 管理 JSON 结构，channel 为 stable。clients 按平台键索引。用 releaseBase 拼接 tag 得到发布页，不能从 version 推测历史链接。commit 固定到发布源码，开发分支可能领先。arch 为 null 表示未单独列出架构。requiresSigning 表示安装前用户是否需自行签名。internal 只供打包和升级核对。

coreVersion 是共享库包版本，abiVersion 是原生接口代际，shelfExchange 数组列出支持的书架协议版本。两端需存在共同协议版本，并满足[交换约定](../specifications/exchange.md)。不要用应用版本或 ABI 推断整库恢复能力。
