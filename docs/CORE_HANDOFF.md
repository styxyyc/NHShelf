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
