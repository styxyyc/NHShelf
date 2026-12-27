# Android 与 iPhone 的功能差距和开发顺序

对照 Android 1.0.0 与 [iOS 1.5.0（构建 6）](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/README.md)，共识别出 **40 组待补功能**。其中 **25 组缺失，15 组部分可用**。建议先解决试读覆盖进度和隐私问题，再扩充书库和阅读设置。

## 先做哪几项

| 顺序 | 缺失 | 部分 | 合计 | 开发重点 |
| --- | ---: | ---: | ---: | --- |
| P0 | 3 | 2 | 5 | 试读、回看、隐私、应用锁、备份与恢复 |
| P1 | 8 | 8 | 16 | 书签、收藏与待读、阅读偏好、条漫、搜索筛选与榜单 |
| P2 | 8 | 4 | 12 | 导入挂载、账号、授权下载、双页、版本管理 |
| P3 | 6 | 1 | 7 | 同步、探索、识别与翻译、演示及个性化 |
| **总计** | **25** | **15** | **40** | |

**下一小版本建议先做 01–04。** 把“当前看到哪页”和“下次从哪页继续”分开保存，试读、回看和无痕共用一套进度规则。最近任务遮盖和应用锁在这一步补齐。随后先做 05 的手动备份和可验证恢复，再扩充书库字段。完整自动备份可拆到后续版本。

发布前还应验证 ARM 真机、最低系统版本及签名兼容的覆盖安装。用现有 1.0.0 书库验证升级前后页码、作品 ID 和私有副本不变。这些是发版检查，未计入功能差距。

## 统计范围

- 对照 [iPhone 使用指南](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/Docs/GUIDE.zh-CN.md)、[1.5 阅读与书库说明](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/Docs/1.5-阅读与书库.md)及表内 Swift 源码，基准提交为 [2e396c6](https://github.com/styxyyc/NHShelf/commit/2e396c675be1709a78eb8f0dbaa56204588d239e)。Android 侧基于源码、单元测试和 Android 15 模拟器记录。没有在 iPhone 真机上复测。
- 每行代表一组可以单独验收的用户操作。**缺失**表示当前没有该能力，**部分**表示已有入口或基础行为，仍缺表中能力。同一操作在多处的入口只算一次。统计只列差距，无法据此换算整个应用的完成百分比。
- 已跑通的主流程包括 CBZ 和图片 ZIP 导入、自然排序、本机离线阅读、独立续读进度、单页滑动和缩放、书名搜索，以及在线访客搜索、详情和阅读。在线测试要求可用网络。下表只统计这些流程中还欠缺的部分。
- 范围限手机。iPad 专用分栏和窗口、Apple 签名和系统框架、Windows 局域网浏览器配对都未计入。Android 可以选用本平台的等效实现。

## 按依赖展开的开发顺序

### 1. 保护进度、隐私和备份 · P0

先区分正式阅读、试读、临时跳看和无痕，再改所有写进度的入口。

| 编号 | 功能组 | Android 1.0.0 | 还要做什么 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 01 | 详情试读 | 部分 | 缩略图已能打开指定页，但立即覆盖进度。增加临时试读和“从此页开始阅读”，试读到末页不算完读。 | [Reading](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Reading.swift#L288) |
| 02 | 跨页回看 | 部分 | 已有跳页、进度条和缩略图。保留原位置，允许一键返回，确认或继续翻阅后再写入。 | [Reading](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Reading.swift#L315) |
| 03 | 无痕与记录开关 | 缺失 | 提供单次无痕、全局隐私和暂停记录。隐藏最近内容，区分自动记录和用户主动添加的书签。 | [LibraryPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/LibraryPreferences.swift#L155) |
| 04 | 应用锁和后台遮盖 | 缺失 | 增加最近任务遮盖、系统身份验证、离开后重锁和隐藏提示中的书名。 | [PrivacyAccess](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/PrivacyAccess.swift) |
| 05 | 本地备份与恢复 | 缺失 | 先能导出、验证并预览恢复进度和导入副本。再做增量自动备份、加密记录和恢复码。 | [BackupSheet](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/BackupSheet.swift) |

**验收示例**　在第 68 页试读到末页或用无痕模式阅读，退出后仍为 68。跳到第 5 页可返回 68，翻到 6 后离线重启恢复 6。恢复备份前能核对书目和页码。

### 2. 让常读的书容易找回 · P1

先保留页和书，再扩展整理入口。收藏与待读先存在本机。

| 编号 | 功能组 | Android 1.0.0 | 还要做什么 | iOS 源码 |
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

| 编号 | 功能组 | Android 1.0.0 | 还要做什么 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 12 | 阅读方向与手势 | 部分 | 能滑动、点两侧和缩放。补右起阅读、点击区大小、工具栏横滑、下拉或双指退出及手势引导。 | [InteractionPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/InteractionPreferences.swift#L32) |
| 13 | 默认和单书设置 | 部分 | 现为固定黑底、适配整页、前后各预载一页。补按书覆盖、命名方案、适宽、亮度、常亮、工具栏及预载 0–3 页。 | [ReaderPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/ReaderPreferences.swift#L108) |
| 14 | 选页与读完衔接 | 部分 | 详情可展开全部缩略图，阅读器有底部缩略图，完读可重读。还缺阅读器全页总览、结束面板、下一本和返回来源列表。 | [ReaderScreen](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/ReaderScreen.swift#L831) |
| 15 | 纵向连续阅读 | 缺失 | 增加条漫布局和可见区域按需加载，续读时恢复页内位置。 | [StripSurface](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/StripSurface.swift) |
| 16 | 本页操作 | 缺失 | 长按复制、保存或分享原图，选择书籍封面。后续翻译层不能改写原图。 | [PageActions](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/PageActions.swift) |

**验收示例**　一本书从右向左读，另一本保留默认方向。切换书籍、重启和换布局都能找回对应的页。

### 4. 改善发现与搜索 · P1

沿用公开访客能力。标签先统一，再接筛选、榜单和关注。

| 编号 | 功能组 | Android 1.0.0 | 还要做什么 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 17 | 搜索与翻页 | 部分 | 支持标题、关键词、编号、最新和手动翻页。补作品和页码链接、最近搜索、自动续页、下拉刷新与排队提示。 | [Discovery](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Discovery.swift) |
| 18 | 详情信息与关联 | 部分 | 已显示标题、首位作者、页数和缩略图。补语言标记、可展开分类标签、相关作品、复制编号和分享链接。 | [Detail](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Detail.swift#L46) |
| 19 | 条件筛选 | 缺失 | 按语言、作者、页数、收藏数、标签包含或排除、书库状态及阅读进度组合筛选。 | [FilterSheet](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/FilterSheet.swift#L19) |
| 20 | 热门与排行榜 | 缺失 | 今日热门及日、周、月、总榜，保留原名次，支持筛选、缓存和刷新。 | [Discovery](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Discovery.swift#L216) |
| 21 | 标签目录与关注 | 缺失 | 按分类查标签、置顶、排除、关注组合条件、去重新作及新内容提示。 | [TagDirectory](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/TagDirectory.swift) |

**验收示例**　作品链接可定位目标页。按语言、页数和排除标签缩小结果，进入详情再返回仍保留位置与筛选。

### 5. 管理来自不同位置的文件 · P2

先加只读文件来源，再处理重复、失效和授权变化。

| 编号 | 功能组 | Android 1.0.0 | 还要做什么 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 22 | 导入入口与格式 | 部分 | 现限单个 CBZ 或图片 ZIP。补多选、散图、图片目录、从文件管理器或分享入口打开，并实测大书上限。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L466) |
| 23 | 只读挂载 | 缺失 | 按原位置访问单本或目录，浏览子目录，刷新、重新授权及卸载。 | [MountedBooks](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Storage/MountedBooks.swift) |
| 24 | 本机元数据与检索 | 部分 | 已读 ComicInfo 书名。补作者、系列、语言与标签，支持编辑展示信息、按编号和标签检索。 | [ComicMetadata](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Storage/ComicMetadata.swift#L22) |
| 25 | 重复、失联和修复 | 部分 | 现按整个文件摘要拦截相同副本。补内容重复、失效文件检查、重关联和修复。 | [FilesReview](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/FilesReview.swift) |
| 26 | 存储与缓存管理 | 部分 | 已有解码上限和内存缓存。增加占用明细、可调缓存上限和手动清理，保留离线书及进度。 | [LibraryPreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/LibraryPreferences.swift#L86) |

**验收示例**　撤销目录权限后能重新授权。重命名或移动文件时先让用户确认匹配，保留进度且不改外部文件。

### 6. 接入账号和授权离线阅读 · P2

先隔离账号书库和凭据，再做站点写入与下载。访客阅读保持独立。

| 编号 | 功能组 | Android 1.0.0 | 还要做什么 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 27 | 账号与书库隔离 | 缺失 | 支持官网授权或手动连接 API Key、验证、安全保存、切换与移除账号、独立书库及头像。 | [Accounts](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/Accounts.swift) |
| 28 | 官网收藏同步 | 缺失 | 按账号同步，处理确认失败、重试、站点收藏顺序和浏览时的列表稳定性。 | [ShelfStore](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/ShelfStore.swift#L624) |
| 29 | 授权下载与队列 | 缺失 | 登录后按权限保存整本或从当前页到结尾，支持队列、优先级、暂停、恢复、失败重试和仅 Wi-Fi。 | [Transfers](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/Transfers.swift#L4) |
| 30 | 离线检查与导出 | 缺失 | 显示已存范围、检查坏页、补齐缺页、移除下载及导出完整 CBZ。 | [Shelf](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Shelf.swift#L649) |

**验收示例**　切换账号不串书。断网后只显示实际可读的页段，重连可补齐和校验，导出后能重新导入。

### 7. 扩展阅读布局与书库整理 · P2

处理横屏配对、辅助显示和多版本切换。只在能确定对应关系时迁移位置。

| 编号 | 功能组 | Android 1.0.0 | 还要做什么 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 31 | 双页与自动布局 | 缺失 | 横屏自动或手动双页，处理封面、跨页图、配对起点与左右顺序。 | [Reading](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Reading.swift#L119) |
| 32 | 画面与阅读辅助 | 缺失 | 裁白边或黑边、逐格分镜、黑白和彩色夜间效果、亮白压暗及休息提醒。 | [ReadingAids](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/ReadingAids.swift#L69) |
| 33 | 多版本与来源切换 | 缺失 | 关联和拆分不同版本、折叠同作品，保留各自进度并支持手动页码对齐。 | [VersionPicker](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/VersionPicker.swift) |

**验收示例**　同书两个译本在拆分前后分别保留书签与原有进度。横竖屏切换不因配入末页而误判读完。

### 8. 增加跨设备能力、探索和翻译 · P3

先验证数据互通和隐私边界，再单独评估推荐效果与端侧模型。

| 编号 | 功能组 | Android 1.0.0 | 还要做什么 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 34 | 共享目录同步 | 缺失 | 配对、按范围合并书签与记录、预览冲突并可回退。按内容识别本机作品，不传漫画原件。 | [SyncSettings](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/SyncSettings.swift) |
| 35 | 探索与反馈 | 缺失 | 今日推荐、按收藏和按起点书探索，提供推荐理由、换批、看过、少看、语言偏好与可撤销屏蔽。 | [Explore](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Explore.swift) |
| 36 | 设备端文字识别 | 缺失 | 提取和复制原文，支持漏字补识、框选及单段校正。 | [PageActions](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/PageActions.swift#L127) |
| 37 | 翻译与嵌字 | 缺失 | 按语种准备资源、逐段翻译、原文对照、术语、重译及安全嵌字，允许随时看原图。 | [PageTranslation](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Reader/PageTranslation.swift#L46) |

**验收示例**　同步冲突可回退。关闭学习后偏好不再变动。缺语言资源时仍可查看原图和原文，不阻塞翻页。

### 9. 完善首次体验与个性化 · P3

设置入口随功能加入。完整的设置检索、主题和演示内容最后补齐。

| 编号 | 功能组 | Android 1.0.0 | 还要做什么 | iOS 源码 |
| --- | --- | --- | --- | --- |
| 38 | 独立离线演示 | 缺失 | 提供独立的离线示例书库，避免示例记录混入个人进度。 | [DemoCatalog](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/DemoCatalog.swift) |
| 39 | “我的”与设置检索 | 缺失 | 按关键词查设置、最近使用、分操作触感和短提示控制。 | [Preferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/Preferences.swift#L242) |
| 40 | 外观和导航 | 部分 | 已有系统深浅色及固定双标签。补主题色、图标、启动栏目、导航收起及常用快捷操作。 | [AppearancePreferences](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Features/AppearancePreferences.swift) |

**验收示例**　首次启动可选离线试用。恢复偏好不清空书库，设置可搜索，深色和大字号下主要操作仍可达。

## 实现时容易混淆的边界

1. **进度语义。** 当前 [详情缩略图](../app/src/main/java/io/github/styxyyc/nhshelf/Details.kt#L88)会直接进入正式阅读，[阅读器](../app/src/main/java/io/github/styxyyc/nhshelf/Reader.kt#L224)在图片解码并停稳后调用[进度保存](../app/src/main/java/io/github/styxyyc/nhshelf/ShelfModel.kt#L106)。引入试读和回看后，原有[离线回归脚本](../qa/Verify-Reader.ps1)跳到第 68 页时应先主动确认该页，再退出。另加一条不确认时仍保留旧页的用例。
2. **作品身份。** [Android 本机 ID](../app/src/main/java/io/github/styxyyc/nhshelf/Library.kt#L159)取整个压缩包的摘要。[iOS 同步](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/SyncRecord.swift#L29)通过内容标识匹配本机作品。先保留旧 ID 并增加可验证的映射，避免重新打包后产生重复记录。共享目录同步、完整备份和官网收藏是三套独立操作，尚未验证跨平台互通。
3. **容量差异。** [Android 本机导入](../app/src/main/java/io/github/styxyyc/nhshelf/ComicArchive.kt#L46)限制为 4096 页、单图 32 MiB、压缩包和图片展开合计各 1 GiB。[iOS 上限](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/Core/Models.swift#L321)分别为 20,000 页、48 MiB、2 GiB。先用低内存手机验证解码、内存和空间不足时的行为，再决定是否调高。
4. **访客与下载。** [Android 访客接口](../app/src/main/java/io/github/styxyyc/nhshelf/Catalog.kt#L159)和[发现页](../app/src/main/java/io/github/styxyyc/nhshelf/Discovery.kt#L44)只提供浏览和阅读。iOS 在[入队前](https://github.com/styxyyc/NHShelf/blob/2e396c675be1709a78eb8f0dbaa56204588d239e/iOS/NHShelf/State/Transfers.swift#L4)检查站点账号。先完成账号隔离和授权，再做站点下载。相邻页预载不计作永久离线保存。
