# NHShelf Android 1.2.0

[下载 Android 14+ 测试版 APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.2.0/NHShelf-Android-1.2.0-debug.apk) · [发行说明与校验](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.2.0) · [与 iPhone 的对照和开发顺序](docs/ROADMAP.md) · [English](#english)

面向 **Android 14 及以上手机**，界面为简体中文。首次打开是空书架，可离线使用。1.2.0 沿用 1.1.0 的 Debug 签名，可直接覆盖升级。请保留原文件，避免卸载或清空数据导致书库丢失。

> **仅限成年人。** 第三方在线目录可能包含成人内容。未满 18 岁或未达当地更高年龄要求者，请勿下载、安装或使用。只访问和保存有权使用的作品。

## 界面预览

<p align="center">
  <a href="docs/images/shelf.png"><img src="docs/images/shelf.png" width="23%" alt="书架、续读卡和三列封面"></a>
  <a href="docs/images/detail.png"><img src="docs/images/detail.png" width="23%" alt="详情、书签和选页试读"></a>
  <a href="docs/images/reader.png"><img src="docs/images/reader.png" width="23%" alt="阅读器、缩略图、进度条和页码"></a>
  <a href="docs/images/overview.png"><img src="docs/images/overview.png" width="23%" alt="深色模式下的全页总览"></a>
</p>

截图来自 Android 15 模拟器，使用项目自制的测试图书。APK 不包含样书。

## 读第一本书

1. 在书架点右上角加号，可多选 CBZ、图片 ZIP 或散图。多张散图按文件名自然排序并合订。图片目录、原位置只读挂载在「我的 → 文件与存储」。
2. 点封面进入详情。点「开始阅读」会保存进度，点缩略图进入试读。试读时只有点「从此页开始阅读」才会更新位置。
3. 左右滑动或点屏幕两侧翻页，轻点中央显隐工具栏。双击或双指缩放，放大后可以拖动。点页码跳页，临时跳看可返回原页。点「从此页继续」或接着翻页就会记住新进度。
4. 点书签图标标记当前页，点右上角菜单打开全页总览和本书设置。可选单页、条漫、双页和横屏双页，支持右起阅读、裁边、夜间效果和休息提醒。长按书页可复制、分享、保存原图或换封面。
5. 续读卡上的小封面通往详情，卡片其余区域直接续读。长按书架封面可批量整理。详情菜单可编辑本机信息、关联多个版本、手动对齐页码和拆分版本。

支持单卷 ZIP32 的 Store 与 Deflate 压缩。压缩包和展开图片总量各限 1 GiB，单图限 32 MiB，最多 4096 页。遇到失效文件，可在「文件与存储」重新授权或选择原文件修复。系统没有为某些外部文件提供随机读取时，应用会建立临时副本。

## 隐私与备份

- 点右上角盾牌可设置全局隐私、暂停记录、系统身份验证、后台遮盖和重锁时间。详情菜单可单次无痕阅读。应用锁限制进入应用，文件管理器中的原件由用户自行保管。
- 在「我的 → 备份与恢复」导出完整备份。**手动加密只保护阅读记录，漫画副本仍为原格式。** 请先另存恢复码。自动增量目录未加密，离开应用时会尝试写入新增副本和更新后的记录。
- 恢复会先校验、预览，默认保留已有记录。外部挂载需要重新授权，未匹配的挂载记录会跳过。账号凭据、应用锁和站点下载不参与备份。

## 发现、账号与下载

「发现」支持访客浏览、编号与链接、最近搜索、榜单、标签和组合筛选。关注更新合并各项条件的首页并去重。在线请求会发送到站点，即使在无痕模式下也一样。APK 未内置代理或账号。

在「我的 → 账号与书库」手动连接自己的 API Key。凭据由 [Android Keystore](https://developer.android.com/privacy-and-security/keystore) 中的密钥保护。访客与各账号有独立的书库。移除账号会删除本机凭据与头像，重新连接同一账号可找回保留的书库。

登录后可同步官网收藏，在详情申请站点授权的整本 CBZ，或从当前页保存至结尾。下载队列默认仅使用 Wi-Fi，在前台执行。按页任务续存时跳过已存页，整包中断后可能需重新获取。可检查、补齐、移除和导出完整 CBZ。

**验证范围**　真实访客接口已测试。账号凭据隔离、收藏确认逻辑、断点续存、损坏页修复及导出再导入已用本机测试数据核验。真实账号登录、官网收藏读写和站点下载授权尚未实测。

## 构建

打开仓库中的 `Android/` 目录或独立工程根目录。使用 JDK 17 或 21、Android SDK Platform 35、Build Tools 34.0.0 和 Platform Tools，通过 `ANDROID_HOME` 或 `local.properties` 指定 SDK。首次构建需要联网下载依赖。

```powershell
.\gradlew.bat --no-daemon assembleDebug testDebugUnitTest lintDebug
```

macOS 或 Linux 可运行 `./gradlew --no-daemon assembleDebug testDebugUnitTest lintDebug`。输出为 `app/build/outputs/apk/debug/app-debug.apk`。自行编译会使用本机的 Debug 签名。签名不同时先备份书库，切勿直接卸载。

## 测试

- PowerShell 7 可运行 `.\build.ps1 -Clean -WithDeviceTests -QaDirectory $qa`。将 `$qa` 指向原版 Pages-100.cbz 和 Tide-demo.cbz 的目录。缺少样本时两项依赖外部文件的单元测试会跳过。源码不含样书或签名密钥。
- 在专用的 Android 14+ 访客测试模拟器上使用默认布局，关闭应用锁并开启正常记录，运行 `./gradlew connectedDebugAndroidTest`。设备测试会创建并清理临时图书，覆盖手势、试读、文件边界、账号隔离和离线处理。
- 在竖屏模拟器上断网，只导入未读的 Pages-100.cbz。执行 `.\qa\Verify-Reader.ps1 -Serial $serial` 可对照页面图像核对排序、回看和重启恢复。脚本会写入样书进度并多次结束测试进程。
- 1.2.0 交付构建通过 44 项单元测试，Android 14 和 15 模拟器各通过 10 项设备测试。Android 14 已从 1.1.0 覆盖升级。ARM 实体手机和生物识别硬件尚未实测。

## English

NHShelf is a Simplified Chinese comic reader for **Android 14 and newer**. [Download the test APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.2.0/NHShelf-Android-1.2.0-debug.apk). Adults only. Keep your originals and back up your library before uninstalling. You can update the published 1.1.0 build in place.

Import CBZ files, image ZIPs or loose images for offline reading. Tap a thumbnail to preview a page without changing your place. Find bookmarks, lists, reading settings, storage, backup and accounts under the third tab. Online requests reach the external site even in private mode. Live account sign-in, remote favorites and authorized downloads still need validation with a real account.

Open `Android/` in Android Studio with JDK 17 or 21 and Android SDK 35, or run `./gradlew assembleDebug testDebugUnitTest lintDebug`. The published APK uses a Debug signing key. Locally built APKs may have a different signature.
