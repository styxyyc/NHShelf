# Android 与 iPhone 的功能差距和开发顺序

以 [iOS 1.5.0 构建 6](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/README.md) 为对照。原始差异有 40 组，[1.0 基线](https://github.com/styxyyc/NHShelf/blob/72558fa642e2dbff67ad6f5c16af7028858d9ba9/Android/docs/ROADMAP.md)保留全部差异与源码依据。Android 本阶段只做 P0、P1、P2 共 33 组，按依赖和使用频率排序。

**1.1.0 完成 01–04，剩 29 组。** 下一项是本地备份和恢复，再做书架整理、日常阅读与搜索。最低版本为 Android 11。下文“完成”表示主流程已在 Android 实现，不代表所有平台细节都相同。

| 顺序 | 完成 | 仍缺失 | 部分可用 | 范围 |
| --- | ---: | ---: | ---: | --- |
| P0 | 4 | 1 | 0 | 试读、回看、隐私、应用锁、备份与恢复 |
| P1 | 0 | 8 | 8 | 书架、书签、阅读设置、条漫、发现 |
| P2 | 0 | 8 | 4 | 文件来源、账号、下载、双页和版本管理 |
| **合计** | **4** | **17** | **12** | **33 组** |

P3 的七组差异不进入开发计划。OCR、翻译和嵌字明确不做。跨端同步、推荐探索、离线演示、完整设置检索和个性化也不在本轮范围。

## 统计范围

- 对照 [iPhone 使用指南](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/Docs/GUIDE.zh-CN.md)、[1.5 阅读与书库说明](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/Docs/1.5-阅读与书库.md)及表内 Swift 源码，基准提交为 [2e396c6](https://github.com/styxyyc/NHShelf/commit/2e396c675be1709a78eb8f0dbaa56204588d239e)。Android 侧基于源码、单元测试和 Android 11、15 模拟器记录。没有在 iPhone 真机上复测。
- 每行代表一组可以单独验收的用户操作。**缺失**表示当前没有该能力，**部分**表示已有入口或基础行为，仍缺表中能力。同一操作在多处的入口只算一次。统计只列差距，无法据此换算整个应用的完成百分比。
- 已跑通的主流程包括 CBZ 和图片 ZIP 导入、自然排序、本机离线阅读、独立续读进度、单页滑动和缩放、书名搜索，以及在线访客搜索、详情和阅读。在线测试要求可用网络。下表只统计这些流程中还欠缺的部分。
- 范围限手机。iPad 专用分栏和窗口、Apple 签名和系统框架、Windows 局域网浏览器配对都未计入。Android 可以选用本平台的等效实现。

## 按依赖展开的开发顺序

### 1. 保护进度、隐私和备份 · P0

先区分正式阅读、试读、临时跳看和无痕，再改所有写进度的入口。

| 编号 | 功能组 | Android 1.1.0 | 范围与进展 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 01 | 详情试读 | 完成 | 详情试读保留原有进度，支持从当前页转为正式阅读。 | [Reading](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Reading.swift#L288) |
| 02 | 跨页回看 | 完成 | 跳页、进度条和缩略图共用回看位置，确认或接着翻页后写入。 | [Reading](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Reading.swift#L315) |
| 03 | 无痕与记录开关 | 完成 | 支持单次无痕、全局隐私、暂停记录、退出后恢复原进度。 | [LibraryPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/LibraryPreferences.swift#L155) |
| 04 | 应用锁和后台遮盖 | 完成 | 支持系统身份验证、最近任务遮盖、离开后重锁和隐藏提示中的书名。 | [PrivacyAccess](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/PrivacyAccess.swift) |
| 05 | 本地备份与恢复 | 缺失 | 先能导出、验证并预览恢复进度和导入副本。再做增量自动备份、加密记录和恢复码。 | [BackupSheet](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/BackupSheet.swift) |

**验收示例**　在第 68 页试读到末页或用无痕模式阅读，退出后仍为 68。跳到第 5 页可返回 68，翻到 6 后离线重启恢复 6。恢复备份前能核对书目和页码。

### 2. 让常读的书容易找回 · P1

先保留页和书，再扩展整理入口。收藏与待读先存在本机。

| 编号 | 功能组 | Android 1.1.0 | 范围与进展 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 06 | 逐页书签 | 缺失 | 阅读器、详情预览均可添加或移除，在书架按书汇总，点按直达。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L377) |
| 07 | 本机收藏与待读 | 缺失 | 添加或移除作品并按分类浏览。待读与进度分离，官网收藏单独处理。 | [Detail](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Detail.swift#L216) |
| 08 | 继续阅读卡片 | 部分 | 现为整卡续读。区分进详情和直接续读，补置顶、隐藏、恢复和上次书页封面。 | [BookshelfViews](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Design/BookshelfViews.swift#L380) |
| 09 | 阅读历史与统计 | 部分 | 已有标记页、上次打开时间和在线最近读过。补按日期查看、批量清理、前台时长和完读次数。 | [LibraryPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/LibraryPreferences.swift#L21) |
| 10 | 书架分栏与浏览 | 部分 | 已有本机进度筛选和网格。补分栏状态记忆、排序、列表、封面密度、随机读与批量标记。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L175) |
| 11 | 自建与智能书单 | 缺失 | 新建、重命名、批量加入及移出，按收藏未读、久未继续等条件自动归集。 | [BookLists](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/BookLists.swift) |

**验收示例**　一本书加两个书签并加入待读。重启后均能准确打开，移出书单或清除历史不删除原书。

### 3. 补齐日常阅读操作 · P1

先做阅读方向和单书偏好，再引入新的排版方式。

| 编号 | 功能组 | Android 1.1.0 | 范围与进展 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 12 | 阅读方向与手势 | 部分 | 能滑动、点两侧和缩放。补右起阅读、点击区大小、工具栏横滑、下拉或双指退出及手势引导。 | [InteractionPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/InteractionPreferences.swift#L32) |
| 13 | 默认和单书设置 | 部分 | 现为固定黑底、适配整页、前后各预载一页。补按书覆盖、命名方案、适宽、亮度、常亮、工具栏及预载 0–3 页。 | [ReaderPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/ReaderPreferences.swift#L108) |
| 14 | 选页与读完衔接 | 部分 | 详情可展开全部缩略图，阅读器有底部缩略图，完读可重读。还缺阅读器全页总览、结束面板、下一本和返回来源列表。 | [ReaderScreen](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/ReaderScreen.swift#L831) |
| 15 | 纵向连续阅读 | 缺失 | 增加条漫布局和可见区域按需加载，续读时恢复页内位置。 | [StripSurface](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/StripSurface.swift) |
| 16 | 本页操作 | 缺失 | 长按复制、保存或分享原图，选择书籍封面。 | [PageActions](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/PageActions.swift) |

**验收示例**　一本书从右向左读，另一本保留默认方向。切换书籍、重启和换布局都能找回对应的页。

### 4. 改善发现与搜索 · P1

沿用公开访客能力。标签先统一，再接筛选、榜单和关注。

| 编号 | 功能组 | Android 1.1.0 | 范围与进展 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 17 | 搜索与翻页 | 部分 | 支持标题、关键词、编号、最新和手动翻页。补作品和页码链接、最近搜索、自动续页、下拉刷新与排队提示。 | [Discovery](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Discovery.swift) |
| 18 | 详情信息与关联 | 部分 | 已显示标题、首位作者、页数和缩略图。补语言标记、可展开分类标签、相关作品、复制编号和分享链接。 | [Detail](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Detail.swift#L46) |
| 19 | 条件筛选 | 缺失 | 按语言、作者、页数、收藏数、标签包含或排除、书库状态及阅读进度组合筛选。 | [FilterSheet](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/FilterSheet.swift#L19) |
| 20 | 热门与排行榜 | 缺失 | 今日热门及日、周、月、总榜，保留原名次，支持筛选、缓存和刷新。 | [Discovery](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Discovery.swift#L216) |
| 21 | 标签目录与关注 | 缺失 | 按分类查标签、置顶、排除、关注组合条件、去重新作及新内容提示。 | [TagDirectory](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/TagDirectory.swift) |

**验收示例**　作品链接可定位目标页。按语言、页数和排除标签缩小结果，进入详情再返回仍保留位置与筛选。

### 5. 管理来自不同位置的文件 · P2

先加只读文件来源，再处理重复、失效和授权变化。

| 编号 | 功能组 | Android 1.1.0 | 范围与进展 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 22 | 导入入口与格式 | 部分 | 现限单个 CBZ 或图片 ZIP。补多选、散图、图片目录、从文件管理器或分享入口打开，并实测大书上限。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L466) |
| 23 | 只读挂载 | 缺失 | 按原位置访问单本或目录，浏览子目录，刷新、重新授权及卸载。 | [MountedBooks](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Storage/MountedBooks.swift) |
| 24 | 本机元数据与检索 | 部分 | 已读 ComicInfo 书名。补作者、系列、语言与标签，支持编辑展示信息、按编号和标签检索。 | [ComicMetadata](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Storage/ComicMetadata.swift#L22) |
| 25 | 重复、失联和修复 | 部分 | 现按整个文件摘要拦截相同副本。补内容重复、失效文件检查、重关联和修复。 | [FilesReview](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/FilesReview.swift) |
| 26 | 存储与缓存管理 | 部分 | 已有解码上限和内存缓存。增加占用明细、可调缓存上限和手动清理，保留离线书及进度。 | [LibraryPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/LibraryPreferences.swift#L86) |

**验收示例**　撤销目录权限后能重新授权。重命名或移动文件时先让用户确认匹配，保留进度且不改外部文件。

### 6. 接入账号和授权离线阅读 · P2

先隔离账号书库和凭据，再做站点写入与下载。访客阅读保持独立。

| 编号 | 功能组 | Android 1.1.0 | 范围与进展 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 27 | 账号与书库隔离 | 缺失 | 支持官网授权或手动连接 API Key、验证、安全保存、切换与移除账号、独立书库及头像。 | [Accounts](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/Accounts.swift) |
| 28 | 官网收藏同步 | 缺失 | 按账号同步，处理确认失败、重试、站点收藏顺序和浏览时的列表稳定性。 | [ShelfStore](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/ShelfStore.swift#L624) |
| 29 | 授权下载与队列 | 缺失 | 登录后按权限保存整本或从当前页到结尾，支持队列、优先级、暂停、恢复、失败重试和仅 Wi-Fi。 | [Transfers](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/Transfers.swift#L4) |
| 30 | 离线检查与导出 | 缺失 | 显示已存范围、检查坏页、补齐缺页、移除下载及导出完整 CBZ。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L649) |

**验收示例**　切换账号不串书。断网后只显示实际可读的页段，重连可补齐和校验，导出后能重新导入。

### 7. 扩展阅读布局与书库整理 · P2

处理横屏配对、辅助显示和多版本切换。只在能确定对应关系时迁移位置。

| 编号 | 功能组 | Android 1.1.0 | 范围与进展 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 31 | 双页与自动布局 | 缺失 | 横屏自动或手动双页，处理封面、跨页图、配对起点与左右顺序。 | [Reading](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Reading.swift#L119) |
| 32 | 画面与阅读辅助 | 缺失 | 裁白边或黑边、逐格分镜、黑白和彩色夜间效果、亮白压暗及休息提醒。 | [ReadingAids](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/ReadingAids.swift#L69) |
| 33 | 多版本与来源切换 | 缺失 | 关联和拆分不同版本、折叠同作品，保留各自进度并支持手动页码对齐。 | [VersionPicker](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/VersionPicker.swift) |

**验收示例**　同书两个译本在拆分前后分别保留书签与原有进度。横竖屏切换不因配入末页而误判读完。
