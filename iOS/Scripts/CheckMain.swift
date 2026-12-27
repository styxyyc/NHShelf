#if canImport(NHShelf)
@testable import NHShelf
#endif
import Foundation

@main
struct CheckMain {
    @MainActor static func main() async throws {
        try Checks.reading()
        try await Checks.followRaces()
        print("PASS  关注替换、分页重试、隐私切换和迟到响应隔离")
        try await Checks.syncSnapshots()
        print("PASS  合并期间新加书签、回读和下载均使旧快照失效，空交换不重复落库")
        #if os(macOS)
        try await Checks.continueContrast()
        print("PASS  纯白封面下的续读卡页码对比度")
        #endif
        try await Checks.resumeSyncAfterPrivacy()
        print("PASS  隐私冷启及启动试读结束后恢复已有同步连接")
        try await Checks.recoverImports()
        print("PASS  Private import repair, identity and progress")
        try await Checks.readingIntentSync()
        print("PASS  延后启用历史、停留与旋转、重读较早页、标为未读、保留完读事实与明确清空")
        try await Checks.encryptedExchange()
        print("PASS  双端自选目录加密交换、密钥隔离、旧任务拦截、检测损坏及停止同步")
        try await Checks.syncMerge()
        print("PASS  双端第 38 页、离线书签、早页重读、删除、过期记录、冲突回退及旧备份差异")
        try await Checks.recovery()
        print("PASS  备份清单、损坏与缺件、云端占位、空间不足、恢复隔离和失败回滚")
        try await Checks.privateSession()
        print("PASS  全局隐私、试读、无痕及本机缓存和备份隔离")
        try await Checks.lockLifecycle()
        print("PASS  隔离模拟认证、冷启动遮盖、四档超时、权限弹窗、取消重试与禁用保护")
        try await Checks.downloadPriorities()
        print("PASS  下载排序和优先级、批量重试、容量边界与 Wi-Fi 请求隔离")
        try await Checks.offlineRanges()
        print("PASS  合成远端逐页保存、中断重试、离线重启、缓存清理、缺损修复与 CBZ")
        try await Checks.readingQueues()
        print("PASS  进入时冻结书单和系列卷序、去重、无痕续读和回到原列表")
        try await Checks.visualAids()
        print("PASS  裁边保护、横竖分镜与阅读方向、原图映射、黑白与彩色、前台计时")
        try await Checks.reviseDialogue()
        print("PASS  单气泡校正、迟到响应、按书术语、标记损坏与字号边界")
        try await Checks.difficultText()
        print("PASS  注音隔离、同气泡还句、小假名、邻近对白边界、局部重识与空白页")
        try await Checks.localIdentity()
        print("PASS  同名、同内容、挂载改名保留进度、展示元数据与冲突保护")
        try await Checks.followAndLists()
        print("PASS  关注增量、重叠组合、六类智能书单、批量引用和删除隔离")
        try await Checks.versionRelations()
        print("PASS  同卷异译、异卷、插页、逐页对齐、拆分撤销与独立收藏")
        try await Checks.shelfContinuity()
        print("PASS  5,020 本书库第 300 本的相对位置、相邻回退和分栏偏好隔离")
        try await Checks.exploreContinuity()
        print("PASS  探索历史、语言独立降权、已看过与跨批次撤销")
        try await Checks.readingContinuity()
        print("PASS  100 页续读、跳返、预览、无痕、完读与条漫锚点")
        try await Checks.translationLayout()
        try await Checks.recognizePage()
        print("PASS  Vision 文字定位、横排与竖排分组、繁简转换、译文位置、取消与设置迁移")
        if CommandLine.arguments.contains("--stress-translation") {
            try await checkTranslationQueue()
        }
        try Checks.recommendationRules()
        print("PASS  推荐信号、去重、阅读阈值、按日曝光、独立队列与旧版迁移")
        try await Checks.removedCandidates()
        try await Checks.detachedCandidate()
        try await Checks.recommendationOrigins()
        try await Checks.savedWeeklyRanks()
        try await Checks.interruptedFavorites()
        for scenario in Checks.RankingScenario.allCases { try await Checks.rankingTransitions(scenario) }
        print("PASS  删除与卸载、推荐来源、收藏中断、跨日榜单与分类重试")
        try await Checks.queueFlow()
        print("PASS  连续换批、反馈、回看、预取与自动接续")
        try await Checks.sourceRaces()
        try await Checks.firstFavoritePage()
        try await Checks.recommendationCache()
        print("PASS  起点切换与迟到响应、本地匹配、榜单缓存与过期回退")
        print("PASS  阅读布局、翻页、旋转、手势与搜索")
        try await Checks.preferences()
        print("PASS  旧版设置迁移、触感模式、隐私开关、推荐与阅读统计")
        try await Checks.directoryAndPriority()
        print("PASS  标签目录离线回退、优先级、短等待和按操作撤销")
        try await Checks.network()
        try await Checks.rankings()
        try await Checks.languageFlags()
        print("PASS  四周期榜单、分页去重、保留名次、缓存隔离、繁简识别和语言筛选")
        print("PASS  API、限速、收藏确认、凭据隔离与分段续传")
        try await Checks.discoveryCovers()
        print("PASS  发现页提前缓存封面、翻页阈值与请求复用")
        try await Checks.pageCache()
        try await Checks.slowPages()
        print("PASS  慢网中回翻复用、跳过排队旧页、内存告警落盘与手动清理隔离")
        try await Checks.largePages()
        print("PASS  相邻页预载、回翻复用、缓存上限与内存回收")
        try await Checks.storage()
        print("PASS  离线重启、缓存清理、图片、CBZ 与损坏处理")
        try await Checks.folders()
        try Checks.folderIdentity()
        try await Checks.cloudFolders()
        print("PASS  只读挂载、目录授权、云端占位、封面零下载、单本按需读取与重启")
        try await Checks.state()
        print("PASS  收藏并发、过期响应、回滚、暂停续传和组合筛选")
        try await Checks.favoriteOrder()
        print("PASS  收藏同步三页、浏览位置、同值排序、主动收藏与重启")
        try Checks.repeatedFavoriteSync()
        print("PASS  5,020 本混合收藏连续同步 20 轮，逐项核对当次位置、站点顺序、增删和重新载入")
    }

    private actor Requests {
        var pages = [Int]()
        func mark(_ page: Int) { pages.append(page) }
    }

    // Exercise the production OCR queue without installing a translation
    // model, opening anyone's library, or contacting a remote service.
    @MainActor private static func checkTranslationQueue() async throws {
        let image = try Checks.ocrFixture(chinese: true)
        let requests = Requests()
        let owner = ReaderTranslations()
        let options = ReaderTranslationOptions(enabled: true, source: .traditional)
        guard let session = owner.session(options, hint: nil) else {
            throw CheckFailure(description: "Missing translation session")
        }
        func start(_ page: Int) -> Task<TranslationResult?, Never> {
            let job = ReaderTranslations.Job(key: session.key(page), revision: session.revision)
            return Task {
                await owner.request(job, hint: nil) {
                    await requests.mark(page)
                    return image
                }
            }
        }
        var turns = [Task<TranslationResult?, Never>]()
        for page in 1...36 {
            turns.last?.cancel()
            turns.append(start(page))
            try await Task.sleep(for: .milliseconds(55))
        }
        guard case .ready(let captions) = await turns.last?.value else {
            throw CheckFailure(description: "Last visible page has no translation")
        }
        try check(captions.contains { $0.translation.contains("这本书") }, "visible page translated")
        for turn in turns.dropLast() { try check(await turn.value == nil, "cancelled page returned") }
        try check(await requests.pages == [36], "scrolled-off pages entered OCR")
        print("PASS  每 55 毫秒翻页，连续 36 页只有最终停留页进入识别")

        let samePage = (0..<16).map { _ in start(37) }
        try await Task.sleep(for: .milliseconds(60))
        for task in samePage.prefix(8) { task.cancel() }
        func verify(_ result: TranslationResult?, page: Int) throws {
            guard case .ready(let lines) = result, lines.map(\.translation) == captions.map(\.translation) else {
                throw CheckFailure(description: "Incorrect translation for page \(page)")
            }
        }
        for task in samePage.dropFirst(8) {
            try verify(await task.value, page: 37)
        }
        try check(await requests.pages == [36, 37], "duplicated OCR")
        for page in 38...61 {
            try verify(await start(page).value, page: page)
        }
        let remaining = (36...61).filter { owner.result($0, options: options) != nil }
        try check(remaining == Array(38...61), "wrong translation cache window")
        let old = start(62)
        try await Task.sleep(for: .milliseconds(60))
        owner.reset()
        try check(await old.value == nil, "stale translation after reset")
        try check((36...62).allSatisfy { owner.result($0, options: options) == nil }, "cache survived reset")
        print("PASS  同页 16 次请求、8 次取消、一次识别，24 页内存上限、关闭清空与旧任务隔离")
    }
}
