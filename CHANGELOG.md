# 更新记录 · Release notes

## [iOS / iPadOS 1.7.1](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.7.1)

iPad 点封面后整页打开详情，返回时保留浏览位置。使用系统转场并减少背景模糊处理。iPhone 和 iPad 在离线下载补全时保留可用的预览，减少页面闪空。

## [Windows 6.1.3](https://github.com/styxyyc/NHShelf/releases/tag/v6.1.3)

改进快速滚动、反向和回到顶部时的定位。卡片操作按钮按需显示，悬停可查看完整作者名单。修复部分预取封面进入视口后仍为空白的问题，调整阅读器退出和预览转场中断时的资源释放。

## [Windows 6.1.2](https://github.com/styxyyc/NHShelf/releases/tag/v6.1.2)

点击相似作品时，封面会从卡片展开到详情页。点击预览图从指定页开始阅读，返回时优先缩回当前页的可见缩略图。安装和卸载向导更新了图标与配色。安装时可选创建开始菜单快捷方式，需要固定时请右键手动操作。本次未包含卡片性能优化。

## [Windows 6.1.1](https://github.com/styxyyc/NHShelf/releases/tag/v6.1.1)

修复预载图片过早释放可能导致的翻页闪退，以及大图占满缓存后顺序翻页反复等待的问题。首次反向翻页仍可能需要等待。本次补丁不包含卡片优化。

## [Windows 6.1.0](https://github.com/styxyyc/NHShelf/releases/tag/v6.1.0)

新增智能书架、分版本阅读统计和 WebDAV 手动同步。调整宽窗口布局、图片缓存和历史写入，改进历史记录删除中断后的恢复。升级前请阅读[安装与数据迁移说明](docs/Windows6.md)。

## 共享推荐与连续浏览

Windows 5.8.0、Android 1.5.0、iOS / iPadOS 1.7.0、HarmonyOS 1.6.0 共用推荐引擎。根据收藏与兴趣调整推荐顺序，减少连续重复的作者和题材。浏览时提前准备后续封面和页面，探索时准备后续作品。修复进度清除后，旧记录在跨设备合并时恢复最远页的问题。

Windows 将关注作者移至发现，详情页新增「以这本书探索」，设置中可直接打开备份与恢复。

## Rust Core Edition · ABI 1 · 18+

Windows 5.7.0、Android 1.4.0 与 HarmonyOS 1.5.0 共用归档校验、漫画信息和书架交换能力。Windows 增加配对后的进度冲突处理，Android 增加可选前台同步与归档复用，鸿蒙保留交换扩展。Apple 1.6.0 源码支持选定作品进度及可选收藏和待读同步，需在 Mac 单独归档。首次交换或增量不全请使用完整包。

Native readers retain platform-specific controls. Use trusted LANs only. Unsigned HAP and IPA files need signing.

**18+**　仅限年满 18 周岁的成年人使用和观看。Only adults aged 18 or older may use this software or view its content.

[按系统下载](README.md) · [Downloads](README.en.md) · [全部发行记录 / All releases](https://github.com/styxyyc/NHShelf/releases)

## 5.6.2 LAN · Windows x64

### 简体中文

- 压缩移到安装包与 ZIP，减少启动时的解压和内存开销。免安装版请保留整个程序目录。
- 本地 CBZ 和图片 ZIP 优先预读前进方向，后台最多同时解码两页，反向预留一页。保留原有缓存上限和在线预读限制。
- 原尺寸 JPEG 和部分灰度、索引色 PNG 使用 Windows 解码，原尺寸彩色 PNG 和 WebP 可直接写入阅读位图。原生库缺失、校验失败或格式不匹配时自动回退。
- 海雾会复用指针范围外的像素，按区域分行计算，并合并窗口尺寸变化。保留深浅色图标、主题和书库格式。

### English

- Setup and ZIP now handle compression. Keep the entire portable app folder together.
- Local archives preload up to two pages concurrently and favor the reading direction. A quick reversal keeps one page ready. Online request limits and the bitmap cache budget are unchanged.
- Full-size JPEG and selected grayscale or indexed PNG pages use Windows codecs. Eligible full-size RGB PNG and WebP files decode directly into the reading bitmap. A missing or mismatched native module falls back automatically.
- Sea Mist reuses pixels outside the pointer effect, divides large redraws into row ranges and combines resize events. Theme settings, light and dark icons and the library format are unchanged.

## 5.6.1 LAN · Windows x64

### 简体中文

- 在首页和书架的封面工具栏拖动滑块，或按 `Ctrl + 滚轮` 调整五档尺寸。`Ctrl + 0` 还原标准，网格和列表都可调整。
- 极光改为等宽等高的封面网格，保留右侧导航与顶部叠放推荐。其余主题也支持即时缩放和原地切换网格、列表。
- 缩放尽量复用已显示的封面。切换布局保留筛选条件和滚动位置。夜航、海雾和极光增加短距离平滑滚动，保留精准滚轮与系统减弱动画设置。
- 增加当前用户安装程序。完整解压的 ZIP 也可直接使用。两者均保留原有书库路径。随附实拍照片及来源说明，可通过程序旁的 `Scenes` 文件夹本地替换。

### English

- Choose one of five cover sizes from the toolbar or with `Ctrl + wheel`. Reset with `Ctrl + 0`. Both the grid and list resize in place.
- Aurora aligns every cover to a uniform grid and retains its right navigation and stacked recommendations.
- Resizing reuses loaded covers where possible. View changes retain filters and the current book. Night, Sea Mist and Aurora ease wheel steps and respect precision input and reduced motion.
- Choose the per-user installer or the extract-and-run ZIP. Both use the existing library location. The app includes credited photographs and supports local overrides in `Scenes`.

## 5.6.0 LAN · 本地试用版 / Local preview

### 简体中文

- 在「设置 → 主题外观」选择整套导航、首页、书卡、详情、动作和阅读工具布局。预览取自离线示例窗口，点「查看首页」可看到实际书架。保留浅色、深色与跟随系统。
- 「纸页」调整为「漫刊」，加入横排书单和漫画分镜。夜航增加富士山全景和海报墙，海雾改为实拍背景上的折射玻璃展台与底栏，极光采用交错宽卡和选片列表，墨线支持锁定检视，经典保留常用布局。
- 修正滚动位置恢复和小窗口按钮触达。按实际作品与行内位置恢复标签页。旧版的首页和动效字段继续保存在书库中，仅供旧版读取。
- 离线演示使用独立的 `NHShelf560Lan.Review` 目录。正式书库位置保持不变。

### English

- A theme now controls navigation, home, cards, details, animation and reader tools together. The settings tiles show real offline captures. 查看首页 opens the new home layout.
- Comics uses angled panels, Night uses a Mount Fuji panorama, Sea Mist uses local optical refraction and a floating dock, Aurora uses wide cards and a playlist, and Ink has a lockable inspector. Classic keeps the original shelf.
- Scroll restoration uses the actual book and its offset. Older motion and layout choices remain available to 5.5. The sample profile is isolated in `NHShelf560Lan.Review`.

## 5.5.0 LAN · 本地试用版 / Local preview

### 简体中文

- 「设置 → 主题外观」新增六款桌面主题。预览卡支持键盘和设置搜索。浅色、深色、跟随系统、动效和首页布局可分别选择。
- 纸页和极光展示当页书封，夜航与海雾使用内置插画。横幅在筛选时收起，显示内容来自当前列表。续读栏仍有独立开关。
- 主题覆盖导航、书封、详情、队列、设置、弹出菜单与阅读工具栏。支持关闭、轻柔或增强反馈，并遵循系统减少动画设置。
- 调整首页滚动恢复、收藏成功反馈与账号设置跳转。更换外观保留未提交的输入和当前任务，旧版重新保存书库后也能恢复新增外观偏好。
- 正式书库位置不变。离线演示使用独立的 `NHShelf550Lan.Review` 目录。

### English

- Six native themes have searchable keyboard-accessible previews. Brightness, motion and banner preferences can be changed independently.
- The first catalog page can show cached covers or an illustrated scene. Filtering hides it. Continue reading keeps its own switch.
- The desktop rail, covers, details, transfers, settings, menus and reader bars follow the theme. New effects respect Windows animation preferences.
- Returning to the grid restores the reading row when banner heights differ. Account links jump to the sign-in section. Appearance changes retain unsaved drafts and existing transfers.
- The main library stays in place. Demo data uses a separate `NHShelf550Lan.Review` directory.

## [5.4.3 LAN](https://github.com/styxyyc/NHShelf/releases/tag/v5.4.3)

### 简体中文

- 新增两套应用图标，覆盖 16 至 256 像素。窗口左上角、任务栏与托盘跟随软件外观，新书库默认跟随 Windows 应用模式。
- 保留 `icons` 文件夹即可同步已有的标准桌面和开始菜单快捷方式。演示模式不会更新快捷方式。
- 局域网网页的标志和标签页图标随手机网页外观切换。GitHub 中英文 README 也提供浅色、深色图标。

### English

- Two icon sets cover 16 to 256 pixels. The title bar, taskbar and tray follow the selected appearance. New libraries follow Windows app mode.
- Keep the bundled `icons` folder to sync standard desktop and Start menu shortcuts. Demo mode leaves shortcuts untouched.
- The mobile header and favicon follow the mobile appearance. Both GitHub READMEs include light and dark artwork.

## [5.4.2 LAN](https://github.com/styxyyc/NHShelf/releases/tag/v5.4.2)

### 简体中文

- 电脑和手机可选择前后各预载 1、2 或 3 页，默认各 2 页。优先加载当前页，再按翻页方向取相邻页。
- 手机上的官网收藏立即反馈，等待确认时防止重复点击，失败后恢复原状态。探索队列分别提供「官网收藏」和推荐反馈。
- 提供 Windows x64 自包含程序、独立演示入口、中英文使用说明和 SHA-256 校验文件。桌面界面为简体中文。
- 升级前请从托盘退出旧版，备份书库并保留原漫画文件。手机端重新加载页面。

### English

- Choose one, two or three pages of preloading on each side on desktop or mobile. The default is two. The visible page loads first, then adjacent pages follow the reading direction.
- Mobile favorites give immediate feedback, prevent duplicate taps while awaiting confirmation and revert on failure. Site favorites and recommendation feedback have distinct controls in discovery.
- The self-contained Windows x64 release includes a separate demo launcher and both user guides. SHA-256 checksums are published alongside the ZIP. The UI is in Simplified Chinese.
- Before upgrading, exit the old copy from the tray, back up the library and retain the original comic files. Reload the page on paired devices.

## 发布维护

四个平台独立编号。Windows 沿用 `vX.Y.Z`，Android 使用 `android-vX.Y.Z`，iOS 和鸿蒙分别使用 `ios-vX.Y.Z-N`、`harmonyos-vX.Y.Z-N`，其中 N 是构建号。保留历史标签和附件地址。

1. 标题按「系统与最低要求 · 版本（构建号） · 文件类型与签名状态」填写。Android 测试包标为预发布。仓库的 Latest 留给 Windows 正式版。
2. 在发行说明顶部链接 [按系统下载](https://github.com/styxyyc/NHShelf#按系统下载) 和 [All platforms](https://github.com/styxyyc/NHShelf/blob/main/README.en.md#downloads-by-platform)，列出本版安装文件和 SHA-256，源码包单列。
3. 发布后同步中英文首页、平台 README 和使用指南。核对版本号、系统要求、附件名与校验文件。若提高最低系统要求，保留旧系统最后可用的版本入口。
