# NHShelf Android

Android 8.0 及以上手机的中文漫画阅读器。当前为 **1.0.0 源码测试版**，使用 Kotlin、Jetpack Compose 和 SQLite。默认打开本机书架，无需连接电脑或登录。

[与 iPhone 版的差距和开发顺序](docs/ROADMAP.md) · [构建与验收](#构建) · [English](#english)

> **仅限成年人。** 第三方目录可能含成人内容。未满 18 岁或当地要求的更高年龄者，请勿下载、安装或使用。请遵守所在地法律和站点条款，只访问有权阅读的作品。

## 从第一本书开始

1. 点书架右上角的加号，在系统文件管理器中选择 CBZ 或含图片的 ZIP。若“最近”没显示 CBZ，请在文件所在目录选择。
2. 点封面看详情，再点“开始阅读”。点详情缩略图可从该页开始，**会更新续读位置**。可按文件名和 ComicInfo 书名搜索。
3. 左右滑动或点两侧翻页，点中央显隐工具栏。双击或双指缩放，放大时可拖动。系统返回先恢复比例，再退出阅读。
4. 点页码输入目标页，或拖动进度条并松手。点书架上的继续阅读卡片可回到上次成功显示的位置。
5. 在详情的更多菜单中移除作品，仅删除应用内副本和进度，保留外部原件。

文件导入后可断网阅读。请保管原文件，卸载或清空应用数据会丢失应用内副本和进度。当前接受单卷 ZIP32 的 Store 和 Deflate 压缩方式，压缩包和展开的图片合计各限 1 GiB，单图限 32 MiB，最多 4096 页。隐藏目录和非图片条目会跳过，损坏、过大或含不安全路径的压缩包会被拒绝。

## 在线目录与隐私

进入“发现”并确认年龄后，可用访客模式搜索关键词、正整数作品编号或查看最新上架。在线阅读依赖手机网络和第三方服务。应用通过 HTTPS 访问 nHentai 的访客接口，站点会收到相应搜索与图片请求。本机文件不会上传。无需账号、密钥或全盘存储权限。

当前没有应用锁、无痕阅读或自动备份。在线记录和本机作品分开保存在设备上。请勿在反馈中上传私人书库、文件路径、密钥或个人截图。

## 构建

在 Android Studio 中打开仓库下的 `Android/` 目录，或在该目录中使用 Gradle Wrapper。需要 JDK 17 或 21、Android SDK Platform 35、Build Tools 34.0.0 和 Platform Tools。通过 `ANDROID_HOME` 或本机 `local.properties` 提供 SDK 路径。首次构建需要下载依赖。

```powershell
.\gradlew.bat --no-daemon assembleDebug testDebugUnitTest lintDebug
```

macOS 或 Linux 使用 `./gradlew --no-daemon assembleDebug testDebugUnitTest lintDebug`。生成的测试包位于 `app/build/outputs/apk/debug/app-debug.apk`。使用开发机本地的 Debug 签名，不适合公开分发。后续覆盖安装需保持相同的应用标识和兼容的签名。

## 测试

- 常规单元测试覆盖自然排序、压缩包限制、CRC、路径、进度与站点数据解析。两项额外测试依赖外部样本 `Pages-100.cbz` 和 `Tide-demo.cbz`。可将 `NHSHELF_QA` 指向存放原版样本的目录，未指定时这两项跳过。源代码中未附带漫画文件。
- 在只连接专用测试模拟器的环境中，执行 `./gradlew connectedDebugAndroidTest`。设备测试创建临时图书并验证缩放、拖动、系统返回、跳页和翻页。请勿使用个人书库。
- 在 Windows PowerShell 7 下，给竖屏测试模拟器断网，书架仅保留刚导入且未读的 `Pages-100.cbz`，执行 `.\qa\Verify-Reader.ps1 -Serial $serial`。该脚本会改变这本样书的进度并两次强制结束应用进程，检查真实图片和页码。
- 1.0.0 在 Android 15 模拟器上实测了 390 dp 和 360 dp 宽度，含三键及手势导航。100 页样书的第 2、10、100 页顺序正确，断网强制重启两次后分别恢复第 68 和第 6 页。实体机和最低系统版本还需验证。

## English

This is the Android phone preview of NHShelf. The interface is in Simplified Chinese. Adults only. Import a CBZ or an image ZIP with the system picker, then tap a cover to read. Imported copies work offline. Keep your original files. Uninstalling the app removes local copies and progress. Optional guest browsing sends requests to the third-party catalog.

Open `Android/` in Android Studio with JDK 17 or 21 and Android SDK 35. Run `./gradlew assembleDebug testDebugUnitTest lintDebug` in this folder. The locally signed debug APK is written to `app/build/outputs/apk/debug/app-debug.apk`.
