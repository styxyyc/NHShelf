# Android 1.3.0 修正与后续顺序

优先对照 [iPhone 界面](../../iOS/Docs/Screens) 和 [操作指南](../../iOS/Docs/GUIDE.zh-CN.md)，不再按功能组数判断两端是否一致。

1. 日常浏览与阅读优先。已恢复离线演示、发现首页、五栏导航、六个书架分类、详情预览、续读卡分区操作和阅读底栏。已移除访客整页提示，图标使用原版 AppIcon。
2. 继续验证真实账号、站点授权、在线收藏和断点续存。Android 目前手动连接 API Key，不自动提取网站密钥。
3. 探索已有选书、相似标签和横滑浏览。完整推荐反馈、跨端同步与个性化仍有差距。OCR、翻译和嵌字不在计划内。

## 1.2.0 历史评估

以下记录为旧版开发时的归类，部分交互已在 1.3.0 被替换。历史状态不能代表与 iOS 等价或完整通过验收。

以 [iOS 1.5.0 构建 6](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/README.md) 为对照。原始差异有 40 组，[1.0 基线](https://github.com/styxyyc/NHShelf/blob/72558fa642e2dbff67ad6f5c16af7028858d9ba9/Android/docs/ROADMAP.md)保留全部差异与源码依据。Android 本阶段只做 P0、P1、P2 共 33 组，按依赖和使用频率排序。

**Android 1.2.0 面向 Android 14 及以上手机。** 1.0 与 iPhone 对照有 25 组缺失、15 组部分可用。本轮选定 33 组，1.1 已完成 01–04，1.2 补齐 05–33 的主要操作。27–30 已接入账号及下载逻辑，受保护的站点接口仍待使用真实账号验证。

| 优先级 | 1.0 缺失 | 1.0 部分 | 1.2 已实现 | 其中待账号实测 | 范围 |
| --- | ---: | ---: | ---: | ---: | --- |
| P0 | 3 | 2 | 5 | 0 | 进度、试读、回看、隐私、备份恢复 |
| P1 | 8 | 8 | 16 | 0 | 书架、书单、阅读器、发现 |
| P2 | 8 | 4 | 12 | 4 | 文件、账号和离线、双页、版本管理 |
| **合计** | **19** | **14** | **33** | **4** | 手机主要操作 |

P3 的七组差异不进入开发计划。OCR、翻译和嵌字明确不做。跨端同步、推荐探索、离线演示、完整设置检索和个性化也不在本轮范围。

## 统计范围

- 对照 [iPhone 使用指南](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/Docs/GUIDE.zh-CN.md)、[1.5 阅读与书库说明](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/Docs/1.5-阅读与书库.md)及表内 Swift 源码，基准提交为 [2e396c6](https://github.com/styxyyc/NHShelf/commit/2e396c675be1709a78eb8f0dbaa56204588d239e)。Android 侧核对源码、单元测试与 Android 14、15 模拟器的运行结果。没有在 iPhone 真机上复测。
- 每行代表一组独立的用户操作。“已实现”统计 Android 工程中可使用的主要流程。同一操作在多个界面的入口只算一次，功能组数不能换算成全平台完成百分比。
- **待账号实测** 的 4 组均已编码。测试使用临时账号及模拟响应，检查本地凭据、数据隔离、收藏确认、离线中断与修复、导出再导入。未用真实密钥登录、写入网站收藏或领取下载授权。
- 公开接口按访客身份验证。1.2 已测试标签、榜单返回格式、空搜索、筛选和关注。前版验证了在线作品搜索、详情和翻页。访问仍取决于手机网络和站点授权。
- 范围限手机。iPad 专用分栏和窗口、Apple 签名和系统框架、Windows 局域网浏览器配对都未计入。Android 可以选用本平台的等效实现。

## 按依赖展开的开发顺序

### 1. 保护进度、隐私和备份 · P0

先区分正式阅读、试读、临时跳看和无痕，再改所有写进度的入口。

| 编号 | 功能组 | Android 1.2.0 | 主要操作与限制 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 01 | 详情试读 | 已实现 | 详情缩略图默认试读，仅确认继续时变更正式进度。 | [Reading](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Reading.swift#L288) |
| 02 | 跨页回看 | 已实现 | 跳页、拖动进度条和缩略图共用一个返回位置，确认继续或接着翻页后写入。 | [Reading](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Reading.swift#L315) |
| 03 | 无痕与记录开关 | 已实现 | 支持单次无痕、全局隐私和暂停记录，退出后恢复原进度。 | [LibraryPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/LibraryPreferences.swift#L155) |
| 04 | 应用锁和后台遮盖 | 已实现 | 使用系统身份验证，可设重锁延迟、后台遮盖和隐藏书名。 | [PrivacyAccess](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/PrivacyAccess.swift) |
| 05 | 本地备份与恢复 | 已实现 | 可导出 ZIP，预览冲突后合并恢复。手动备份支持恢复码加密记录。增量目录只写新副本及变化的记录，未加密。 | [BackupSheet](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/BackupSheet.swift) |

**验收示例**　在第 68 页试读到末页或用无痕模式阅读，退出后仍为 68。跳到第 5 页可返回 68，翻到 6 后离线重启恢复 6。恢复备份前能核对书目和页码。

### 2. 让常读的书容易找回 · P1

先保留页和书，再扩展整理入口。收藏与待读先存在本机。

| 编号 | 功能组 | Android 1.2.0 | 主要操作与限制 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 06 | 逐页书签 | 已实现 | 阅读器或详情长按缩略图标记，按作品汇总，点书签直达。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L377) |
| 07 | 本机收藏与待读 | 已实现 | 本机收藏、待读各自独立，官网收藏单独同步。 | [Detail](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Detail.swift#L216) |
| 08 | 继续阅读卡片 | 已实现 | 点小封面看详情，点卡片继续阅读。本机支持上次书页预览，可置顶、隐藏和恢复。 | [BookshelfViews](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Design/BookshelfViews.swift#L380) |
| 09 | 阅读历史与统计 | 已实现 | 按日期查看和批量清理记录，统计前台阅读时长与完读次数。 | [LibraryPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/LibraryPreferences.swift#L21) |
| 10 | 书架分栏与浏览 | 已实现 | 记住书架分栏、排序和显示方式，可切换封面密度、列表、随机读及批量管理。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L175) |
| 11 | 自建与智能书单 | 已实现 | 可创建、重命名和批量编辑书单。智能书单按收藏未读、久未继续等条件汇总。 | [BookLists](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/BookLists.swift) |

**验收示例**　一本书加两个书签并加入待读。重启后均能准确打开，移出书单或清除历史不删除原书。

### 3. 补齐日常阅读操作 · P1

先做阅读方向和单书偏好，再引入新的排版方式。

| 编号 | 功能组 | Android 1.2.0 | 主要操作与限制 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 12 | 阅读方向与手势 | 已实现 | 可右起翻页、调整点击区、横滑工具栏和下拉退出。阅读偏好中提供手势说明。 | [InteractionPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/InteractionPreferences.swift#L32) |
| 13 | 默认和单书设置 | 已实现 | 全局或单书设置，可命名保存方案，支持适宽、亮度、常亮、工具栏和预载 0–3 页。 | [ReaderPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/ReaderPreferences.swift#L108) |
| 14 | 选页与读完衔接 | 已实现 | 全页总览支持跳转。到达末页可重读、读下一本或返回来源列表。 | [ReaderScreen](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/ReaderScreen.swift#L831) |
| 15 | 纵向连续阅读 | 已实现 | 条漫连续滚动，按需解码，续读时恢复页内位置。 | [StripSurface](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/StripSurface.swift) |
| 16 | 本页操作 | 已实现 | 长按原图可复制、保存、分享或设为本书封面。 | [PageActions](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/PageActions.swift) |

**验收示例**　一本书从右向左读，另一本保留默认方向。切换书籍、重启和换布局都能找回对应的页。

### 4. 改善发现与搜索 · P1

沿用公开访客能力。标签先统一，再接筛选、榜单和关注。

| 编号 | 功能组 | Android 1.2.0 | 主要操作与限制 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 17 | 搜索与翻页 | 已实现 | 支持作品编号、作品和具体页链接、最近搜索、续页、下拉刷新与请求状态。 | [Discovery](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Discovery.swift) |
| 18 | 详情信息与关联 | 已实现 | 显示语言、分组标签和相关作品。更多菜单可复制编号、分享链接。 | [Detail](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Detail.swift#L46) |
| 19 | 条件筛选 | 已实现 | 按语言、作者、页数、收藏数、包含或排除标签、本机状态和阅读进度组合筛选已载入的作品。 | [FilterSheet](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/FilterSheet.swift#L19) |
| 20 | 热门与排行榜 | 已实现 | 今日热门和日、周、月、总榜，保留原名次，可筛选、短时缓存和刷新。 | [Discovery](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Discovery.swift#L216) |
| 21 | 标签目录与关注 | 已实现 | 按分类查看标签，按页查找，可置顶或排除。关注组合条件，合并各项首页、去重并标记新作。 | [TagDirectory](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/TagDirectory.swift) |

**验收示例**　作品链接可定位目标页。按语言、页数和排除标签缩小结果，进入详情再返回仍保留位置与筛选。

### 5. 管理来自不同位置的文件 · P2

先加只读文件来源，再处理重复、失效和授权变化。

| 编号 | 功能组 | Android 1.2.0 | 主要操作与限制 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 22 | 导入入口与格式 | 已实现 | 系统文件选择器多选、散图合订、图片目录、外部打开和系统分享。已验证 4096 页和 4097 页边界。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L466) |
| 23 | 只读挂载 | 已实现 | 通过系统目录授权浏览子目录，挂载单本或当前目录，支持刷新、重新授权和卸载。部分提供方需临时副本。 | [MountedBooks](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Storage/MountedBooks.swift) |
| 24 | 本机元数据与检索 | 已实现 | 读取 ComicInfo 中的作者、系列、语言、编号及标签，可编辑本机展示信息并检索。 | [ComicMetadata](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Storage/ComicMetadata.swift#L22) |
| 25 | 重复、失联和修复 | 已实现 | 整包摘要去重，页内容特征提示疑似重复。可检查失联、重连外部文件或用原文件修复副本。 | [FilesReview](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/FilesReview.swift) |
| 26 | 存储与缓存管理 | 已实现 | 显示副本、下载、临时文件及图片内存用量。缓存上限可调，清理保留离线作品和记录。 | [LibraryPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/LibraryPreferences.swift#L86) |

**验收示例**　撤销目录权限后能重新授权。重命名或移动文件时先让用户确认匹配，保留进度且不改外部文件。

### 6. 接入账号和授权离线阅读 · P2

先隔离账号书库和凭据，再做站点写入与下载。访客阅读保持独立。

| 编号 | 功能组 | Android 1.2.0 | 主要操作与限制 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 27 | 账号与书库隔离 | 待账号实测 | 在应用内手动连接 API Key，验证后由系统密钥库保护凭据。支持头像、账号切换和移除，每个账号及访客分别保存书库。 | [Accounts](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/Accounts.swift) |
| 28 | 官网收藏同步 | 待账号实测 | 按站点顺序同步，完整取回后再替换列表。写入未确认时重查状态，保留本机收藏。 | [ShelfStore](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/ShelfStore.swift#L624) |
| 29 | 授权下载与队列 | 待账号实测 | 整本走站点 CBZ 授权，从本页到结尾按页保存。前台队列支持优先、暂停、恢复、重试和仅 Wi-Fi。 | [Transfers](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/Transfers.swift#L4) |
| 30 | 离线检查与导出 | 待账号实测 | 显示可读页段，支持图片校验、补齐、移除、完整 CBZ 导出和重新导入。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L649) |

**验收示例**　切换账号不串书。断网后只显示实际可读的页段，重连可补齐和校验，导出后能重新导入。

### 7. 扩展阅读布局与书库整理 · P2

处理横屏配对、辅助显示和多版本切换。只在能确定对应关系时迁移位置。

| 编号 | 功能组 | Android 1.2.0 | 主要操作与限制 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 31 | 双页与自动布局 | 已实现 | 单页、手动双页及横屏双页，支持封面独立、跨页图、配对起点与左右顺序。 | [Reading](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Reading.swift#L119) |
| 32 | 画面与阅读辅助 | 已实现 | 支持纯色边裁切、按明显分隔带逐格阅读、黑白或彩色夜间效果、压暗亮白和休息提醒。 | [ReadingAids](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/ReadingAids.swift#L69) |
| 33 | 多版本与来源切换 | 已实现 | 关联和拆分版本，按手动对齐的页码试读另一来源。书架可折叠，各版本保留各自进度和书签。 | [VersionPicker](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/VersionPicker.swift) |

**验收示例**　同书两个译本在拆分前后分别保留书签与原有进度。横竖屏切换不因配入末页而误判读完。
