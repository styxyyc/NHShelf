# 发现与探索

发行基线 fc7b911，合入 Apple 专项 d2a440d。App/Bookshelf/DiscoverySources.cs、ScoringWorker.cs 负责来源、缓存、桌面双画像和多样性。Apple RecommendationRanker.swift 与鸿蒙 explore/Ranker.ets 有组合匹配、近期及长期锚点和显式降权。Android Explore.kt 以当前目录和可见书库选书，未选时按浏览顺序。各端保留网络、可见性、偏好采集、版本识别、恢复和本地化。

## Mac 桥接

Core/nhshelf.h 的 nh_discovery(data,len) 接收 UTF-8 JSON，返回可空 C 字符串，复制后 nh_text_free。按候选批调用，无持久化。输入示例 Core/samples/discovery.json。
- op=score，mode 0 每日、1 收藏、2 相似。terms 顺序标签、角色、原作、作者、社团，各项为已归一化字符串数组。seed、anchors（近到远）、history（长期）均使用这套五维特征。certainty 为画像置信度。feedback 传带符号 points 的特征。rarity 可传完整候选池稀有度表。默认使用 Apple 与鸿蒙组合匹配，桌面传 similarity 五维权重按有效维度归一。
- rows 每项提供 terms、personal 五维亲和度、ranks [日,周,总]（缺失 0）、likes、related、language 加分、penalty 重复惩罚、reduced 负分。返回与输入等长同序的 score、direct、points、charts、all、positive、negative、connection、overlap。根据分项本地化理由。仅传获准使用的本地信号。
- op=page，rows 含 id、hidden、title、tags、languages。可传 offset、distinct、seen、language、include、exclude、ignored。返回 [原数组下标,原始一基排名] 列表。词项先按原平台规范化。账号收藏完整性检查前不要去重。
- op=prefetch，first、last 为可见首尾（零基含两端），total 为当前数量，reverse 表示反向，explore 为探索，requested 可传当前范围已请求或已缓存下标。indices 按就近顺序返回，列表约 1.5 屏（6–24），探索 4 张。more 表示距对应边缘已近。原生端仍检查隐私、网络、分页开关、末页及进行中任务。预取不记曝光。
## rank 画像与最终批次

op=rank 沿用 score 的 mode、seed、rows、rarity。每行另传 id（site-编号或本地匿名 ID）、pages、duplicates（原生版本匹配得出的互斥行下标，双向）。origin 为种子 ID，day 为本地日整数，round 为轮次，variety 为 0–50，limit 为请求数量。prefix 为已看前缀的五维特征，local 大池保留 420。传完整池的 frequency 和 rarity 可避免预筛后频率偏差。否则基于 rows 计算。
favorites、reading、votes 由近到远，含 id、terms、pages。reading 用 coverage 0–1 和 days 表示有效阅读覆盖与距今天数，或传已衰减 weight 并省略 days。votes 用带符号 weight 和可选 days，显式少看词另设 explicit。private 跳过 reading 和 votes，隐私时原生端仍应省略敏感数据。返回选中顺序，index 为原行下标，value 为最终分，score 为重排前分，novelty、labels 及 score 分项供本地化理由。反馈撤销后按当前信号重算未展示尾部，保持 prefix 不变。

## 主题选择与接入
op=topics 按顺序传 mode、day、round 和 rows。每行 id 为批内匿名作品键，source 取 seed（相似）或依次 favorite、reading、vote（收藏模式）。weight 为已衰减强度，收藏和种子传 1。tags 为去重的 [站点标签编号,五维类别下标,站点数量] 数组，缺数量用 500。先排除禁用标签，本地作品可用空 tags 保留序号。输出最多两个标签编号，直接供原生请求来源使用。隐私时不传阅读和反馈。
Android 已通过 JNI 接入筛选、相似评分、网格和探索预取。鸿蒙通过 N-API 接入页面筛选、rank、topics 和预取。主机实测与设备验证分开，尚未在移动设备确认连续滚动。Windows 共享基础评分和预取，桌面历史、最终重排保留。Apple 已接 page、score，后续由 Mac 接入 rank、topics、prefetch。

## 连续浏览验证（56ce67c）

- Windows 隔离 WPF 列表可见 0–7、控件实现至 11 时，第 12 项已进入解码缓存。滚入未增加该图请求，触底前已追加第二页。快速折返、详情返回保留已载页。探索连续切至第 3 本。剩 3–5 本时，如需轮换或余量不足，后台预热下一轮日榜。合成网络连续两次预热第 4 页仅一次 GET，曝光、收藏和书库条目数量不变。未测真实网络耗时。
- Android 探索复用目录短缓存，按页追加，当前批次顺序不变。隐私、计量网络或限制后台流量时关闭主动预取。Kotlin 增量编译、JNI 主机调用通过。鸿蒙 ARM64、ArkTS 增量编译及 N-API 主机七组批次和主题选择通过。鸿蒙相似模式保留单个普通标签不足以入选的规则。两端尚无本轮设备滚动数据。
- Mac 重新构建静态库，保留 Swift 生命周期、图片缓存及原生前缀，用 Core/samples/apple-ranking.json 对照 rank。列表 more 阈值为预取数与 10 的较大值，上限总长的三分之二。探索阈值为总长一半限制在 3–5，反向不补批次。过期回调由原生端丢弃。
