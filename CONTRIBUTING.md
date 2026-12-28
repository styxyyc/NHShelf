# 参与 NHShelf

优先使用离线演示库或自制样书复现问题。[查看已有问题](https://github.com/styxyyc/NHShelf/issues) · [提交反馈](https://github.com/styxyyc/NHShelf/issues/new/choose) · [安全反馈](SECURITY.md)

## 从哪个目录开始

| 平台 | 代码和检查 | 构建入口 |
| --- | --- | --- |
| Windows | [App](App/) · [Checks](Checks/) | 按[构建说明](docs/BUILD.md)准备环境，在仓库根目录运行 `pwsh -File .\Build.ps1` |
| iPhone / iPad | [应用](iOS/NHShelf/) · [测试](iOS/Tests/) | 依照[构建与测试](iOS/Docs/BUILD.zh-CN.md)选择模拟器 |
| Android | [工程](Android/) | 按[构建说明](Android/README.md)运行测试，注明因缺少样书而跳过的项目 |
| HarmonyOS | [工程](HarmonyOS/) · [测试](HarmonyOS/tests/) | 参阅[构建说明](HarmonyOS/BUILD.md)和[真机复测清单](HarmonyOS/docs/RETEST.md) |

## 报告问题或提交修改

1. 写明客户端版本、系统、复现步骤、预期结果与实际结果。涉及升级时附旧版和新版版本号。
2. 每个 PR 聚焦一个问题。修改备份、页序或同步行为前，请说明现有数据如何兼容。测试使用独立书库。
3. 列出执行过的检查、跳过项与原因，区分主机、模拟器和真机。界面变更只使用脱敏截图。
4. 提交前检查[隐私说明](PRIVACY.md)与[第三方组件](docs/THIRD-PARTY.md)。不要提交签名文件、访问密钥、个人书库或不具备分发权限的素材。

## 更新发布信息

同步核对[中文](README.md)、[英文](README.en.md)和[日文](README.ja.md)三张下载表。逐一核对平台、最低系统、版本、标签、文件名和校验清单。保留历史包地址，确认应用内更新仍能找到目标文件。仅改发布说明时无需替换安装包。
