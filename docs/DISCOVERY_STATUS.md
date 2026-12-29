# 发现与探索

发行基线 fc7b911，Apple 第三轮 2e68d6b 通过 2939655 合入。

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

## 正式调用（体验源码 4a6638e）

Rust 已实现五维画像、阅读与投票衰减、相似度和评分、贪心排序、主题、过滤及预取。下表“共享”表示正式调用 Rust。网络、磁盘、解码、页面栈、数据库和反馈采集仍由客户端执行。

|业务|Windows|Android|Apple|HarmonyOS|
|---|---|---|---|---|
|兴趣与反馈|共享 profile，双画像校准原生|rank 收藏和选书，无独立投票|rank，Swift 先衰减|rank，Flow 先衰减|
|评分|score 加桌面附加分|rank，详情有标签时 score|rank 内部评分|rank 内部评分|
|最终排序与多样性|rank 桌面权重、前缀与回访|rank 每次优选前 24，余项原序，冷启动保留目录顺序|rank，原生版本互斥|rank，原生预筛|
|主题|topics 分类轮换、点赞优先|最新列表补批时用已知站点标签 topics|topics，最多两个|topics，最多两个|
|过滤与排除|原生筛选、版本与已看|page 标签、原生条件及已列 ID|page 榜单、原生搜索和已看|page 语言和排除、原生资格|
|分页和封面|prefetch，日榜预热|prefetch，追加目录或主题|prefetch，Swift 资源策略|prefetch，ArkTS 预热|

- Windows 见 Discovery.cs、ScoringWorker.cs、DiscoverySources.cs、ListingView.cs 和 ExploreCovers.cs。profile 复用 Taste 学习，保留桌面收藏重复证据。rank.desktop 接收校准后的双分值，复用相似度、历史计数与贪心选择。发生版本冲突时按已选前缀续排。旧路径供无 DLL 和对照使用。topics.rotation 保留桌面类别周期。
- Android 见 DiscoveryCore.kt、Explore.kt、Discovery.kt、Details.kt 和 CoverPrefetch.kt。隐私时不输入收藏，不从文件名构造站点查询。计量网络及限制后台流量时不主动预取。
- Apple 见 [第三轮交接](DISCOVERY_APPLE.md)。鸿蒙见 RankingJob、CoreRanking、Sources、FeedState、BookViews 和 ExploreModel。
- 公共打分、贪心流程、预取阈值可以只改 Rust。桌面权重和轮换在 Rust 内独立分支，原生预先衰减、筛选、版本匹配、交互和来源请求仍需按端调整。变更后各端须重新链接内核。

## 验证边界

- Windows 隔离列表可见 0–7 时已解码第 12 项，滚入未重取，提前追加第二页，详情返回保留分页。48 个合成候选、20 个收藏、阅读、正负反馈和固定前缀，三种模式各 12 个位置与旧路径一致。未改 [已核对的桌面入口](CROSS_PLATFORM_UX.md)。
- Android 14 模拟器使用 -PdiscoveryPreview 及 DiscoveryPreviewTest，屏外第 10 张已解码，第 24 项可见前取到第二页，快速滚动、反向定位、详情返回、位图复用及探索切到第三本通过，书库记录不变。使用预置媒体和合成目录缓存，未测公网、真实曝光统计或真机。
- Apple 交接记录含模拟器 51 项对照与预取。鸿蒙已编译 ARM64 未签名 HAP，已有 N-API 主机验证，设备待测。Apple 后续需重新链接包含 fb87a0e 的公共库。
