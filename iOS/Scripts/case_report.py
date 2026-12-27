"""Render a bilingual case inventory from both verified XCTest reports."""
from argparse import ArgumentParser
from collections import Counter
import json
from pathlib import Path
from tempfile import TemporaryDirectory

from select_simulators import family_for
from test_inventory import declared_cases, verified_cases
from upgrade import ROOT, BASELINE, unpack

DESCRIPTIONS = """# 发现、目录与排行
ClassifiedTagsAndLater 分类标签和待读
DefaultExpandedTags 默认展开偏好
DiscoverRankings 发现页排行入口与周期
RankedListAndFlags 榜单名次和语言标记
TagDirectoryAndBrowse 标签目录、翻页和进入作品
DirectoryAndPriority 目录缓存、排队优先级和取消
DiscoveryCovers 发现封面加载和探索快翻后的请求顺序
DimmedArtworkKeepsLanguageMark 标为读完、淡化和重启后保留语言角标亮暗范围
ExtendedTagLayout 扩展标签布局
LanguageFlags 语言标记解析
RankingAppend 排行追加结果
RankingMidnight 榜单日期切换
RankingOffline 离线排行
RankingRefresh 榜单刷新
RankingSourcesAndCache 排行来源与缓存
RankingTags 排行标签
SavedWeeklyRanks 保存的周榜
RequestQueueDoesNotCoverControls 排队时底部控件仍可操作
# 继续阅读、详情和进度
ContinueHasIndependentButtons 详情和续读的独立热区、双击和跳页键
ContinueLargeTextAndHide 大字号、隐藏和找回
TouchTargetsAndLargestTypeActions 查看全部、跳过和去发现的触控区及最大字号探索
ContinuePressAndMargins 横滑、留白、固定和取消固定
ContinueTrailingSpace 书形键上下空白的点按与长按
DetailTagsAndInlinePreview 详情标签、首屏预览和展开收起
VeryLongPreview 超长标题、五千页展开、两种试读、末页定位和重启
HundredPageOfflineResume 百页书离线恢复
HundredPagePreviewAndResume 百页书试读、确认和重启
HundredPageSpreadPrivacyAndStrip 百页书双页、无痕和条漫
LargeTypeJumpAndProvisionalPage 最大字号下续读卡截字检查、临时跳页、跳返和试读
MaximumTypeNumberJump 最大字号的页码、滑块、光标、越界保护、全选和跳返
LargestTypeLongJumpAndSearch 最大字号续读卡与跳页显示四位页码、输入并返回，核对书架和下载的搜索框
MissingMountResumeAndRefresh 续读时来源暂缺与重新扫描
MountedShelfAndContinue 挂载书及接续阅读
OfflinePreviewCommit 断网副本试读和转正式阅读
SpreadPreviewCommit 双页试读和转正式阅读
StripPreviewCommit 条漫试读和转正式阅读
ReadingContinuity 临时位置、落盘、重读和完读
ReadingQueues 来源顺序、缺失项及接续
CoverCommands 封面菜单和辅助操作的命名、详情、队列、进度、隐藏与隐私
LongPressBookPreviewAndRead 书目长按预览和阅读
# 探索与推荐
ExplorationAndFavoriteStayInSync 探索和收藏联动
ExploreAuthorNavigation 从探索进作者再返回，iPad 标签滑动和换书
LongExploreTagStrip 每本多 40 个标签，平板末尾标签、返回及换书复位
ExploreFromReaderAndRelaunch 从阅读器探索和重启
ExploreHistoryAndSeen 浏览历史和已看过
ExploreLess 少看范围、修改与撤销
ExplorePreferencesAndExclusions 推荐偏好和排除
ExploreSwipeAndPreview 左右切换、横屏、长按进入详情和标签可见性
LandscapeDetailAndReturn 深色横屏直接进详情、作者跳转和返回位置
ExploreVerticalReadBar 竖拖与阅读按钮位置
ExploreWhitespaceSwipe 从空白区域开始横滑
ExploreWithLargerText 大字号浏览探索
SelectSeedAndPersonalize 选书和个性化
DetachedCandidate 候选移出后的推荐行为
ExploreContinuity 跨批反馈、撤销和历史
RecommendationCache 推荐缓存
RecommendationOrigins 推荐来源
RecommendationRules 排序依据和推荐规则
RemovedCandidates 候选移除
# 书架、收藏和查找
BatchSelectionAndStats 批量选择与统计
FavoriteQueuesAndReview 收藏队列和回看
FavoritesStayPutDuringSync 后台同步期间的浏览位置
FollowCombinationAndLists 组合关注、取消和书单
LargeCoversFillWidth 大封面布局
LargeShelfRestoration 第 300 本附近的锚点恢复
LocalTiming 本机界面响应采样
ManualVersionSwitchAndSplit 关联、阅读中切换、拆分和撤销
SearchAndReading 搜索与阅读
SearchLinkAndHistory 标题与页码链接、最近搜索重选及去重
DeferredNumberLookup 延时编号直达及换词后旧请求隔离
ShelfSectionSwipes 切栏和多选手势优先级
FirstFavoritePage 收藏首屏
FollowAndLists 关注、书单与智能条件
FollowRaces 关注替换、翻页重试、隐私切换和迟到结果隔离
InterruptedFavorites 收藏同步中断
RepeatedFavoriteSync 大书库多轮同步
ShelfContinuity 分类独立记忆
ShelfTransitions 书架状态切换
SourceRaces 旧来源的迟到结果
StableFavoriteOrder 收藏显示顺序
VersionRelations 卷号、聚合、手动对齐与独立收藏
# 阅读操作与画面
PressedPageActionsAndJump 长按书页菜单和跳页
ReaderDefaultsPrivacyAndStorage 阅读默认设置、隐私和存储
ReaderKeyboardControls 阅读键盘、页码优先、关闭阅读后搜索及输入中不重复入栈
ReaderRotationAndBookmarks 旋转和书签
TapZonesSwipeAndImmersion 点按区域、翻页和沉浸阅读
ToolbarSwipeAndExit 工具栏手势和退出
LargePageCacheAndZoom 大图缓存和缩放
LayoutAndNavigation 阅读布局和导航
ReaderCache 书页缓存
ReaderViewportPreloading 可视区域和预加载
SlowPageReversal 慢网下折返和队列复用
VisualAids 裁边、分镜、显示处理和计时
LandscapeRegroupingAndPhysicalRTL 横屏重排和从右起读
ReaderKeyCommands 阅读组件快捷键
StripResizeAndVirtualization 条漫尺寸变化与按需加载
VisiblePageLifecycle 实际书页显示与回收
# 文字、翻译和嵌字
AutomaticTranslationPreferences 自动翻译偏好
LetteringEditsAndPanelZoom 逐段编辑、框选与分镜缩放
ReadingTextFromPressedPage 长按页图提取文字
DifficultText 困难文字与分组
PrintedText 印刷文字识别
ReviseDialogue 气泡校正和返回标识核验
TranslationLayout 文字排布、批量译文匹配与两种系统策略的实际返回
AutomaticLetteringWithVision Vision 和原位嵌字
JapaneseComicLayout 日文识别、策略状态和参考译意排版
LetteringAndZoom 缩放后的嵌字位置
# 导入、下载、挂载和文件
DownloadAndRelaunch 下载和重启
IncomingCBZ 外部 CBZ 打开
LocalComicsDirectory 本机漫画目录
MountedMetadataAndRecovery 挂载元数据和修复
PartialDownloadAndCheck 部分下载和检查
CloudFolders 云端占位状态
DownloadPriorities 下载优先级
DropImport 拖放数据提供者
LocalIdentity 来源、同名和重复内容
LocalLibraryAndArchives 本机书库和压缩包
MountIdentity 挂载文件身份
MountedFolders 目录挂载、重启与授权
OfflineRanges 部分离线区间、损坏检测和修复
QueueFlow 队列流程
RecoverImports 恢复导入文件
# 账号、隐私、备份和同步
AccountAvatar 头像入口、取消侧滑、边缘返回后复核搜索和列表
BackupVerificationAndPreview 验证备份、恢复预览及确认
GlobalPrivacyAndResume 全局隐私模式和续读
LockedColdLaunch 冷启遮盖、系统认证取消和重试
LockedAtLargestSize 最大字号取消系统认证、横竖屏重试、外部文件遮盖
SyncSetup 同步设置说明和准备
APIBoundaries 模拟接口边界
AutomaticBackupUnlock 自动备份解锁
EncryptedExchange 两端交换和错误隔离
LockLifecycle 锁定、宽限期、迟到的认证和时钟回退
PreferencesAndPrivacy 偏好和隐私
PrivateSession 隐私会话边界
ReadingIntentSync 阅读意图和过期进度
Recovery 备份验证与恢复
ResumeSyncAfterPrivacy 隐私结束后恢复连接
SyncController 同步控制与持久化
SyncMerge 离线修改、冲突、删除和重连
SyncSnapshots 合并期间的本机新修改
WebsiteLoginSelection 网站登录入口选择
# 导航、iPad、设置与外观
AdaptiveDetailAndKeyboardSearch 自适应详情和键盘搜索
ChangingAppIconOnSimulator 模拟器图标选择
CollapsingNavigation 导航收起和恢复
IconLargerText 大字号图标选择
PreferencesAndHaptics 我的首屏完整性、设置和触感开关
SettingsSearchAndRecent 设置查找、手机取消复位、最近使用和最大字号末项
TabReturnAndShortcut 栏目回顶和长按捷径
WideShelfSelection 宽屏书架和并排详情
FlagAssetsAndSizing 标记资源和尺寸
PhoneAndTabletIconCatalogs 两类设备的图标资源"""
SUITES = {"NHShelfTests":"逻辑","NHShelfUITests":"界面","ReaderSurfaceTests":"阅读组件"}
OPT_IN = {"NHShelfUITests/testSystemFolderPicker()"}


def inventory():
    with TemporaryDirectory(prefix="NHCases-") as temp:
        old = unpack(BASELINE,Path(temp))
        legacy = declared_cases(old)
        current = declared_cases(ROOT)
        for directory, ids in ((old,legacy),(ROOT,current)):
            if declared_cases(directory,mount_fixture=True)-ids != OPT_IN:
                raise ValueError("单独的文件系统测试不完整")
    if not legacy.issubset(current):
        raise ValueError("缺少旧测试 "+str(legacy-current))
    pending = {key.split("/test",1)[1][:-2]:key for key in current}
    groups = {}
    rows = None
    for line in DESCRIPTIONS.strip().splitlines():
        code, title = line.split(" ",1)
        if code == "#":
            rows = groups[title] = []
        else:
            key = pending.pop(code)
            suite, name = key.split("/")
            rows.append((key, name[:-2], SUITES[suite], title, "沿用" if key in legacy else "新增"))
    if pending or sum(map(len,groups.values())) != len(current):
        raise ValueError("测试说明未覆盖所有方法 "+str(pending))
    print(f"PASS  原有 {len(legacy)} 项，现有 {len(current)} 项，每项有说明，系统选取用例独立保留")
    return legacy,current,groups


def render(root,legacy,current,groups):
    results = json.loads((root/"Simulator/results.json").read_text())
    devices = {family_for(row["device"]["modelName"]):row for row in results}
    if len(results)!=2 or set(devices)!={"iphone","ipad"}:
        raise ValueError("需要两机各自的结果")
    for entry in results:
        cases = verified_cases(entry, current, include_retests=True)
        if set(cases) != current or any(record["result"] != "Passed" for record in cases.values()):
            raise ValueError("通过项核验失败")
    retries = sum(row["failedTests"] for row in results)
    counts = Counter(SUITES[key.split("/")[0]] for key in current)
    lines = ["# 两机回归明细","",
             f"两台模拟器各执行 {len(current)} 个测试方法。完整轮共 {2*len(current)} 项，"
             f"通过 {2*len(current)-retries} 项，失败 {retries} 项，跳过 0 项。"
             + (f"随后单独复测全部 {retries} 项失败方法，均通过。原始失败保留在下表和结果文件中。" if retries else "")
             + "最终每项均有通过记录。"
             f"每台有 {counts['逻辑']} 项逻辑、{counts['阅读组件']} 项阅读组件和 {counts['界面']} 项界面测试。",
             "",f"用已核对摘要的 1.4.0（5）源码建立方法清单。沿用 {len(legacy)} 项，新增 {len(current-legacy)} 项。"
             "沿用表示保留方法，部分断言按新交互调整。例如点详情缩略图先进入试读。需要外部文件应用的 `testSystemFolderPicker` 单独运行，未计入此表。",
             "","秒数来自 [Xcode 测试结果](Simulator/results.json)。每条包含用例启动、等待和断言等开销。"
             "界面操作的专门计时见[响应对照](响应对照.md)。用例标题仅标明覆盖范围，实机和在线服务的验证边界见[验收记录](验收.md)。","",
             "| 模拟器 | 运行时 | 完整轮结束时间 | 通过 / 失败 | 复测结束时间 |","|---|---|---|---|---|"]
    for family in ("iphone","ipad"):
        row = devices[family]
        d = row["device"]
        lines.append(f"| {d['modelName']} | {d['osVersion']}（{d['osBuildNumber']}） | {row['finished']} | "
                     f"{row['passedTests']} / {row['failedTests']} | {row.get('retest',{}).get('finished','无复测')} |")
    def seconds(family,key):
        def duration(record):
            value = record["seconds"]
            return "<0.001" if value<0.001 else f"{value:.3f}"
        row = devices[family]
        first = duration(row["tests"][key])
        if row["tests"][key]["result"] == "Failed":
            return f"失败 {first} → 复测通过 {duration(row['retest']['tests'][key])}"
        return first
    for section, rows in groups.items():
        lines.extend(["",f"## {section}（{len(rows)} 项）","",
                      "| 核对内容 | 测试方法 | 类别 | 版本 | iPhone 秒 | iPad 秒 |",
                      "|---|---|---|---|---:|---:|"])
        for key, name, suite, title, since in rows:
            lines.append(f"| {title} | `{name}` | {suite} | {since} | {seconds('iphone',key)} | {seconds('ipad',key)} |")
    return "\n".join(lines)+"\n"


if __name__=="__main__":
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("release",type=Path,nargs="?",help="omit to only compare source inventories")
    args = parser.parse_args()
    source = inventory()
    if args.release:
        path = args.release/"回归明细.md"
        path.write_text(render(args.release,*source))
        print("PASS  两机实测与清单逐一匹配，已生成",path.name)

