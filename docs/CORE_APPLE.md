# Apple 接入记录

第二轮基于 core-unification 9112e5319d7834ff6a987ecc69a26d235a0d90d9。第一轮基于 939eed5831620065bf5d5d1e10756f7b459ec523，独立分支 core-ios。原 Mac 工程与同步副本留在原处。开始前逐文件比对，受跟踪的 Apple 工程、源码、脚本和测试与本机工作版本一致，文档存在差异。未改公共 Rust、main、数据库或 UI。

## 第四轮 · Release 体验包

5a9ac5e 合入 55d5482，83b13b8 合入公共分支 654949c44ab5e96aeee40a50d52a12286efa7af8（补入 Apple 第三轮，合并前后代码相同）。8623933 验证公共修复并优化挂载索引，4543ec4 接入增量同步。未改公共 Rust、Apple 数据库、Bundle ID 或阅读交互。

- 使用 Scripts/apple-core.sh 重建 aarch64-apple-ios 及 aarch64-apple-ios-sim Release 静态库，同步生成头文件。iPhone 17 Pro Max 模拟器运行时 ABI 1。ExchangeFileTests/testCompetingPositionsAndSharedBaseline 用 Apple 和 Windows 的 account-77 样本验证 272c848。双向合并均由 desktop 胜出，9/9，NHSF1 加解密后仍有 appleDevice、appleRevision、appleFinished，重放无增量。旧完成标志仍须核对事件来源。
- 用 Android 样本继续交换，确认共同基线加增量等于完整结果。若接收设备仍停在较早的 Apple 快照，会遗漏上次 Windows 修改。更换设备、未收到文件或无法确认共同基线时须先传完整文件。仍沿用每账号一个文件基线，已补充入口提示。
- Windows 阅读进度页在勾选自动同步这本作品后可选同步本机收藏和待读。初次需双方标志一致，有差异先用公共文件对齐。仅限当前明确授权的一本，替换旧选择，不默认上传整库。账号钥匙串保存电脑确认的 point，与文件基线分离。无修改仅发 base，有修改发 base 和 value。空响应不确认写入，冲突需核对，保留正在阅读的位置。收藏和待读按作品，进度按版本，不向站点发送收藏请求。局域网仍为可信网络内 HTTP。
- WindowsPeerTests/testShelfDelta 在 Mac 上通过回环请求调用 .NET 8 编译的原版 App/Bookshelf/LanShelf.cs，复用 ShelfEdit、SiteEdition 及 nh_progress。HTTP 外层、授权和数据库由临时隔离宿主提供。合成站点作品 42 从 4/6 开始，确认 base-only 空响应、待读和进度 7 上传、另一端取消收藏并回读 2 后自动取回 2/7。不代表 Windows 桌面、正式账号校验、WPF 落盘或真实 Wi-Fi 联调。测试需要临时 .build/r4host/ticket，未保留临时密钥或宿主。
- 大文件连续阅读命中最近索引时直接返回，避开每页搜索、移除和重新追加。仍先校验文件版本并保留协调访问、句柄释放和系统解码。LargeArchiveTests/testRepeatedManifestReads 用 catalog.cbz 逐页核对 1→2→3→2→1 及变更拒绝。未重测 507 MiB 或推断新的性能数字。
- Scripts/xcode.sh unsigned 生成 1.5.0 (6) ARM64 iPhoneOS Release，dev.nhshelf.reader，iPhone 与 iPad，最低 27.0。未签名，需匹配原标识的合法签名身份、描述文件和获准设备。未上传或发布。无物理设备，需真机安装、权限、局域网及阅读实测。
- 最终 NHshelf-1.5.0-6-unsigned.ipa 共 17,444,161 字节，SHA-256 为 d9a9ce321f0024700c4bda51338a60bfc3089d395b028f10dafee85bf7951767。归档和 IPA 内容一致，UUID 对应的 dSYM 包含 nh_abi_version、nh_unpack、nh_crc32、nh_exchange 和 WindowsPeer.exchange。核对了 CryptoKit AES.GCM、文件原位打开及本地网络权限说明。

## 第三轮 · 手动交换与 Windows 进度

公共基线 afd6156688bd23b593595a49a16fad1cb49237a4 经 ff78d77 正常合并，随后 e4c922a 合入 0a204cec61be0ed4f14ad77290121cfbf7eb5aaf。Core/src、头文件和依赖未变，复用 ABI 1。e0062e1 为 PNG 布局探测和性能检查，43ab2d6 为文件入口和交换基线。功能需先按下方构建步骤启用 Rust，演示书库不显示真实交换入口。

### 使用与验证

- 我的 → 书库与账号 → 备份与恢复 → 公共书架交换。原生文件选择器导入，先查看 v1、账号、收藏增删、待读和阅读变化、未匹配作品与版本数。确认才应用。仅修改本机对应的已知站点作品，不发送站点收藏请求。Apple 原生备份仍走原入口。
- 按 Profile.key 使用 guest 或 account-数字。随机设备别名与 PublicShelf-v1.json 位于各自 Application Support 书库目录。完整基线仅在导出成功或确认合并并保存后更新，保留最远页、删除记录和扩展字段。取消、解析失败或错账号不推进。第一次先做完整交换，之后增量相对该账号上次成功交换，不是每个接收设备独立的游标。多设备缺少共同基线时使用完整文件。原生快照与基线分别原子写入，不具备跨文件断电事务。
- 默认加密。NHSF1、SHA-256(key)、12 字节 nonce、AES-256-GCM 密文和 16 字节 tag，复用系统 CryptoKit。恢复码只在内存中使用，主动复制限定本机两分钟。仅公共投影参与导出，切勿把原生完整备份交给其他客户端。支持 JSON、NHSF1、Android 首项 shelf.dat 的 ZIP 及校验原文件名的 .nhrecords。Android 使用独立清单版本字节，支持 URL-safe 恢复码。原始 ZIP 接口有 21000 条目上限，超出时请从来源端单独导出公共包。
- [Apple 同账号样本](../iOS/Tests/AppleShelf-account-77-v1.json) 用 account-77、site-42、pages-10，从 7 回读至 3。已分别与 Windows、Android 样本合并。旧 fixture 样本保留。正式作品有媒体编号时仍使用 media-编号-pages-页数，不跨版本套用进度。
- Mac .NET 8 直接编译 App/Core/ShelfFiles.cs 生成加密包，iOS 模拟器解包及反向导出，.NET 再次解包后与 merged-v1.json 内容一致。使用临时随机测试密钥。模拟器验证预览、确认、本地快照、基线重开、重复导入、空增量、版本拒绝、密钥错误、篡改和 Android 清单。未接触正式书库。

### 局域网

我的 → 书库与账号 → 设备间同步 → Windows 阅读进度。输入私网 IPv4 和端口、一次性码。配对只使用 /api/pair，读取及写入使用 /api/action 的 shelfSync v1，解除使用 /api/logout。拒绝重定向、禁用共享 Cookie 和缓存，按账号将授权写入仅本机解锁可读的钥匙串。系统只允许本地网络例外。Windows 使用 HTTP，须在可信局域网操作。解除时电脑离线需另在电脑撤销授权。

c3b12ce 初版在 Mac 上使用仓库原版 MobileHost.cs、Pairing.cs、WebAssets.cs 和公共 nh_progress，测试后端只含虚构作品。iOS 模拟器通过回环 URLSession 实测配对、钥匙串重连、read/progress 读写与冲突、登出和删除凭据。

合入新版 Windows 后改用 shelfSync，复用文件交换的 profile 和 edition。单本读取发送无 base 的零值，不改收藏与待读。写回携带电脑上一次返回的完整基线，只调整当前页和最远页，冲突返回的当前值供手动确认。缺少记录、版本不同或服务拒绝时停止，不降级至无账号校验的旧接口。双方均只有页数时无法识别同页数不同版本。未交换整库、局域网收藏或待读，跨端完整记录请用文件。

自动同步默认关闭，需明确确认方向，只跟踪一部作品和版本。应用前台、打开、保存和退出合并短时间内的触发。两端均变需手动确认，不强制移动正在阅读的页面。新版用独立 HTTP 样本检查 4→8、旧基线写 5 被拒绝、回读至 2 保留最远 8 和收藏、媒体版本拒绝、自动上报至 7、隐私暂停与解除。仍需 Windows 实机确认新版正式数据库写入、账号切换拒绝及长期信任，未测试真实 Wi-Fi 与后台挂起。

新增表单用 UIHostingController 在 390×844 和 820×1180 尺寸加载。未在真实 iPad 或系统文件选择器中完成手动点击回归。测试资源只放在 .build 下，未提交凭据和大型测试文件。WindowsPeerTests 的本地联调测试需在 .build/peer-check/live 或 auto 下临时准备 ticket（port、code），没有测试主机时自动跳过。加密互读测试同样仅使用临时 .NET 生成的 .build/packet-check 测试包。

### 大文件实测

iPhone 17 Pro Max 模拟器，Debug，临时目录 .build/reader-trial。large.cbz 为 144 页 531644614 字节，工程 Tide-1 至 3 的 1024×1536 PNG 循环，Deflate 级别 1。formats.cbz 用系统 sips 转出的 HEIC、同一 HEIF 容器的 .heif 别名和 TIFF，三页均实际解码。通过单文件挂载、协调访问、MountedBooks.open、PageWarmup、ImagePipeline 和 UIImageView。修复短 PNG 数据交给 ImageIO 时 144 次 read error，改为无 EXIF 标记时按 IHDR 读取布局尺寸，完整图像继续由系统解码。复测 144 页尺寸正确，零 PNG 读取错误。

索引和打开 180.55 ms，首图请求到提交显示 55.92 ms。第 2 至 96 页每次提交后等待 80 ms，P50/P95 为 0.29/2.34 ms。最后 48 页没有人为等待，23.41/45.49 ms。预加载距离 2，读前缓存命中 97/144。进程 RSS 每 20 ms 采样，起始 401、峰值 434、末页 246、停止预加载和移除视图后 223、停止管线后 231 MiB。RSS 含测试宿主和准备阶段内存，不能解释成单书独占或设备内存上限。测量为程序驱动的显示提交，非手势帧率或真实返回导航。逐页协调访问仍在每次独立读取时打开并关闭文件，未跨授权范围长期持有句柄。

## 构建

Apple Silicon，Xcode 27.3，iOS 27.0 起。先安装 Rust stable，仓库根目录执行

```sh
rustup target add aarch64-apple-ios aarch64-apple-ios-sim
cd iOS
bash Scripts/apple-core.sh
bash Scripts/xcode.sh iphone -only-testing:NHShelfTests/AppleCoreTests
```

更新 Core、Cargo.lock 或头文件后重新执行脚本。Cargo locked release 生成两个平台的静态库。Core/target/apple 下的可选配置和 Clang 模块只链接静态库别名，避免同目录的 dylib。新克隆未运行脚本时继续使用 Swift，桥接测试显示跳过。版本 0.1.0 来自同次构建的 Cargo.toml，运行时 nh_abi_version() 返回 ABI 1。测试用源目录公共样本，只在模拟器运行。

## 第二轮正式接入

先合入 f9fa88b，再合入 9112e53。cd012f9 接入文件句柄复用、CRC、封面及搜索，c19040c 新增交换服务。第二次合并后已重新按同一版头文件和静态库接入 ABI 1。

- ComicArchive.contents 继续校验局部头、原名、方法、大小及中央目录边界。完整 Deflate 读页和 XML 用 nh_unpack，要求 StreamEnd、输入输出长度和 CRC 全部匹配。旧 f9fa88b 主机实验中追加四字节仍成功，该版本不用于最终解压。Stored 保留原 Data 并调用 nh_crc32，省去一次整页复制。导入、挂载阅读、离线恢复、备份核验共用此路径。写 CBZ 也使用公共 CRC。
- LocalBooks.installArchive 单次打开完成索引和逐页提取。MountedBooks 在授权协调范围内为每次打开或读取复用同一 FileHandle，不跨请求保留句柄。继续用 Swift 排序、隐藏目录和格式识别、短头 zlib 探测、图像解码和 SHA-256。nh_raw_open 接受路径，若与 Apple 局部头检查并用会重复打开，故原始索引接口仅做对照。原始条目序号包含非图片，不能用作阅读页码。
- ComicInfo 增加 Group、Publisher、Characters，保留 Volume、重名、CDATA 和特殊空白的原生处理。完整离线书使用 nh_cover_index，局部下载仍按可用页选图。小书架（最多 100 项）在中英日环境只对纯 ASCII 字母数字标题、原名和标签使用 nh_search。标点、多词、语言标签及大书架保留原生，避免公共规范化改变匹配或大量调用 FFI。
- 强 ETag 续传拒绝负值和非法 Content-Length，缺省仍传 -1。公共端没有新增详情和调度 API，保留原有详情转换、榜单、收藏校验及 URLSession。

### 文件交换服务

使用 PublicShelf(owner:alias:device:) 绑定本地 Profile、双方约定的非敏感公开标识和设备别名。export 从 PortableShelf 副本生成完整 v1 或相对 previous 的 delta。receive 先捕获本地离线改动，再按 nh_exchange 合并，返回 Library 副本与完整 baseline。调用方需按账号和别名分别保存副本与基线，下一次传入上次的完整基线，不能把增量当基线。没有设置入口、自动上传或活动库写入。后续产品决策仅需确定手动选择交换文件和确认应用副本的位置。

只投影已知 site 作品的收藏、待读及匹配 media 和页数的进度。保留未知作品和版本记录于基线，不用文件名或本机 UUID 猜测跨端身份。回读最远页保存在基线，不能写入表示当前可见范围的 lastVisible。首次导出只可从原生当前页、可见页和已完成记录推断。Apple 完成标记写入与写入设备及修订号绑定的 extensions，其他端更新后按当前页判断。保留其他公开扩展，绝不序列化整个备份。

[Apple 合成样本](../iOS/Tests/AppleShelf-v1.json) 来自模拟器 PublicShelfTests.testExportAndReplay，profile 为 fixture。42 撤销收藏、加入待读，回读到 2，最远 8。43 收藏，双页显示 11 至 12 并完成。无账号凭据或私人文件。与公共 account-77 样本隔离，禁止直接混合。

## 第一轮功能边界（第二轮变化见前文）

| 路径 | 本次选择及兼容理由 |
| --- | --- |
| 普通分页、热门、搜索结果、标签、主题、相关 | nh_listing 去黑名单和重复 ID。Rust 拒绝字符串编号等输入或 Swift 无法解码结果时用原响应。Swift 继续处理请求、限流、缓存、媒体路径及卡片。 |
| 榜单、收藏、语言与本地搜索 | 保留原始位置、完整行数校验、语言标签和 Apple 搜索语义。提前去重会改排名或掩盖收藏数据不完整。 |
| ComicInfo | 仅在公共字段可与原 XML 对应时使用 nh_comic_info。扩展字段、重名、CDATA、空白归一化差异等交还 XMLParser。原有字节限制、来源识别及标签 ID 算法保留。 |
| 下载 | 强 ETag 匹配且 identity 的 206 增加 nh_range_matches 对响应长度的校验。错误长度拒绝续写。保留 Last-Modified、系统调度及原有文件校验。 |
| CBZ、文件与阅读器 | Rust 独立读页、排序、复制和释放。正式路径仍用原生目录和解压，保留 HEIC/HEIF/TIFF、隐藏目录过滤、本地化顺序、ZIP 局部头和完整压缩流校验、挂载授权及短头探测。替换顺序会影响已有分页与进度。 |
| 书架、进度、同步 | AppleCore.exchange 仅处理独立 v1 数据。按 Windows ShelfFiles 的 site、media、work 标识和 Android UTF-8 桥接约定合成两份数据。验证双向合并、删除、稍后读、回读保留最远页、空增量和跨 profile 拒绝。未接活动数据库、账号、原生备份或局域网。 |

## 第一轮定向验证

- dc02326 为桥接节点，c7f53ed 为正式业务与交换测试节点。Rust 1.101.0 两个 ARM64 release 库成功，Xcode 27.3 generic iOS Debug 无签名构建成功，产物有 nh_open、nh_listing、nh_comic_info、nh_range_matches、nh_exchange。无物理设备，未签名安装，未执行发布回归。
- iPhone 17 Pro Max 模拟器 11/11。AppleCoreTests 三项、API 边界、本地书架和压缩包、离线范围、榜单缓存、同步合并、横屏 RTL、文字缩放、可见页生命周期。首次绿色阈值按 255 误判，核对 PNG 后改为 128。公共 pages.cbz 的 1、2、10、1 在 UIKit 测试窗口渲染为红、绿、蓝、红，逐页与原生数据一致，另验释放、重开及截断拒绝。测试窗口改为复用宿主以避免生命周期警告后，在 iPad Air 11 M4 模拟器验证显示、横屏 RTL 和长条虚拟化 3/3。翻页由测试驱动，未做人工手势验收。
- Mac 主机另用 .NET 8 直接编译未修改的 Core/windows/ShelfFiles.cs，临时入口调用 Exchange 导出合成快照。JDK 17 调用原 Core/android/bridge.cpp 的 CorePage.exchange 生成非空 UTF-8 文档。两个输出交给正式 AppleCore.swift 在主机合并，交换顺序相反仍一致，再由 Windows Apply 写入独立副本。site-7、media-8-pages-20 从第 12 页回读到 2，最远 16 保留，收藏撤销，存在 ReaderState.Later 时写入稍后读。未在 Windows 或 Android 系统上运行，未使用生产数据。
- 仅覆盖上述路径。未验证真实账号网络、设备间局域网、签名权限、全部图片格式或所有 UI 工作流。

## 第二轮验证与后续

- Xcode 27.3，两个 ARM64 Rust release 静态库与 9112e53 头文件一致。generic iOS 无签名 Debug 构建成功，产物确认 nh_abi_version、nh_unpack、nh_crc32、nh_cover_index、nh_exchange 符号。
- iPhone 17 Pro Max 模拟器分批 3 + 2 + 3 次测试通过，合计 7 个不同用例。正式导入在切换严格解压后补测一次。覆盖挂载打开和读页、catalog.cbz 解压导入及缓存原图、Stored 篡改拒绝、分段 CRC、元数据扩展与特殊 XML、封面及搜索包装、非法续传长度、离线合并、重放和账号隔离。HEIC、HEIF、TIFF 等检查条目保留，未逐格式实测原图解码。
- 最后一批 AppleCoreTests/testStrictDeflateAndRawOrder 验证运行时 ABI 1、合法流及尾随、截断、错误长度、错误 CRC，原始句柄串行读取并关闭，按名与 Swift 页面映射比对。AppleCoreTests/testArchivePipeline 验证正式导入。PublicShelfTests/testClientFiles 用 Core/samples/exchange 中的正式 Windows 与 Android 合成导出按两种顺序导入，均与 merged-v1.json 字节一致。42 回读 2/最远 8 与桌面 9/9 合并后为 9/9，42 取消收藏、43 收藏，重放增量与 empty-delta-v1.json 一致。
- 第一轮提出的 ABI 查询、原始索引与句柄、完整输入消费及跨端样本均已交付。当前无需补充公共接口。下一步由产品确定手动交换入口与基线保存位置，设备可用后再验文件授权、真机内存和跨设备通信。第二轮没有 iPad UI 回归、物理设备或局域网联调，没有接触正式数据库或真实账号。
