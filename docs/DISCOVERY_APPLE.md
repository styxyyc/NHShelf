# Apple 发现与探索迁移对照

基线 core-discovery feebf3d，包含 Apple 6fd85ae。以下路径相对 iOS/NHShelf。只传经 Swift 选择的候选和画像特征给进程内 nh_discovery，不传账号、路径、凭据或完整书库。Swift 继续管理网络、授权、状态、持久化、展示与交互。

## 候选与发现

- State/RecommendationEngine.swift 的 prepare、plan、adapt 和 Core/RecommendationProfile.swift 的 recommendationInput、topics。今日请求日、周、总榜。收藏额外最多两个主题，无可用收藏提示 noFavorites。相似模式需要种子，加站点相关和种子主题。已有 related 时不再请求同一来源。主题按轮次交替热门和日期、最多轮换 5 页，榜单最多 10 页。自动语言取种子首语言或收藏加权多数，自动总榜不限语言。全本地收藏只用可用导入或挂载，本地种子在非演示环境可混合站点编号和标签查询，远端来源最多两个，绝不以文件名查询。
- topics 的五类权重按标签、角色、原作、作者、社团分别为 1.15、1.03、1.05、1、0.68。乘 clamp(1.5−log10(max(1,count??500))/4.5,0.32,1.25)。收藏乘 1+1.4 exp(−i/21)，阅读强度≥0.5 仅补已有主题，乘 0.5 倍强度。前 12 条反馈中正向强度>0.05 乘 3。副主题按支持作品重叠折扣 1−0.55×重叠率，同类再乘 0.8，优先补强反馈主题。
- Network/Catalog.swift 的 fetchList、GalleryResponse.listing，Features/Discovery.swift 的 submit、apply。Lookup 分流关键词和编号跳页，关键词最多 512 字符、日期序，非隐私且允许才留最近 10 条。latest 每页 24，popular 独立单页，榜有日周月总，普通榜默认 25，语言榜 40，优先服务器 perPage。page 操作只给榜单传 ID、隐藏标志、偏移，先排隐藏再按 ID 去重，隐藏和重复仍占原始名次。跨页保留首名次。账号收藏原始完整性校验禁止预去重。
- State/CollectionsStore.swift refreshFollows 按站点标签去重，打开时 900 秒内跳过，手动刷新、重试和下一页独立。Core/Collections.swift mergeFollows 过滤失效本地源及不匹配项，按上传时间降序、远端 ID 降序再键排序，最多 1200。Storage/RecommendationCache.swift fresh、suggestion 今日同日 4 小时，周榜与日期主题 12 小时，其余 24 小时，过期候选不计榜位。

## 画像和分数

Core/Recommendations.swift 的 BookTraits、Suggestion.merge、eligible。五维固定为标签、角色、原作、作者、社团。去首尾空白、小写，按标签 ID 去重，本地 category/series/publisher 对应 tag/parody/group。未知非语言 ID 用 U+001F 加数字，不展示。多源同 ID 合并最佳非零名次和 related。排除种子、待处理、传输、收藏及曾收藏、待读、完成、失效来源和相应在线下载记录。曝光 14 天、反馈、其他保留批次由 Exploration.omitted 决定。强制语言、排除词与标签完整性、确认版本图和 EditionIndex 留在 Swift。相似候选须相关、非标签维命中或命中至少 min(2,种子普通标签数) 个普通标签且种子有普通标签。

Core/RecommendationRanker.swift 的 RecommendationBackground、TasteProfile.init/affinity、score、rank 为计算依据。以下 i 从 0 开始。

- 完整池稀有度 clamp(0.54 ln((N+2)/(df+1))+0.36,0.36,1.75)，未知标签再乘 0.55。背景频率按每本 min(1,5/最大作者频次) 平衡，分子加 0.5、分母加 1。标签匹配为交集权重和除以两侧权重和的几何平均，其余维相交即 1。相似度点积权重 [0.62,0.09,0.10,0.14,0.05]。组合 C=clamp((Σ交集 max(0,w−0.60)−0.75)/3.4,0,1)。
- 收藏按 ID 去重，强度 (1+0.5 exp(−i/45))，连续重叠作者乘 0.6，近期再乘 exp(−i/17)。每维均摊除以词数平方根，log1p 后按维最高值归一。收藏有标签质量 M 决定置信度 c=M/(M+11)。近期锚点最多 24，同作者最多 8，之后按 max(1,(收藏数−24)整除12) 步长取最多 12 个长期锚点。
- 标签总体、近期概率均用背景 p=max(0.002,频率或0.01) 做 3 份平滑，按 0.67/0.33 混合求相对 p 的正对数提升。可靠度 min(1,提升/1.9)×(0.35+0.65×支持量/(支持量+2))。令 S=0.7×可靠度+0.3×归一历史×min(1,w/1.55)，先验 P=min(1,√(支持量/max(1,学习质量)))×min(1,6√p)。偏好=(cS+(1−c)P)×min(1,1.6(1−p))，近期增量=clamp(3×(近期−总体),0,1)。亲和取偏好加 0.14×近期增量的前四项和，除以 clamp(√标签数,2,3.6)，上限 1。其他维取最大。
- Core/Exploration.swift ReadingEvidence、signals。连续扩展阅读覆盖≥25%，半衰期 14 天，最多 40 条，已收藏乘 0.4，学习/近期系数 0.65/0.45，强度>0.1 另加 5.5 倍反馈。显式反馈最多 80 条，半衰期 30 天。喜欢学习 3 倍，已收藏 1.5 倍。反馈正向 30、负向 38，取最大正与最小负，不累罚。无标签同作者相似度下限 0.78。指定少看词直接取最强负值，指定语言减 13，已看和屏蔽不生成相似信号。
- Rust score 现接收五维及总日周权重对应的模式。今日 [16,4,5,6,4,8,36,21]，收藏 [61,5,6,8,4,6,5,5]，相似 [58,12,11,12,4,1,1,1]。相似按 98% 直接与 2% 个人，直接标签按 75% 匹配与 25% C，站点相关加 7，反馈乘 0.6。榜位 h=1/√(1+(r−1)/18)，无排名 0。今日扣日周贡献较小项的 65%，昨日扣 14。总榜取 max(h,0.8×min(1,ln(1+收藏量)/ln50001))，收藏模式缺测且无总榜用已测中位热度。语言命中收藏加 4，其余加 1.7。
- 收藏锚点 s=相似度+0.46C。连接分 max(近期最大,0.94×长期最大)×(50−33c)+max(sᵢ exp(−i/18))×(5+6c)。Swift 另按 ≤12、≤32、≤64、其余四档加 2.5c×档质量/最大档质量。作者隔至少 3 个作者段再现计回访，新作者新颖度 n=min(1,1.5×标签亲和)×(1−回访率)，加 n×(3+12d)，熟悉作者加 7×回访率×min(1,标签亲和+0.2)。
- rank 贪心逐本选，d=clamp(variety,0,50)/100，默认 0.2，批量默认 12、范围 1…24。本地大池预留 420。固定日、模式、轮次、种子、ID 的 jitter 乘 d×首张3或其余10，另加 8nd。非首张同上一作者直接扣相似16或其他24。其余惩罚乘 (0.64+1.8d)×广度（相似0.26、收藏0.18+0.94c、今日1）。作者重复 a 扣 5a+5(a−1)⁺+27(a−2)⁺，组别与原作各扣 2 倍重复、上限 10/8。另计最近似度×(8+23d)、集中与过量，奖励未覆盖偏好和新作者。精确上限见 rank 内 penalty、track。理由按贡献降序、文本升序取前三，连接≥9、正反馈>5、新颖度>0.6 可入选，无理由显示收藏数或探索新作品。

## Swift 边界与下一步

- State/ExploreSession.swift 的 showRecommendation、reactToRecommendation、adjustTail 和 Core/Exploration.swift 的 select、publish、restoreVote。按模式存当前与上一批、种子及轮次，曝光按本地日、访问最多 300。反馈只重排未看尾部，保留已看前缀。重复喜欢撤销，少看与已看移至下一本，屏蔽移除，撤销须仍是同一投票。Features/ExploreLess.swift 负责选择范围。FeedbackEvent.swift 和 State/Feedback.swift 仅负责触觉。
- ShelfStore.beginPrivateSession 使用临时探索、关闭阅读学习，退出恢复原会话。私密时不留搜索、曝光和投票。原设置、偏好、缓存、导航、文案、标签本地化和手势留 Swift。不要用空收藏替代隐私模式。
- 已接 page 与 score，每批最多 256 个候选，同序返回分项，失败回退 Swift。第二轮已通过 Scripts/apple-core.sh 启用 NHSHELF_DISCOVERY，旧静态库继续使用 Swift。建议 Windows 接下来提供批量画像学习、按完整背景与前缀的多样性重排、理由键及贡献、主题与批次决策。开放语言、排除项、学习开关、版本折叠、批量和多样性参数。Unicode 等价、译名和缺失标签规则未对齐前不替代 Apple 搜索筛选。
- iOS 下运行 bash Scripts/study.sh parity，使用离线 Mac 动态库。Scripts/DiscoveryParity.swift 固定合成输入，Tests/DiscoveryParity.json 保存迁移前 Swift 的 ID、最终分数乘百万取整及理由。含冷启动、相似、收藏、多样性、正负反馈、指定少看、禁用阅读学习、五维重合和重复 ID。隐私入口完整行为沿用 Tests/PrivacyChecks.swift privateSession，未重跑历史测试。

## 第二轮 · 正式 Apple 调用

- 公共分支仍为 feebf3d，Apple d5f8268。Release 真机及模拟器 ARM64 库均导出 nh_discovery，配套头文件和编译开关已生效。Xcode Debug 模拟器应用内确认链接，未归档。AppleCoreTests/testDiscoveryStaticParity 直接调用正式 RecommendationRanker，逐批断言 Rust 非空且分项有效。原 9 组 51 条 ID、分数乘百万取整、理由与顺序全部一致，未改预期文件。新增使用 charts 分项给本地化榜单理由排序。
- AppleCoreTests/testDiscoveryPageAndExposure 通过正式 Results.fetch 和 SiteCatalog，隔离 HTTP 输入 [1,2,3]、[2,4,5]。四次有效 page 调用包括两页榜单、跨页去重和探索候选过滤。作品 2 仍排第 2，作品 4 排第 5。前缀 1、曝光 2、排除 4 和重复池得到 [3,5]。已展示集合由 Swift 判定并传入，Rust 只按标记排除和去重，版本识别、语言及本地化匹配不变。
- 公共 Request 仅 Score、Page。personal、anchors、history、certainty、feedback.points 和 reduced 仍由 Swift 计算。下一步需要批量画像学习（含时间衰减、作者回访、篇幅）、带固定前缀的贪心重排和来源补充决策。原始对照见 Tests/DiscoveryParity.json 的 favorite、diverse、like、skip、less。当前 score 同序返回，不能用分数直接降序替代 rank。请保留点击撤销、已看前缀和语言降权语义。没有新增偏好记录或跨设备传输。
- [Apple 操作入口和现有截图](APPLE_UX_REFERENCE.md)。

## 连续浏览 · Apple 执行策略

- 最新、热门/榜单、搜索及标签作者列表共用 ResultsView。原先按单元格出现顺序向后排 10 张，反向时旧请求仍占用资源，每张未命中又等待 95 ms。现在用实际可见 ID 判断方向，取约 1.5 屏（6–24 张），列表 240、网格 640。队列起步等待 120 ms，单路低优先级，复用 SharedLoads 与 ImagePipeline。自动翻页开启、无筛选时提前 10–24 项（上限为已载入数的 2/3），稳定 140 ms 后执行。限制预取时保留末项按需翻页。
- 详情先复用同源已解码封面，继续加载目标尺寸，准备前 6 张相关推荐。探索沿用前方两张卡片，再准备第 3、4 张，剩余 min(5,max(3,批量/2)) 时准备下一批。后台、隐私、蜂窝、昂贵或受限路径不启动联网预热。预热不触发曝光、学习或历史写入。公共分支尚无预取决策接口。
- iPhone 17 Pro Max 模拟器 BrowseWindowTests 使用隔离 HTTP 和真实视图。testContinuousBrowsing 分开检查请求完成、位图缓存、窗口像素和详情返回偏移。testExploreAhead 在测试窗口注入活跃场景，切换前 1–5 已解码，仅当前卡有访问，返回复用，索引 7 时备好 12 部。未测公网延迟、真机流量及内存压力。
- 浏览提交 6b1afbc。首屏索引 0–11 已解码第 13 张，至索引 14 已请求第 2 页。反向滚动后窗口回到 3–14，首次观察到取消第 16 张，末次复验取消列表为空，未断言每次均有在途请求被取消。

## 第三轮 · 公共基线 56ce67c

本节取代前两轮对缺失接口的说明。Apple 由 d2a440d 快进 16 个提交。配套 ARM64 真机、模拟器 Release 库已生成，以下运行结果来自 iPhone 17 Pro Max 模拟器的正式应用测试宿主。

- RecommendationRanker.rank 将当前候选、完整背景频率、五维特征、阅读与反馈、已展示前缀一次传给 rank。EditionIndex.conflicts 复用原生版本判定，传双向互斥下标。直接采用 index 与 value，以 labels、novelty 和贡献项组装中文理由。成功时跳过 TasteProfile、score 批次和 Swift 贪心重排。legacyRank 只用于无新接口、调用失败或测试对照。
- RecommendationEngine.prepare/adapt 用当前隐私状态建立快照，受限时省略阅读、反馈、语言降权。Apple 已按时间衰减的信号只传 weight，不再传 days。原有反馈、撤销和换起点沿用原生会话，eligible 先排除已展示及其版本，adapt 只重排尾部。
- RecommendationInput.topics 只传允许的站点标签。收藏、阅读、投票或相似种子一次选出最多两个 ID，沿用原分页、关联作品与榜单请求。每日模式直接使用三榜，无需主题调用。
- 57746f6 的 BrowsePlan 按可见区间、方向、数量和场景复用最近一次 prefetch。公共 more 统计当前项之后的剩余数，较旧判断可提前一项。反向时 Apple 不追加下一页。保持原生执行、低数据限制和末项按需加载。
- testDiscoveryStaticParity 断言 9 次 rank 成功，原 51 条结果逐项一致。两项 BrowseWindowTests 均断言实际收到公共预取计划。隔离 HTTP 首屏索引 0–11 已解码第 13 张，索引 14 时已有第 2 页；探索切换前已解码 1–5、一次访问，索引 7 时下批 12 部已就绪。未测公网或真机。
- 4f1fa2d 的 testTopicsAndTail 核对收藏加阅读和点赞选出 [10,40]、排除社团、换轮次、相似种子及每日空主题。固定前缀下 4 个候选互斥后选 3 个，反馈前后与撤销的顺序、分值、理由均与第二轮路径相符。仅社团匹配的 site-3 从 0.9714 升到 6.4714，仍低于首位 7.1224，撤销恢复。无需强制置顶。
