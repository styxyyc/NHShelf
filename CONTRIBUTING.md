# 参与 NHShelf

优先使用离线演示库或自制样书复现问题。[查看已有问题](https://github.com/styxyyc/NHShelf/issues) · [提交反馈](https://github.com/styxyyc/NHShelf/issues/new/choose) · [安全反馈](SECURITY.md)

## 第一次参与

本项目由个人利用业余时间维护，回复与发布没有固定周期。欢迎从[新手任务](https://github.com/styxyyc/NHShelf/labels/good%20first%20issue)、离线测试、文档校对和真机反馈开始。认领前先查看讨论，说明计划修改的平台与范围。新增依赖或修改跨平台数据格式前请先讨论。

仅限成年人参与。请使用合成数据，不在 Issues 中索取或分享作品、账号和第三方服务凭据。遇到隐私或安全问题请走[安全反馈渠道](SECURITY.md)。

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

各平台独立发版。按[版本规则](docs/release/versioning.md)维护 [versions.json](versions.json)，提交前运行 `node scripts/check-versions.mjs`。三语首页的「最新发布」指向全仓库最新发布，各平台链接指向已核验的正式发布页。每次正式发布后更新对应平台链接和版本，勿将源码预告当作下载版本。若最低系统、标签前缀、附件命名或签名方式改变，请同步核对[中文](README.md)、[英文](README.en.md)、[日文](README.ja.md)和[平台对比](COMPATIBILITY.md)。保留历史兼容包入口，确认应用内更新仍能找到目标文件。

在装有 Pillow 的环境运行 `python3 docs/check_gallery.py`，并逐项检查三语首页的发布页、附件和对应校验清单。

共享业务与原生客户端职责见 [Rust Core](docs/CORE.md)。优先使用合成样本，只验证受影响的平台和行为，界面调整与公共算法分开提交。

## 分支与检查

main 是日常整合分支，维护者可直接推送。跨设备工作分支合入前先核对各自独有提交。外部贡献请按改动范围提交 PR，无需安装全部客户端。

- 在 Core 目录运行 `cargo fmt --check`、`cargo clippy --locked --all-targets` 和 `cargo test --locked`。交换样本见[协议说明](docs/specifications/exchange.md)。
- 在 HarmonyOS 目录使用 Node 24 运行 `node --import ./tests/loader.mjs tests/backup.mjs`。将文件名替换为 core.mjs 和 activity.mjs 可运行另外两组检查。主机测试以 Node zlib 和空书架快照适配器隔离原生依赖，不能替代设备验收。
- 发布时从对应标签构建，检查附件、签名状态、系统要求和摘要。安装包上传至 Releases，保留源码仓库内构建所需的依赖及测试样本。
