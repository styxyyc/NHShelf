# NHShelf Android 1.5.0

[全部平台](../README.md) · [下载 Android 14+](https://github.com/styxyyc/NHShelf/releases/download/android-v1.5.0/NHShelf-Android-1.5.0.apk) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/android-v1.5.0/SHA256SUMS.txt) · [发行说明](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.5.0) · [iPhone 对照与开发顺序](docs/ROADMAP.md) · [English](#english)

Android 11–13 请选 [1.1.0 测试版及校验文件](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.1.0)。

**仅限成年人。** 第三方在线目录可能包含成人内容。未满 18 岁或未达到当地更高年龄要求者请勿下载、安装或使用。只访问和保存有权使用的作品。

<p align="center">
  <img src="docs/images/shelf.png" width="23%" alt="发现与继续阅读">
  <img src="docs/images/detail.png" width="23%" alt="作品详情">
  <img src="docs/images/reader.png" width="23%" alt="单页阅读">
  <img src="docs/images/overview.png" width="23%" alt="全部页面">
</p>

截图使用开发版示例素材，正式版不含演示书库。演示作品、语言图标和应用图标取自本仓库 [iOS 资源](../iOS/NHShelf/Resources)。[演示画稿说明](../iOS/Docs/演示画稿.md)

在「我的 → 每行封面数量」或「书架 → 浏览方式」选择每行 2、3 或 4 本，默认 2 本。发现、书架、官网收藏和相关作品使用同样的封面布局。

## 探索与连续浏览

从收藏或选中的作品出发探索，推荐会尽量减少重复。允许预取时，靠近列表末尾会提前获取下一页。切换作品时复用封面，优先显示当前屏幕上的图片。

## 图片缓存与预加载

阅读器默认前后各预载最多 3 页，优先准备翻页方向的页面。已保存的全局和单本配置继续生效，可在「我的 → 阅读与手势」调整。退出阅读器会取消预载并释放本次阅读的临时页图，保留封面、进度和离线下载。

发现、书架及官网收藏会按滚动方向提前加载最多六张在线封面。封面使用现有图片内存预算的四分之一，命中磁盘缓存时无需等待网络下载。关闭历史、无痕或启用第三方镜像时不主动预取封面。

当前书库的在线图片缓存最多 192 MiB 或 800 项，按最近使用时间淘汰。无痕、关闭历史和选择第三方镜像时不使用该磁盘缓存。可在文件与缓存管理中清理，离线下载不受影响。翻页停稳后按阅读方向优先预载，页数可设为 0–3。

## 网络检测

在「我的 → 网络与存储 → 网络检测」检查公开目录、详情、封面和阅读图片，报告可复制。检测不使用账号或自定义镜像。自动模式会尝试系统 IPv6 和内置 IPv4，优先使用通过 TLS 验证的连接。网络切换后重新选择。

## 检查更新

1.5.0 请使用正式 APK，可覆盖升级上一正式版。独立体验版与正式版数据分开。历史兼容包仍保留在 1.3.13 发布页，不能覆盖安装当前版本。

访客目录首条直连线路异常后，自动尝试 HTTP/1.1 和 TLS 1.2 兼容连接，保留证书验证。连接全部失败时显示各线路失败阶段。访客首页在网络异常时可使用最近 24 小时的成功目录。隐私模式和第三方内容镜像不写入该缓存。

从 1.3.4 升级请手动覆盖安装一次。版本查询优先使用 GitHub 官方接口，可回退至 GitHub Raw 和 jsDelivr。下载同时测试 GitHub 文件接口、发布链接和 gh-proxy.com，保留最先收到 96 KiB 安装包数据的连接。


在「我的 → 检查更新」手动查询 GitHub 的 Android 发布包。点下载并安装后留在页面，应用将校验大小、SHA-256、包名、签名及版本，再交给系统安装。首次安装可能需允许此来源。也可用浏览器下载。

## 直连和镜像

在「我的 → 网络与存储」调整联网方式。智能 DNS 直连默认开启，访客浏览默认优先使用三组内置官方线路，前两组可手动设为优先线路。连接失败后回退至系统及腾讯公共 DNS，保留 HTTPS 证书校验。图片传输失败时最多尝试三个官方节点。解析成功仍可能因网络限制而无法访问。

备用镜像默认关闭。仅访客书库可用，请添加自己信任的 HTTPS 域名并选择启用。镜像需兼容原站 /api/v2/ 和 /galleries/ 路径。官方连接失败时，所选镜像可看到公开请求中的搜索词、作品编号和图片路径。账号密钥、收藏操作、授权下载不转发。不跟随重定向。可随时选择「不使用镜像」。

## 先试一遍续读

1. 首次启动进入访客书库的「发现」页，可直接浏览或搜索。登录账号和已有访客记录在覆盖安装后保留。
2. 轻点画面中央显示或隐藏工具栏。左右滑动或点两侧翻页，双击、双指缩放。点页码、拖动进度条、点缩略图或全页总览可跳页。临时跳看可回原页，点「从此页继续」或继续翻页才会保存新位置。
3. 阅读器右上角可加书签或打开本页菜单，右下角可调本书阅读设置。支持单页、条漫、双页、横屏双页和右起阅读。全局设置在「我的 → 阅读与手势」。
4. 在「书架 → 本机」导入 CBZ、图片 ZIP、散图或挂载外部文件。书架横滑可切换在读、收藏、待读、本机、书签和历史。切换浏览方式的菜单里可管理书单。
5. 「发现」左上角进入标签和排行榜，右上角筛选或搜索。「探索」可选书、横滑浏览、加入收藏或待读。当前按已有内容和标签相似度选书，未复现 iOS 完整个性化推荐。

## 书库与升级

1.2.0 用户可直接覆盖升级，原访客或账号书库会保留。点「我的」顶部书库卡片可以切换访客或个人账号。各书库独立保存导入文件、进度和收藏。请保留原件，避免卸载或清除数据。

发现页会直接请求站点。APK 不内置代理或账号。连接个人账号需手动输入自己的 API Key。密钥由 Android Keystore 保护。真实账号登录、官网收藏和站点授权下载尚未实测。下载队列在前台运行，默认仅使用 Wi-Fi。下载页可检查、补齐、移除和导出完整 CBZ。

「我的 → 隐私与记录」可启用应用锁和隐藏记录。无痕阅读不会阻止向站点发送在线请求。「我的 → 备份与恢复」支持 ZIP 和增量目录。手动加密仅保护记录，漫画和自动增量目录未加密。账号凭据、应用锁及站点下载不会备份。挂载文件需保留原件并重新授权。

## 构建

使用 JDK 17 或 21、Android SDK Platform 35、Build Tools 34.0.0。打开仓库的 Android 目录，设置 ANDROID_HOME 或 local.properties。

```powershell
.\gradlew.bat --no-daemon assembleRelease testReleaseUnitTest lintRelease
```

生成文件位于 `app/build/outputs/apk/release/app-release-unsigned.apk`。自行构建需自行签名。官方包保留原安装证书，仓库不含密钥。

## 测试

设置 NHSHELF_QA 指向原版 Pages-100.cbz 和 Tide-demo.cbz 的目录，再运行单元测试。缺少样书时依赖它们的测试会跳过。使用独立 Android 14+ 模拟器运行 `.\gradlew.bat connectedDebugAndroidTest`。设备测试会在当前未锁定的测试书库创建临时图书并修改阅读记录。

在断网的竖屏模拟器访客书库中只导入未读的 Pages-100.cbz，执行 `.\qa\Verify-Reader.ps1 -Serial $serial` 可核对页面排序、临时回看和强制结束进程后续读。

## English

Explore from favorites or a selected title. When network settings permit, the app prepares upcoming covers and fetches the next page near the end of the list.

[All platforms](../README.en.md) · [Android 11–13 test build (1.1.0)](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.1.0)

[Download Android 1.5.0](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.5.0). Android 14+, Simplified Chinese, adults only. Fresh installs open the guest library. Existing 1.2.0 libraries are retained on upgrade. Switch libraries from the top card in the last tab. Import files from the fourth section of the bookshelf tab. Back up your originals before uninstalling. Use JDK 17 or 21 and SDK 35 to run `./gradlew assembleRelease testReleaseUnitTest lintRelease`.

构建当前版本前请按 [共享库构建说明](../docs/BUILD.md) 生成 ARM64 和 x86_64 两种 JNI 库。「我的 → 备份与恢复」可配对 Windows。前台自动同步需主动开启，阅读中不会每翻一页就联网。
