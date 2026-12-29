# 统一内核交接

## 第五轮体验包

654949c 完整合入 core-ios a4d9422，公共 ABI 1 和 272c848 保持不变。Mac 同步统一分支后重建静态库，验证新版 shelfSync 与真实 Windows 设备。桌面入口见 GUIDE.zh-CN.md 的「手机访问」。
- Checks --shelf-restart 通过 7 项。回环 MobileHost、临时磁盘库、DPAPI 授权，关闭后在同一测试进程内重新创建 Shell、书库和服务。4→8 落盘，旧基线提交 6 返回冲突及 8，切换账号拒绝，撤销后 401。未覆盖整机重启和真实 Wi-Fi。
- 使用三端 account-77 正式样本及 Release 文件命令，分别将桌面状态与 Apple、Android 合并，取相对桌面的增量交替回传。两种顺序一致，9/9、42 收藏删除、43 新增、Apple 扩展保留，重放为空。Apple 的账号基线不会记录每台接收设备。新设备、漏收或切换接收端而无共同基线时先交换完整文件，再按同一基线发增量。
- 体验产物单独存放在工作区 Deliverables。Windows 自包含版演示库打开 pages.cbz 并翻页。Android 14 冷启动新 APK。鸿蒙 default 无签名配置，待签名和设备验证。

## 第四轮交接 272c848

ff45088 合入 Apple 1bfe997，4b084ba 合入 c3b12ce。Mac 请以 272c848 或更新公共内核重建静态库，ABI 仍为 1。保留 Swift 句柄、目录和排序，以及 nh_unpack、nh_crc32。复验手动加密交换及 WindowsPeer 实机连接。

- v1 的 profile 为 guest 或 account-十进制站点用户 ID，不取昵称。fixture 是独立测试别名，不自动映射。work 为 site-作品号。reading 的 edition 优先取明确媒体号，其次从 galleries 路径提取，生成 media-314-pages-10。确无媒体号才使用 pages-10，两种键严格分开。不同媒体号或已签名副本不按页数合并。favorite、later 使用 work 版本，null 表示删除。
- iOS/Tests/AppleShelf-v1.json 在 fixture 下应保留 42 回读 2/8、收藏删除、稍后阅读及 43 的 appleFinished。AppleShelf-account-77-v1.json 单独为 3/7，与 Core/samples/exchange/windows-v1.json 双向合并均为 9/9。272c848 保留另一条记录独有的 extensions，重放无增量。仅在 appleDevice、appleRevision 与事件一致时解释完成状态。
- 文件调用见下文及 App/Core/ShelfFiles.cs。NHSF1 顺序为 ASCII 魔数 5 字节、SHA-256(key) 32、随机 nonce 12、AES-256-GCM 密文、tag 16，无 AAD，明文为 v1 UTF-8 JSON。Android ZIP 的 shelf.dat 首字节 0 后接 JSON，1 后接 nonce 12、密文、tag 16，恢复码用 Base64URL，取解密结果的 exchange。勿把完整 ZIP 当公共样本。
- 局域网仅限可信网络，MobileHost 使用明文 HTTP。参见 App/Mobile/MobileRoutes.cs、App/Bookshelf/LanShelf.cs 和 Android LanDevice.kt。POST /api/pair 传 {code,remember}，同源 Host、Origin，X-NHShelf: mobile，Content-Type: application/json。保存服务端会话 Cookie，长期信任需桌面允许。POST /api/action 用 op=read、progress（id、source=online、page、basePage），冲突后重读，logout 注销。Apple WindowsPeer 使用单本进度路径。
- Android 备份与恢复 → Windows 局域网同步。配对后手动同步或开启前台自动同步，凭据由 Keystore 保护。op=shelfSync 传 version=1、profile、items，每批至多 64 个 id、edition、total 和 base/value（page、furthest、favorite、later），未改只发 base。响应 changes 返回 id、value、conflict、same。仅处理已知作品的本地状态，不写站点收藏。此接口不传完整 v1 文件。离线解除后也应在 Windows 撤销授权。
- 隔离验证用 Checks --interop-peer 和 InteropTest 的 desktopSync、automaticSync，经 adb reverse，未使用真实账号或正式库。手动 4→8，桌面 10 拒绝离线 6，回读 2/10，收藏及稍后阅读增删。自动 4→退出阅读器 7→前台取回 9，关闭并解绑。尚未验证真实 Wi-Fi、长期信任重启或设置页手动操作。

## Mac 接入节点 877f7da

已通过 8af7583 合入 core-ios 的 06f3ac3。保留原 Swift 排序、授权和格式探测，重新配套构建头文件与静态库。在 Mac 验证正式读页和模拟器，Windows 只执行了 Rust 定向测试和 DLL 版本调用。

```c
uint32_t nh_abi_version(void);
int32_t nh_raw_open(const char *path, NHBook **out, size_t *count);
bool nh_raw_info(NHBook *book, size_t index, NHEntry *out);
bool nh_raw_read(NHBook *book, size_t index, uint32_t crc, uint8_t *dest, size_t len);
void nh_close(NHBook *book);
```

ABI 当前为 1。打开成功返回 0，立即安排 defer nh_close，句柄串行复用。索引从 0 起，包含目录和非图片，按 ZIP 中央目录顺序。若 ZIP 库合并重名导致索引失真则拒绝打开。NHEntry.name 按 name_len 复制 UTF-8，下一次调用或关闭即失效。读取传入条目 crc 和 size，调用方持有目标缓冲区，失败丢弃内容。支持未加密 stored 和 deflate，1 字节至 48 MiB，完整消费压缩输入。HEIC、HEIF、TIFF 等由 Swift 识别解码。nh_get 继续走原筛选排序。

Core/samples/exchange/ 下均为 v1、account-77 的合成数据。windows-v1.json 由正式程序离线从 8 读到 9，保留收藏 42。android-v1.json 取自模拟器正式 Backup.export 的 shelf.dat，回读到 2、最远 8，删除收藏 42 并新增 43。两向合并应等价于 merged-v1.json，页码和最远页均为 9，保留删除。以合并结果为本地再接收 Android 增量应为 empty-delta-v1.json。

## 加密文件与增量交换 9112e53、88b93fa

- Windows 正式程序的 export、merge、delta 命令以 .nhbackup 为输出扩展名时写入 NHSF1 加密包。使用进程环境变量 NHSHELF_RECOVERY_CODE 提供 32 字节随机密钥的标准 Base64 恢复码，用完移除。读取 Android 加密 ZIP 时使用该备份对应的恢复码。不同密钥的文件分步处理，apply 的输出为本地 JSON 副本。
- Android 在原恢复入口选择加密包并填恢复码。完整备份和已授权的自动增量目录均带交换记录。Windows 读取 .nhrecords 会核对原文件名里的 SHA-256。增量目录仍是明文，保留在受控存储。Android 14 仪器验证加密输入、篡改拒绝、导出两种记录，Windows 均读回 3/9 和收藏 43。未操作真实用户目录。
- 鸿蒙使用原文件选择器、恢复码、预览与确认。先在桌面合并再提交 .nhbackup。独立交换包仅应用到匹配作品，不恢复设置或复制漫画。完整备份仍沿用平台合并策略。主机使用真实 ArkTS 交换逻辑、N-API 和 Node AES-GCM 代替设备密码服务，Windows 读回 2/9 和收藏 43。系统文件授权、CryptoArchitectureKit、窗口和列表刷新待设备核验。

## 第二轮正式接入，基线 460a8f8

Mac 请按当前开发分支配套使用 Core/nhshelf.h 和静态库。旧签名保留，新增 nh_cover_index、nh_search、nh_unpack、nh_crc32。搜索字段以换行分隔，语言模式支持中日英别名。CRC 初值 0，后续传上次返回值。nh_unpack 读取存储或 raw deflate 数据，输出由调用方分配。ComicInfo 追加 Group、Publisher、Characters。第二轮基线未改 Apple 工程，请在 Mac 核验 Swift 读页、释放、交换和模拟器构建。

- Windows 正式 NHShelf.exe 支持下文四个文件命令，进入 UI 前执行。需搭配构建时绑定的 DLL。成功返回 0，输入或输出失败返回 1，未加载绑定库返回 2。仅操作指定快照与新输出，不连接正式数据库。
- Android 设置 ANDROID_NDK_HOME 后 build.ps1 会构建两种 ABI。仅增量构建时先按下文 BuildMobile.ps1 生成 arm64-v8a，再加 -AndroidAbi x86_64 生成模拟器库。Gradle main 使用 Core/target/jniLibs，-PcoreProbe 仅追加仪器样本和测试。无库时保留原生路径。
- Windows 导出使用 guest 或 account-数字，device 取独立标识。Android 恢复码留空，选择 JSON，在预览中确认覆盖。仅更新相同站点作品，阅读还须版本匹配。Android 完整备份中的交换包与原记录一起加密。Windows 可直接读取未加密备份 ZIP 内的 shelf.dat，加密读取见上节。完整 ZIP 可能含私有漫画，请勿上传。先 merge 再 apply，保留合并包供下次导出。收藏指本地收藏，不调用站点账号写接口。
- 合成测试用 account-77，快照包含 42、43 两本各 10 页、无封面，收藏 42，进度 8。用 desktop 导出 pc.json，再以前者为基线将第 8 页改为 9 导出 offline.json。放到隔离模拟器应用 cache 下，InteropTest#files 生成 phone.zip 并独立建删 SQLite。Windows 应用 phone.zip 得到第 2 页、最远 8，合并 offline.json 后得到 9/9。InteropTest#paired 通过 adb reverse 连接 Checks --interop-peer 的临时回环服务，端口和一次性配对码由 NHSHELF_PEER_FILE 指向的专用临时文件提供。该路径验证通信，不代表 Android 已有常驻 LAN 同步。
- HarmonyOS 用 BuildMobile.ps1 -OhosNative 或 tools/Build.ps1 将库放入 entry/libs/arm64-v8a。正式备份在原加密边界内带 v1 快照，仅投影站点作品。未导出的标记不代表删除，原生恢复合并规则继续生效。当前未实现直接导入 Windows 裸 JSON。主机仅替换 N-API 注册入口，已核对存储、压缩、坏 CRC、元数据、筛选及上述合并包。

以下保留早期分阶段验证记录，当前状态以本节与 CORE_STATUS.md 为准。

## 早期 CBZ 交接

基线 main 572110a0832ac778c65c18aa1af25a822ed9c19b。首版 ABI 提交为 31f9ed80fad941e387d702c3ade9470756ae4123。从该提交创建 core-ios，已有分支则合入该提交。仅接独立检查入口。

在 Core 下执行 cargo build --locked 和 dotnet run --project windows。Windows x64 已验证 samples/pages.cbz 返回 漫画/1.png、漫画/2.png、漫画/10.png，首图红、取消第三页后仍红、翻页绿，关闭后独占重开。samples/truncated.cbz 打开返回 2。参考 Checks/FileChecks.cs、App/Core/ArchiveReader.cs 和 Packages.cs，使用 PageDecoder.cs 同类 WPF 字节解码。Native/Build.ps1 继续独立构建 nhshelf_pixels。历史 5.6.2 清单和 ArchiveReader 与基线一致。

## Mac

iOS/NHShelf/NHShelfApp.swift 保留 Accounts 和 MainTabs。对照 Storage/ComicArchive.swift 的 contents(at:) 返回 Data，文件授权仍由 Swift 管理。在 Core 执行以下命令（Apple Silicon）。

    rustup target add aarch64-apple-ios aarch64-apple-ios-sim
    cargo build --locked --release --target aarch64-apple-ios --target aarch64-apple-ios-sim
    mkdir -p target/include
    cp nhshelf.h target/include/
    xcodebuild -create-xcframework -library target/aarch64-apple-ios/release/libnhshelf_core.a -headers target/include -library target/aarch64-apple-ios-sim/release/libnhshelf_core.a -headers target/include -output target/NHShelfCore.xcframework

桥接头引入 nhshelf.h。nh_open 成功后 defer nh_close，串行调用 nh_count、nh_get。索引从零起，true 取 UTF-8 文件名，false 取压缩包内原图。按长度复制 Data(bytes:count:)，下一次 get 或 close 前完成，禁止自行 free。第三页蓝色。Mac 分别记录构建、模拟器和真机结果。Windows 未执行 Xcode。

## 移动端入口

Android/app/build.gradle 为 SDK 35 / min 34，未限定 ABI，与本地 Android 副本一致。BookFiles.kt 处理选择，ComicArchive.kt 在 page 中通过 ZipFile 输入流解码，沿用已授权本地文件。鸿蒙 EntryAbility.ets 接收 Want，core/Archive.ets 的 ComicZip 使用 ByteSource，与本地 Build10 一致。tools/BuildNative.ps1 和 vision/NativeRuntime.ets 已用于视觉库，读页另建库。

## ARM64 独立验证

Mac 起点 31f9ed80fad941e387d702c3ade9470756ae4123。本次移动桥接未修改共享 ABI。两个入口只读取已授权的本地样本路径，每次调用打开一次，复制名称和图像后由 C++ 释放 Rust 句柄，不接管正式阅读器、数据库或 URI 授权。

Windows PowerShell 7 在仓库根运行，两个 SDK 参数可单独指定。使用 NDK r27d 和 HarmonyOS 26 的 openharmony/native。已通过 cargo rustc 生成静态库时可用 -LinkOnly。

    rustup target add aarch64-linux-android aarch64-unknown-linux-ohos
    ./Core/BuildMobile.ps1 -AndroidNdk $env:ANDROID_NDK_HOME -OhosNative $env:OHOS_NATIVE

### Android

Core/android/main/CorePage.kt 通过 libnhcbz_jni.so 返回页数、UTF-8 页名和 ByteArray。Gradle 仅在指定属性时加入 androidTest。接入 API 34+ ARM64 设备后在 Android 目录执行单个仪器测试。

    ./gradlew.bat -PcoreProbe "-Pandroid.testInstrumentationRunnerArguments.class=io.github.styxyyc.nhshelf.CorePageTest" :app:connectedDebugAndroidTest

已链接 AArch64 JNI 库并核对导出。Gradle :app:sourceSets 验证测试目录、资产和库路径，Kotlin 编译器结合 android-35、AndroidX 与 JUnit 单独编译测试源码通过。Windows JVM 加载同源 JNI 和 Windows Rust DLL，用 ImageIO 验证 3 页名称、红绿蓝及截断异常。adb 无连接，未运行 Android BitmapFactory 仪器测试，未验证设备显示。

### HarmonyOS

Core/ohos/Stage.ps1 使用仓库 HarmonyOS 的工程配置，在 Core/target/ohProbe 建独立调试应用 com.nhshelf.cbzprobe。仅调用 libnhcbz_ohos.so。已配置 SDK 命令行环境时执行：

    ./Core/ohos/Stage.ps1
    cd Core/target/ohProbe
    ohpm install
    hvigorw --mode module -p module=entry@default -p product=default -p buildMode=debug default@CompileArkTS --no-daemon

AArch64 库已链接 libace_napi.z.so，资源与 ArkTS 编译生成 modules.abc。Windows Node 仅替换模块注册入口，使用同一 readPage 和 Windows Rust DLL 读三页，主机解码核对红绿蓝，截断文件抛错。hdc 无目标。待设备验证首图、下一页、末页回到第一页和退出释放。未签名、安装或发布。

## 本地漫画和下载文件校验

本阶段在 7844818 上追加 C 函数，旧签名不变。Mac 需要新字段时从本阶段分支合入并重新构建静态库，头文件和库须配套。最初 Mac 提交固定为 31f9ed80fad941e387d702c3ade9470756ae4123。

在 Core 目录用 cargo build --locked 后执行：

    dotnet run --project windows -- samples/catalog.cbz samples/pages.cbz
    dotnet run --project windows -- --check-local
    dotnet run --project windows -- --verify samples/catalog.cbz 3

第一条打开独立 WPF 预览，可输入“旅行 Lee”和语言 zh。catalog.cbz 沿用三色样本，标题“海 & 风”。第二条用临时副本验证匹配、重复元数据回退和封面，并故意修改第 2 页 CRC，预期报告损坏后以 0 退出。第三条的末参数为预期页数，0 表示未知。退出码 1 打开失败、2 页数不符、3 读页或校验失败。

- nh_field 按 NHField 返回 UTF-8 字段和字节数。只读取唯一且不超过 256 KiB 的 UTF-8 ComicInfo.xml，忽略 __MACOSX。缺失、重复或损坏时返回空字段。PageCount 是声明值，实际页数以 nh_count 为准。Windows 优先 Penciller，Android 可继续优先 Writer。
- nh_matches 对文件名、标题、系列、卷号、作者、语言和标签做 NFKC 归一化，空白分词且全部命中，语言单独按主代码过滤。nh_cover 将原生保存的 1 起始封面页转成 0 起始索引，无效时取首页。
- nh_verify_page 按索引流式检查长度和 CRC，不解码图片。原生端决定是否逐页调用及何时取消。正式下载恢复逻辑未修改。
- Android 与鸿蒙 ARM64 库已增量链接。Android 仪器测试源码和鸿蒙独立页面均编译通过。JVM 和 Node 主机桥接读出同一标题。鸿蒙独立页当前使用 catalog.cbz。设备与 Apple 验证仍待完成。

## Windows 正式目录与续传

Native/Build.ps1 同时构建核心 DLL，App/NativeShelf.csproj 绑定构建时 SHA-256。未绑定或禁用原生模块的独立 dotnet 构建沿用旧逻辑。Rust 生成六类列表路径，保持缓存键的参数顺序和转义规则。账号作用域、凭据、缓存读写与请求由 C# 保留。nh_listing 处理普通分页和热门数组，拒绝异常页数，去黑名单和重复 ID。nh_route、nh_listing 的字符串需调用 nh_text_free。下载仅在原生端确认 206、强 ETag、identity 后调用 nh_range_matches。

已用 dotnet run --project Checks -- --rust-core 验证绑定、路径、脱敏响应和截断后唯一一次带 If-Range 的续传。未访问正式账号。初次 Go 代理超时，使用与源码输入一致的 5.6.2 Web 静态资源。未打包。

## 书架交换与局域网进度

在 Core 目录构建 DLL 和 windows 探针后运行以下文件命令。每个输出都必须是新文件。使用完整的 Windows 备份副本，首次 previous 用 -，以后用本机上次导出或已应用的合并基线。profile 和 device 是自选的非敏感标识，不用 API Key。

    dotnet run --project windows -- --export-shelf profile1 pc snapshot.json - pc.json
    dotnet run --project windows -- --delta-shelf pc.json peer.json delta.json
    dotnet run --project windows -- --merge-shelf pc.json delta.json merged.json
    dotnet run --project windows -- --apply-shelf profile1 snapshot.json merged.json restored-copy.json

仅交换 version 1 的 records。work 用站点编号或独立副本签名，edition 优先文件签名，其次媒体编号与页数，缺少媒体编号时仅能按页数区分。收藏和稍后阅读按作品，进度按版本。字段 revision 递增，同版本号优先删除，其他并发写按 device 排序，重读保留最远页。extensions 可保留公开扩展字段。格式独立于 Apple 原有同步文档。导出投影不含目录、授权或账号凭据。原生快照及 restored-copy 仍有本机私有设置，只留本机，不上传。应用只更新副本中已知的作品，不自动改线上收藏或活动数据库。

Windows Visit 保存 Furthest，历史清除随 Visit 生效。配对 Web 阅读器提交 basePage，服务器拒绝覆盖已变化的页码，重复确认同一页允许通过。冲突需重新打开阅读器。未配对端无新接口，不自动发送书架文件。

--rust-shelf 验证旧记录、重读、版本页数变化、过期提交、重试和临时 SQLite 往返。合成快照验证删除、两向合并、增量重放、扩展字段、应用到副本和再次导出。修改后的 Web 资源使用锁定版本的本机 Go 模块源码重新构建，未连接真机。

## 正式读页、导入和移动端增量接口

Windows 正式 ArchiveReader 继续使用已有目录排序和按文件戳缓存的索引。nh_read_member 核对指定成员的长度和 CRC，每 64 KiB 查询取消，返回 1 时用原生 ZIP 路径处理兼容性。nh_comic_info 返回可用 UTF-8 ComicInfo 标量字段，使用 nh_text_free 释放。Windows 保留旧编码 XML、站点编号和语言策略。仓库根目录按需执行 dotnet run --project Checks -- --rust-reader 或 --rust-import。前者 8 项通过，后者 2 项通过。Native/Build.ps1 已构建两份 Windows DLL，许可说明随构建清单更新，未打发布包。

Android CorePage 与鸿蒙 libnhcbz_ohos.so 新增 listing 和 exchange。响应字节与两份 UTF-8 交换文档直接传递。两端主机桥接通过脱敏列表去重与增量对照，ARM64 链接及鸿蒙 ArkTS 编译通过。正式榜单、收藏校验、排名和页容量因端而异，保持原生。Mac 接入新增函数时用同一提交的头文件和库。

## Android 14 模拟器实测

在 Windows 上使用 API 34 x86_64 默认镜像、NDK r27d、JDK 21、Gradle 8.10.2 自带 Kotlin 编译器、android-35 和 Build Tools 34.0.0。独立测试包 io.github.styxyyc.nhcoreprobe 无网络和存储权限。以下命令从仓库根执行，GradleLib 指向 Gradle 发行版的 lib 目录。仅使用单独的本地调试签名。

    rustup target add x86_64-linux-android
    ./Core/BuildMobile.ps1 -AndroidNdk $env:ANDROID_NDK_HOME -AndroidAbi x86_64
    ./Core/android/probe/Build.ps1 -Sdk $env:ANDROID_HOME -GradleLib $GradleLib
    adb install -r Core/target/android-probe/probe.apk
    adb shell am start -n io.github.styxyyc.nhcoreprobe/io.github.styxyyc.nhshelf.CoreProbeActivity

已按脚本内步骤构建一次并运行。启动检查黑名单、去重、空增量、截断异常，随后显示 catalog.cbz，点击图片循环翻页。日志与屏幕中心像素依次为 1.png 红、2.png 绿、10.png 蓝、1.png 红。隔离模拟器已关闭。早期记录的 adb 无设备为首次验证时状态。ARM64 仍只有构建结果。

## 局域网进度定向检查

在仓库根执行 dotnet run --project Checks -- --rust-lan。测试使用临时演示书架，通过本机回环接口启动真实 MobileHost，完成一次性配对。客户端写入第 4 页后，桌面推进到第 8 页，基于第 4 页的延迟写入被拒绝。重新以第 8 页为基准回读第 2 页，最远页仍为 8。4 项通过。测试没有对局域网网卡开放端口，也未使用真实账号。
