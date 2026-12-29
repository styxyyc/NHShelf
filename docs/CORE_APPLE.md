# Apple 接入记录

第二轮基于 core-unification 9112e5319d7834ff6a987ecc69a26d235a0d90d9。第一轮基于 939eed5831620065bf5d5d1e10756f7b459ec523，独立分支 core-ios。原 Mac 工程与同步副本留在原处。开始前逐文件比对，受跟踪的 Apple 工程、源码、脚本和测试与本机工作版本一致，文档存在差异。未改公共 Rust、main、数据库或 UI。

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
