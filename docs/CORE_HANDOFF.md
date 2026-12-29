# CBZ 交接

基线 main 572110a0832ac778c65c18aa1af25a822ed9c19b。用 git log -1 --format=%H -- Core/nhshelf.h 定位首版 ABI 提交。从该提交创建 core-ios，已有分支则合入该提交。仅接独立检查入口。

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

Core/android/CorePage.kt 通过 libnhcbz_jni.so 返回页数、UTF-8 页名和 ByteArray。Gradle 仅在指定属性时加入 androidTest。接入 API 34+ ARM64 设备后在 Android 目录执行单个仪器测试。

    ./gradlew.bat -PcoreProbe "-Pandroid.testInstrumentationRunnerArguments.class=io.github.styxyyc.nhshelf.CorePageTest" :app:connectedDebugAndroidTest

已链接 AArch64 JNI 库并核对导出。Gradle :app:sourceSets 验证测试目录、资产和库路径，Kotlin 编译器结合 android-35、AndroidX 与 JUnit 单独编译测试源码通过。Windows JVM 加载同源 JNI 和 Windows Rust DLL，用 ImageIO 验证 3 页名称、红绿蓝及截断异常。adb 无连接，未运行 Android BitmapFactory 仪器测试，未验证设备显示。

### HarmonyOS

Core/ohos/Stage.ps1 使用仓库 HarmonyOS 的工程配置，在 Core/target/ohProbe 建独立调试应用 com.nhshelf.cbzprobe。仅调用 libnhcbz_ohos.so。已配置 SDK 命令行环境时执行：

    ./Core/ohos/Stage.ps1
    cd Core/target/ohProbe
    ohpm install
    hvigorw --mode module -p module=entry@default -p product=default -p buildMode=debug default@CompileArkTS --no-daemon

AArch64 库已链接 libace_napi.z.so，资源与 ArkTS 编译生成 modules.abc。Windows Node 仅替换模块注册入口，使用同一 readPage 和 Windows Rust DLL 读三页，主机解码核对红绿蓝，截断文件抛错。hdc 无目标。待设备验证首图、下一页、末页回到第一页和退出释放。未签名、安装或发布。
