# 架构与约束

## 平台和交付

单 entry、Stage 模型、ArkUI 自适应布局。目标 API 26.0.0，应用层使用 ohos.arkui.UIMaterial.state。R3 图标通过 tools/icons.mjs 以矢量路径重新绘制 1024 平方 PNG 前后景，并由资源编译器合成分层资源。文字功能使用鸿蒙系统接口和随包的 ARM64 CPU 库。跨语言翻译另需用户导入本机模型。

## 启动与故障隔离

1. `entryability/EntryAbility.ets` 把 Want、前台状态和宿主引用交给普通模块会话 `state/Lifecycle.ets`，窗口销毁时清理。窗口加载 `pages/Launch` 失败后尝试 `pages/Recovery`。两者都不静态导入首页业务树，启动图使用小尺寸 R3 平面资源。
2. `ui/StartupPanel.ets` 在页面出现后走 UIContext 的 Router.replaceUrl 进入 Index。若上次异常中断则给出手动入口。故障摘要模块按需加载。会话只在本机缓存保留两位启动阶段，进入稳定期后清除。各阶段及边界见 [故障记录](docs/STARTUP.md)。
3. Index 在受保护的方法中构造 LibraryModel。MainShell 在上下文和目录有效、LibraryStore 完成恢复、书目和账号已绑定后才呈现主体。不满足条件时留在错误页。只有完成初始化的模型可以在后台保存。
4. 首页挂载后再启动网络服务、阅读票据恢复和缓存维护，页面提前释放时取消尚未运行的调度。本机启动路径进入书架的本机分类，不发起本轮自动连接。它保留全应用的功能和导航，不限制用户后续手动连接或切换账号。

## 布局和阅读路径

`Index` 按当前窗口宽高选择底栏、顶部标签或侧栏。`DetailPage` 使用同一个可滚动列表，窄屏纵排，宽屏把封面与操作并排，横屏高度不足时把元数据移至下方。封面只绘制一次。缩略图默认横向展示前 12 页，展开后按列数重新计算懒加载行。只有切换作品时才重置滚动位置。

`LibraryModel.continueBook` 区分卡片主体、独立续读按钮与横滑。临时预览和无痕模式分别由 `ReadingSession` 和控制器约束。图片重试会释放失败的请求，解码失败时强制重新从归档或远端取图，保留原始文件。联网、阅读通知和缓存维护可分别失败，首次挂载前短暂切至后台不丢弃待处理的续读请求。

## 已实现的纯业务层

- Models 保存站点、本机、只读挂载的稳定标识，书目和页面索引分开。记录按书库分区，页码从 1 开始，0 为未读。标题、标签、封面、下载状态不会因简版响应被抹除。
- ReadingSession 管理预览、无痕、跳转、书签、完读和学习。显示页可变化，临时预览或关闭历史时不会创建阅读记录。横屏只重新排版，保留物理页锚点。
- PagePlan 按封面独页、横图独页、配对起点和阅读方向计算页面组。预取从可见组两端计数。
- Inflate 按受限长度解码 raw Deflate，避免不受限展开。CRC32 与 ZIP 目录校验相互独立。

## 接口边界

只允许 HTTPS 原站 API 使用 Key，独立的受限 CDN 文件请求拒绝携带凭据和隐式跳转。服务限流、写后确认、队列与当前账号世代需要单测。不接入外部 OCR 或翻译。线上验证仅使用获授权数据，测试与评测结果永不入包。

Archive 从 ByteSource 按需读取目录与单页。限制页数 20,000、单图 48 MiB、总展开 2 GiB、XML 256 KiB，拒绝路径穿越、多卷、加密、符号链接及超限归档。文件名永不直接拼入输出路径。元数据损坏时保留文件名。

## 文件与界面

应用 FilesDir/library/{owner}/books/{bookId} 保存作品索引、封面及导入归档，挂载只保存索引。导入目录核验成功后再替换，源文件只读。shelf.json 与上一份快照、reading.log 按 revision 恢复，翻页只追加阅读记录，满 96 条合并。缓存位于 cacheDir 下，按需建立，原始文件不参与清理。

快照优先读取主文件，换名中断时先检查 `.next` 再检查 `.prev`。权限或 I/O 异常会暂停初始化，不能当作空书库。账号与书架分别保留恢复状态，在 `.repair` 完整落盘并换名之前不触碰可恢复副本。增量须先校验书目、进度和数组，损坏或已合并的行不会改写书架。
界面采用 ComponentV2、ObservedV2 和 Trace。ReadingController 单独管理双页重排、条漫宽度归一化、工具栏和手势。条漫焦点距视口顶部 32%，StripGeometry 用前缀和和二分查找定位。异步图片通过序列号和账号代次拒绝过期结果。

## 从书页到文字层

1. [ReaderVision](entry/src/main/ets/vision/ReaderVision.ets) 维护可见页和缩略图操作的关联。文字操作不调用修改正式进度的接口。每次打开一本书独占 [TextQueue](entry/src/main/ets/vision/Workflow.ets)。自动模式默认关闭，启用后停留约 300 ms 才排队，最多 6 页串行处理。每次变更目标都更新任务编号，延迟返回的结果无法写回旧页。最近 24 页只在当前阅读会话的内存中复用。后台、关闭、内存告警时取消并清空。
2. [DeviceVision](entry/src/main/ets/vision/DeviceVision.ets) 从阅读器取得页面，按 [切片规则](entry/src/main/ets/vision/Detection.ets) 解码有重叠的区域。[HarmonyVision](entry/src/main/ets/vision/HarmonyVision.ets) 按需加载 CoreOCR。系统不可用、抛错或切片无字时使用 LocalOCR，用户也可直接优先内置识别。内置 [C++ 识别器](native/ocr/recognition.cpp) 通过 ncnn 执行 PP-OCRv5，含韩文备选分支。原生绑定使用异步任务，界面按页更新。
3. [Lettering](entry/src/main/ets/vision/Lettering.ets) 用原图归一化坐标合并分行对白，处理左右书写方向、竖排、背景明暗和边缘裁切。每页最多采纳 240 行。[Language](entry/src/main/ets/vision/Language.ets) 逐块判断保留、OpenCC 简繁转换或翻译。[Dialogue](entry/src/main/ets/vision/Dialogue.ets) 合并相邻的同语短句，校验行数及漏译，必要时拆为逐句处理。拒绝无效输出，其他已完成句子可继续阅读。
4. [ModelPackage](entry/src/main/ets/vision/ModelPackage.ets) 检查容量、字节数和固定 SHA-256，2 MiB 分块写入，校验成功才替换私有副本。[ModelStore](entry/src/main/ets/vision/ModelStore.ets) 在进程首次使用及文件时间或大小变化时重新校验，按需加载 NativeRuntime。仅权重可跨账号共用。[翻译器](native/translator.cpp) 使用 llama.cpp 本地 CPU 推理，支持协作式中断。空闲约 45 秒请求卸载翻译模型。没有导入权重时保留提取和简繁转换。
5. [LetteringView](entry/src/main/ets/vision/LetteringView.ets) 在原图视口之上排版，跟随缩放、位移及双页重排。冲突或过窄时保留原画，用户可在 [TextPanel](entry/src/main/ets/vision/TextPanel.ets) 查看对照。文字层不会改动原文件。复制图片和文字限定本机剪贴板，备份只记录设置，不附加识别结果或模型。

新增依赖的固定版本与许可证见 [依赖清单](docs/THIRD_PARTY.md)。[主机集成测试](tests/end-to-end.mjs) 使用同一份 ArkTS、绑定与推理源码。SDK 界面预览从主机实测快照回放，正式入口不包含快照。

## 联网及隐私

net/Policy 单独限制 API、CDN 和归档链接，NativeWire 使用 RemoteCommunicationKit 的会话、系统证书校验、禁止跟随重定向及明文异常。每个账号单独实例，原站身份信息仅取自 AssetStoreKit，限制设备解锁且不参与同步。官网登录由系统浏览器处理，用户在应用手动输入 Key，经 user 接口核验后入库。登录凭据不进入普通存储和备份。
Catalog 的读取缓存带时效、总成本限制和并发去重，详情缓存抹去非最新收藏快照。下载使用一次授权换取匿名地址，按 Range 和 If-Range 恢复，收到 206 时验证实体标识、偏移、末字节、总长，收到 200 时从零重写。

## 退到后台与恢复

- EntryAbility 直接通知 LibraryModel 保存进度并清零计时锚点。在前台准备小尺寸 PixelMap，退到后台不为阅读实况新发起图片网络请求。ReadBeacon 只从已落账的正式页码生成数据。入口 Want 不传书目和账号，10 分钟有效的一次性随机票据保存在当前库内，校验归属、失效时间及正式页码。应用回前台撤销阅读通知和实况。
- LiveViewKit 的 CustomLayout 使用单独的 ReadingCard 扩展。其进程只接收三个数字并渲染，不读文件或发请求。锁屏长按进入 ReadingLock 扩展，仅在用户选择时提供经过长度限制的标题和作者语言。两者共用 ArkUI 圆形进度组件。端侧状态栏小胶囊的最终样式由系统决定。
- 传输通道限三种主动操作，按总文件数、实际已复制字节和逐页校验结果计算。首报延迟 1.5 秒，之后至少间隔 2 秒，异步开始与停止串行、按对象隔离。长时任务只在手动下载传输期间申请，按系统返回的通知 ID 更新，在暂停及校验前释放。没有设备或权益时以应用内进度为准。

## 推荐

explore/Traits 与 Profile 从收藏、作品标签、浏览证据及反馈生成偏好，Ranker 负责召回后的打分、位置惩罚及理由。RankingJob 在任务池与界面间传递数据。Flow 保存每日、根据收藏、从当前作品探索三组独立队列及其上批内容，标记真正看见的作品。纯本地起点和仅含本地内容的收藏从本机候选中选取，避免上传文件名或标签。原站数据缓存按账号划分，最多 48 份、12 MiB、7 天。排名测试直接加载产品逻辑，只允许评分阶段读取 cases.json。

## 挂载与备份

- VolumeAccess 与 VolumeScan 从系统选择器获得只读位置，限制目录、链接和源文件变化。索引失效时保留阅读记录。云端占位项按用户选择取回。挂载不会把外部文件变成本机独立副本，需要长期断网使用时请导入或下载。
- Portable 按 iOS 1.4 的字段选择书库、阅读记录、偏好与探索数据，使用 2001 年起算的日期和 site / local 作品标识。忽略原凭据、旧下载任务和授权句柄。只接受当前账号或对应的访客书库。原版账号备份的凭据不用于鸿蒙登录。
- Envelope 使用 CryptoArchitectureKit 的 AES-256-GCM，读取 NHSF1 和旧式无头 combined 格式。索引限制 32 MiB，每次导出生成独立恢复码。备份索引不保存恢复码。用户需要自行保管，不能通过项目找回。
- 只有索引时，原书缺失的本机记录会暂时隐藏。包含漫画的文件夹备份另存**未加密的 CBZ 文件**。隔离临时目录中重建页索引，核对可用的摘要、页数和书库版本后合并。冲突保留本机副本和较新进度，书签合并，合并失败回滚本次文件。真实双端互导仍待验证。
- 原始备份约定可参照 [华为 AES 对称加解密接口](https://developer.huawei.com/consumer/cn/doc/harmonyos-guides/crypto-aes-sym-encrypt-decrypt/)与工程内 [Envelope.ets](entry/src/main/ets/backup/Envelope.ets)。应用不会将私人页面上传给 OCR 或翻译服务。
