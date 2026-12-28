# NHshelf 1.5.0（6）构建与测试

[项目首页](../README.md) · [安装与升级](GUIDE.zh-CN.md#安装与升级) · [English](BUILD.en.md)

本应用仅支持 **iOS 27.0 或 iPadOS 27.0 及以上版本**。下载的 IPA 未签名，不能直接安装，需自行重签后侧载。以下命令均在含 `NHShelf.xcodeproj` 的目录执行。仓库使用 `iOS/`，单独源码包使用 `NHShelf-iOS/`。日常使用不需要电脑服务。

## 打开工程

1. 使用装有 Xcode 27.x 与 iOS 27.x 模拟器运行时的 Mac。当前工程已在 macOS 26.7.4 上构建。其他环境可查阅 [Apple 的 Xcode 系统要求](https://developer.apple.com/xcode/system-requirements/)。
2. 直接打开 [NHShelf.xcodeproj](../NHShelf.xcodeproj)，选择共享方案 `NHShelf` 和系统 27 或更高版本的兼容模拟器，按 ⌘R。依赖均来自系统 SDK，包括 zlib。无需下载额外 Swift 包。
3. Release 构建进入在线书库，不包含演示书库。仅 Debug 构建可按以下步骤试读。点《潮汐来信》右侧书形键，恢复到第 2 页。旋转到宽屏可查看第 2–3 页。轻点中央收放工具栏，两侧翻页，双击或捏合缩放。点页码跳页，长按缩略图可加书签或改变配对起点，长按设置可切换布局。
4. 「下载」或「书架」右上角的加号可从系统文件选择器导入作品。Debug 构建中进入「我的 → 演示书库」可切换在线书库。演示、访客和每个账号的数据独立保存。只在设备上输入本人获授权的 API 密钥。

## 构建和真机

在工程目录中使用 `Scripts/xcode.sh run-iphone` 或 `Scripts/xcode.sh run-ipad` 即可构建并在 Xcode 27 的 Device Hub 中打开模拟器。启动使用简体中文，保留已存的应用数据。在包含 `NHShelf.xcodeproj` 的目录中执行以下命令，可检查环境、构建并按 iPhone、iPad 的顺序运行测试。

```sh
Scripts/xcode.sh doctor
Scripts/xcode.sh build
Scripts/xcode.sh test
```

如果只装了一种设备，可单独执行 `Scripts/xcode.sh iphone` 或 `Scripts/xcode.sh ipad`。结果包保存在 `.build/TestRuns/*.xcresult`，每类最多保留 3 份（含最近一次完整通过的结果）。需长期保留时，在轮换前将结果复制到其他目录或创建同名的 `.keep` 文件（替换扩展名）。`build` 覆盖模拟器 Debug 和未签名的设备 Release。为确保性能复测使用相同条件，脚本按 [select_simulators.py](../Scripts/select_simulators.py) 中的测试配置选择目标，优先选择最新可用的运行时。可用 `NHSHELF_IPHONE_UDID` 或 `NHSHELF_IPAD_UDID` 指定同机型的某个模拟器。目标缺失或不符时会明确提示。

`Scripts/xcode.sh unsigned` 将 Release 归档和未签名 IPA 写到 `.build/Unsigned-*/`，检查架构、平台、最低系统、资源和文件完整性。此命令不会创建签名证书，也不会连接开发者账号。

真机运行时，先在 Xcode → Settings → Apple Accounts 登录 Apple 账号。在 `NHShelf` 目标的 Signing & Capabilities 里选择获授权的 Team 并开启自动签名。首次安装使用团队可签名的唯一 Bundle Identifier。想保留旧应用的数据，须沿用原应用标识和相容的签名身份。也可在不入包的 `Config/Local.xcconfig` 中设置 `DEVELOPMENT_TEAM` 和 `NHSHELF_BUNDLE_ID`。不要把证书或密钥放到仓库。连接已启用开发者模式的设备，选中设备并按 ⌘R 完成首次运行。

归档用 `Scripts/xcode.sh archive`。签名团队具有开发分发资格且本机具备描述文件时，`Scripts/xcode.sh ipa` 会归档并在本地导出开发调试包，检查签名、最低系统和设备系列。此脚本只在本机导出。免费个人团队可通过 Xcode 在自己的设备上运行。根据 [Apple 账号说明](https://developer.apple.com/help/account/basics/about-your-developer-account/)，Personal Team 的描述文件自签发起 7 天到期，到期后需重新构建并安装。参见 [真机运行指南](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices)。

## 本地辅助脚本

- `Scripts/icons.sh` 使用本机 Swift 和 Core Graphics 生成 4 组珊瑚红替代图标及浅色、深色预览。默认经典珊瑚红直接读取原有资源，保留三张原图。名称映射见 [ApplicationIcon.swift](../NHShelf/Core/ApplicationIcon.swift)。运行 `python3 Scripts/validate.py` 可检查资源和原图摘要。
- `Scripts/check.sh` 离线检查项目结构，并使用 macOS SDK 编译共享代码、执行合成测试，含 5,020 本收藏的 20 轮混合排序。iOS 专属分支只解析语法。
- `Scripts/check.sh --stress-sync` 验证 5,020 本合成书库的设备间合并。在相同的两份内存数据上交替执行主线程对照和后台计算各 6 轮，核对字段、重复交换和主线程采样间隔，不接入账号与云盘。
- `Scripts/check.sh --stress-translation` 使用合成文字页验证快速翻页、同页请求合并、取消、24 页译文缓存和迟到结果隔离。无需安装跨语言翻译包。
- `Scripts/check.sh --stress-reader` 附加 9 组快翻折返和 10 组连续前翻对照。按 130 毫秒的间隔从第 5 页翻到第 14 页再折返，核对重复请求和返回时的位图。另统计每 450 或 650 毫秒翻一页时，目标页提前解码的次数。全程不访问网络。
- `python3 -B Scripts/accessibility_study.py --cover-actions` 在模拟器前台核对封面的辅助操作及排列顺序，隐私模式下不应出现原进度。
- `python3 -B Scripts/accessibility_study.py` 独立运行系统无障碍检查，保留每一条失败提示。实际听读和焦点切换需在真机验证。
- `Scripts/study.sh` 在本机生成合成收藏和候选，验证推荐偏好和作者分布。另可传入外部 `cases.json` 与新输出文件路径复算 48 组排行，命令见[推荐评测](推荐评测.md)。
- `python3 Scripts/sim_results.py --output <目录> <iPhone.xcresult> <iPad.xcresult>` 读取两份完整的 Xcode 回归记录，按设备导出演示截图和带 SHA-256 校验值的 `results.json`。默认要求两份均通过。
- 如果完整轮因测试手势或系统弹窗时序出现失败，先保留原始结果并定位原因。只在应用与资源未改动、两次用同一机型和同一系统构建时，才可用 `Scripts/xcode.sh ipad -only-testing:NHShelfUITests/NHShelfUITests/测试方法名` 单独复测，手机将 `ipad` 改为 `iphone`。多项失败时在同一条命令中逐项追加 `-only-testing:`。导出时为该设备另加一次 `--retest <复测.xcresult>`。只接受完整轮结束后全部失败项逐项复测通过的结果。缺项、跳过、额外方法和中断均不接受。保留主记录的失败状态、个数、每项耗时与独立的 `retest` 字段。用 `audit_release.py --reports --include-retests` 明确要求两轮一起核验。更改应用代码后重新跑全量。
- `python3 Scripts/compare_screens.py <交付目录>` 读取 `Simulator/results.json`，复核完整测试截图的 SHA-256，生成可在本机浏览器直接打开的 `实测截图.html`。
- `Scripts/preview.sh` 在 Mac 上重绘下方九张预览。需要 Swift 6 与支持相应 SwiftUI API 的 macOS SDK。
- `Scripts/check.sh --public-metadata` 可选。额外匿名读取一条公开目录记录与详情，不获取图片，不查询或写入账号。
- `Scripts/check.sh --public-rankings` 可选。额外匿名检查四个榜单的首页和名次，仅输出汇总，不请求作品图片。
- `Scripts/check.sh --public-tags` 可选。匿名检查标签目录各分类、次页与标签作品列表的返回结构，只输出汇总。
- `python3 Scripts/project.py` 是维护时使用的工程生成器。工程已经生成，日常开发无需运行。再次运行会重写项目文件和共享方案，先保留手动变更。

[1.5 阅读与书库](1.5-阅读与书库.md) 包含本版入口、迁移策略、日文样本和双端验证说明。[技术取舍与设备验收](开发与验收.md) 保留早期版本的实测、下载与导入限制。

## 离线布局预览

| 设备 | 发现和详情 | 阅读器 |
| --- | --- | --- |
| iPhone | [浅色](Previews/Discover.png) · [深色](Previews/Discover-Dark.png) · [详情](Previews/Detail.png) | [竖屏](Previews/Reader.png) · [横屏](Previews/Reader-Landscape.png) |
| iPad | [宽窗发现](Previews/iPad-Discover.png) · [横排详情](Previews/iPad-Detail.png) | [双页](Previews/iPad-Reader.png) · [窄窗](Previews/iPad-Narrow.png) |

预览由 Mac 的 SwiftUI `ImageRenderer` 绘制，复用了封面、详情和阅读控件。系统导航、侧栏、进度滑块和玻璃效果在预览里是示意。[珊瑚红图标选择页](Previews/AppIcons.png)来自 1.4 的模拟器。当前版本的模拟器画面见[项目首页](../README.md)。[演示画稿和生成提示词](演示画稿.md)随工程提供。
