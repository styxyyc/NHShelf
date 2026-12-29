# Apple 接入记录

基于 core-unification 939eed5831620065bf5d5d1e10756f7b459ec523，独立分支 core-ios。原 Mac 工程与同步副本留在原处。开始前逐文件比对，受跟踪的 Apple 工程、源码、脚本和测试与本机工作版本一致，文档存在差异。未改公共 Rust、main、数据库或 UI。

## 构建

Apple Silicon，Xcode 27.3，iOS 27.0 起。先安装 Rust stable，仓库根目录执行

```sh
rustup target add aarch64-apple-ios aarch64-apple-ios-sim
cd iOS
bash Scripts/apple-core.sh
bash Scripts/xcode.sh iphone -only-testing:NHShelfTests/AppleCoreTests
```

更新 Core、Cargo.lock 或头文件后重新执行脚本。Cargo locked release 生成两个平台的静态库。Core/target/apple 下的可选配置和 Clang 模块只链接静态库别名，避免同目录的 dylib。新克隆未运行脚本时继续使用 Swift，桥接测试显示跳过。版本 0.1.0 来自同次构建的 Cargo.toml，当前没有运行时版本函数。测试用源目录公共样本，只在模拟器运行。

## 功能边界

| 路径 | 本次选择及兼容理由 |
| --- | --- |
| 普通分页、热门、搜索结果、标签、主题、相关 | nh_listing 去黑名单和重复 ID。Rust 拒绝字符串编号等输入或 Swift 无法解码结果时用原响应。Swift 继续处理请求、限流、缓存、媒体路径及卡片。 |
| 榜单、收藏、语言与本地搜索 | 保留原始位置、完整行数校验、语言标签和 Apple 搜索语义。提前去重会改排名或掩盖收藏数据不完整。 |
| ComicInfo | 仅在公共字段可与原 XML 对应时使用 nh_comic_info。扩展字段、重名、CDATA、空白归一化差异等交还 XMLParser。原有字节限制、来源识别及标签 ID 算法保留。 |
| 下载 | 强 ETag 匹配且 identity 的 206 增加 nh_range_matches 对响应长度的校验。错误长度拒绝续写。保留 Last-Modified、系统调度及原有文件校验。 |
| CBZ、文件与阅读器 | Rust 独立读页、排序、复制和释放。正式路径仍用原生目录和解压，保留 HEIC/HEIF/TIFF、隐藏目录过滤、本地化顺序、ZIP 局部头和完整压缩流校验、挂载授权及短头探测。替换顺序会影响已有分页与进度。 |
| 书架、进度、同步 | AppleCore.exchange 仅处理独立 v1 数据。按 Windows ShelfFiles 的 site、media、work 标识和 Android UTF-8 桥接约定合成两份数据。验证双向合并、删除、稍后读、回读保留最远页、空增量和跨 profile 拒绝。未接活动数据库、账号、原生备份或局域网。 |

## 协作

后续设备联调需实际客户端导出的脱敏 v1 文件。当前 Android 探针只含空 records。若需生产读页，建议公共端提供复用已打开句柄、按原始条目索引读取并确认压缩输入完整消费的接口，避免每页按路径重开和重复解析。建议增加运行时 ABI 版本查询。当前接入无需修改公共 ABI。

## 定向验证

- dc02326 为桥接节点，c7f53ed 为正式业务与交换测试节点。Rust 1.101.0 两个 ARM64 release 库成功，Xcode 27.3 generic iOS Debug 无签名构建成功，产物有 nh_open、nh_listing、nh_comic_info、nh_range_matches、nh_exchange。无物理设备，未签名安装，未执行发布回归。
- iPhone 17 Pro Max 模拟器 11/11。AppleCoreTests 三项、API 边界、本地书架和压缩包、离线范围、榜单缓存、同步合并、横屏 RTL、文字缩放、可见页生命周期。首次绿色阈值按 255 误判，核对 PNG 后改为 128。公共 pages.cbz 的 1、2、10、1 在 UIKit 测试窗口渲染为红、绿、蓝、红，逐页与原生数据一致，另验释放、重开及截断拒绝。测试窗口改为复用宿主以避免生命周期警告后，在 iPad Air 11 M4 模拟器验证显示、横屏 RTL 和长条虚拟化 3/3。翻页由测试驱动，未做人工手势验收。
- Mac 主机另用 .NET 8 直接编译未修改的 Core/windows/ShelfFiles.cs，临时入口调用 Exchange 导出合成快照。JDK 17 调用原 Core/android/bridge.cpp 的 CorePage.exchange 生成非空 UTF-8 文档。两个输出交给正式 AppleCore.swift 在主机合并，交换顺序相反仍一致，再由 Windows Apply 写入独立副本。site-7、media-8-pages-20 从第 12 页回读到 2，最远 16 保留，收藏撤销，存在 ReaderState.Later 时写入稍后读。未在 Windows 或 Android 系统上运行，未使用生产数据。
- 仅覆盖上述路径。未验证真实账号网络、设备间局域网、签名权限、全部图片格式或所有 UI 工作流。
