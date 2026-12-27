# NHShelf Android 1.1.0

[下载 Android 11+ 测试版 APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.1.0/NHShelf-Android-1.1.0-debug.apk) · [版本与校验](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.1.0) · [与 iPhone 的差异及开发顺序](docs/ROADMAP.md) · [English](#english)

适用于 Android 11 及以上的手机。界面为简体中文，使用 Kotlin、Jetpack Compose 和 SQLite。默认打开本机书架，可离线阅读。此版本使用 Debug 签名，供测试使用。

> **仅限成年人。** 第三方在线目录可能含成人内容。未满 18 岁或未达当地更高年龄要求者，请勿下载、安装或使用。只访问有权阅读的作品。

## 读第一本书

1. 在书架点右上角的加号，用系统文件选择器打开 CBZ 或图片 ZIP。如果“最近”里没有显示 CBZ，可以从文件所在目录选择。
2. 点封面看详情。点“开始阅读”会保存进度。点缩略图会进入**试读**，即使翻到最后一页也保留旧进度。点“从此页开始阅读”才会更新进度。
3. 左右滑动或点屏幕两侧翻页。轻点中央显隐工具栏，双击或双指缩放，放大时可拖动。按返回键先恢复比例，再退出阅读。
4. 点页码输入目标页，也可拖动进度条或选择缩略图。连续跳看时仍可返回最初的位置。点“从此页继续”或接着翻页，就会记住新进度。
5. 从详情的更多菜单移除作品，仅删除应用内的副本与记录。请保留原书，**卸载或清空数据会丢失应用内副本和进度**。从同签名的 1.0 升级时请直接覆盖安装。

可按文件名和 ComicInfo 书名搜索。支持单卷 ZIP32 中的 Store 和 Deflate 压缩，压缩包和展开的图片总量各限 1 GiB，单图限 32 MiB，最多 4096 页。跳过隐藏项和非图片文件。

## 隐私与在线目录

在书架或发现页点左上角的盾牌。

- 关闭“保存阅读记录”可暂停写入进度。单次无痕可从作品详情的更多菜单进入。
- 全局隐私模式隐藏本机进度和在线历史，仍可看到已导入的书。可选重启时退出。无痕阅读时会限制截屏和投屏。
- 应用锁使用手机系统身份验证。每次冷启动都需验证。切到后台后可选择立即、1 分钟、5 分钟或 15 分钟后重锁。应用锁不加密外部原件。Android 11、12 开启后台遮盖时也会限制截屏。
- 在“发现”中确认年龄后可使用访客模式浏览、搜索和阅读。站点会收到搜索和图片请求，即使在隐私模式下也一样。应用不会上传本机漫画，未内置代理或账号。网络不可用时仍可读已导入的书。

## 构建

打开仓库中的 `Android/` 目录，或打开独立工程根目录。使用 JDK 17 或 21、Android SDK Platform 35、Build Tools 34.0.0 和 Platform Tools。通过 `ANDROID_HOME` 或本机 `local.properties` 指定 SDK。首次构建需联网下载依赖。

```powershell
.\gradlew.bat --no-daemon assembleDebug testDebugUnitTest lintDebug
```

macOS 或 Linux 可用 `./gradlew --no-daemon assembleDebug testDebugUnitTest lintDebug`。输出文件为 `app/build/outputs/apk/debug/app-debug.apk`。本地重编译会使用本机 Debug 签名，请勿为解决签名冲突卸载已有书库。

## 测试

- Windows PowerShell 7 可运行 `.\build.ps1 -Clean -WithDeviceTests -QaDirectory $qa`。其中 `$qa` 为原版 Pages-100.cbz 和 Tide-demo.cbz 所在目录。若未指定样本，依赖外部文件的两项单元测试会跳过。源码不包含测试书或签名密钥。
- 专用测试模拟器保持空书架、正常记录且关闭应用锁，运行 `./gradlew connectedDebugAndroidTest`。测试会创建和清理临时书，检查双指缩放、横滑、跳页、试读确认、页面重建与无痕记录。
- 在竖屏 Android 15 测试模拟器上断网，只导入未读的 Pages-100.cbz。执行 `.\qa\Verify-Reader.ps1 -Serial $serial`，对照真实页面图像检查自然排序、回看和强制重启后的进度。该脚本会改变样书进度并多次结束测试进程。
- 1.1.0 已用 Android 11 和 15 模拟器验证。Android 15 上覆盖安装 1.0 后，两本书的 ID、页码及文件摘要均保持不变。未实测 ARM 真机和生物识别硬件。

## English

NHShelf is a Simplified Chinese comic reader for Android 11 and newer. [Download the Android test APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.1.0/NHShelf-Android-1.1.0-debug.apk). Adults only. Import a CBZ or image ZIP to read offline. Keep the original files. Tap a thumbnail to preview without changing your place. The shield opens privacy settings and the optional system app lock. Private browsing still sends requests to the online catalog.

Open `Android/` in Android Studio with JDK 17 or 21 and SDK 35, or run `./gradlew assembleDebug testDebugUnitTest lintDebug`. Updates require a compatible signing key. Uninstalling deletes imported copies and progress.
