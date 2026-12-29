<p align="center"><img src="AppScope/resources/base/media/launch_logo.png" width="76" alt="NHshelf"></p>

<h1 align="center">NHshelf · HarmonyOS</h1>

<p align="center">从书架打开本地漫画，或在发现页接着读。想先翻几页，点详情里的缩略图就好。</p>

<p align="center"><a href="../README.md">全部平台</a> · <a href="https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.6.0/NHshelf-1.6.0-HarmonyOS-release-unsigned.hap"><strong>下载未签名 HAP</strong></a>　·　<a href="https://github.com/styxyyc/NHShelf/releases/tag/harmonyos-v1.6.0">1.6.0 发布说明</a>　·　<a href="https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.6.0/SHA256SUMS.txt">SHA-256</a>　·　<a href="#english">English</a></p>

> **18+ · 仅限成年人。** 在线目录可能包含成人内容。未满 18 岁或未达当地更高年龄要求者，请勿查看预览、下载、安装或使用。

![平板深色详情页，封面与阅读操作并排，下面是可以左右滑动的书页预览](docs/images/tablet-detail.jpg)

<p align="center"><a href="docs/PREVIEWS.md">更多界面</a>　·　<a href="BUILD.md">从源码构建</a>　·　<a href="TEST_REPORT.md">测试报告</a>　·　<a href="docs/RETEST.md">真机复测</a></p>

## 设备与安装

探索会把熟悉的作者与新题材穿插推荐。接近本批末尾时，应用会准备下一批作品并复用已缓存的封面。

版本 **1.6.0** 使用 ArkTS、ArkUI 和 Stage 模型。手机和平板共用一个 ARM64 Release HAP，包名为 `com.nhshelf.reader`。

面向 HarmonyOS 7 手机和平板。已完成 SDK 布局预览，待签名后真机复测。

**安装前需要签名。** 下载后先核对 [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.6.0/SHA256SUMS.txt)，再使用与包名、目标设备及分发方式相符的证书和描述文件签名。覆盖升级前备份书库，单独保存恢复码，沿用原签名身份。遇到签名冲突请保留原安装和数据，先检查签名与版本号。详见[签名、安装和更新](BUILD.md#签名安装和更新)。

## 从哪儿开始读

<p align="center"><img src="docs/images/discover.jpg" width="30%" alt="发现与续读"> <img src="docs/images/shelf.jpg" width="30%" alt="本机书架"> <img src="docs/images/detail.jpg" width="30%" alt="手机详情与书签"></p>

- **本机书架**　在「书架 → 本机」点右上角加号，选择 CBZ 或图片 ZIP。已导入的书和已完成的下载可以离线阅读。断网时可以从发现页直接打开本机书架。
- **发现与搜索**　应用独立访问 nhentai.net 的目录。使用访客模式浏览、搜索和查看详情。需要账号的操作由用户自行登录授权。
- **继续阅读**　点卡片看详情，点右边的书形按钮从上次的位置打开。左右滑动可换书。
- **试读**　点封面、书签或预览图进入临时预览。直接返回会保留原进度。想从当前页接着读，点「从此页开始阅读」。
- **阅读与隐私**　支持单页、双页、条漫和缩放。在「我的」开启无痕阅读后，不写入阅读进度、历史或推荐学习记录，也不显示阅读实况。
- **文字**　提取文字和简繁转换可直接使用。跨语言翻译需另行导入[离线模型](docs/MODEL.md)，默认关闭自动翻译。详见[翻译与嵌字](docs/TRANSLATION.md)。

截图由 HarmonyOS SDK Previewer 使用项目自制样书生成。正式包不含演示书、调试入口和可选 GGUF 模型。设备端效果以实测为准。

## 本版改动

- 在阅读设置中开启自动裁边或智能夜间显示。黑白页反色，彩页使用暖纸色。裁边保留安全余量，仅用于分页原图。条漫、嵌字和导出保留原构图。
- 翻到末页后可点“下一本”，优先按包含当前作品的书单顺序，其次参考书架及待读。支持关闭提示。新增首次阅读手势提示和 20、30、60 分钟休息提醒。
- 书架 → 排序 → 多选作品，可以全选筛选结果，批量加入待读或书单。展开书单后拖动作品右侧手柄调整顺序。
- 搜索时提供最近用过的关键词和已加载目录中的书名与标签。可以关注作者、标签与搜索组合。发现页对已加载目录中匹配的作者或标签标记新作。没有后台推送，无痕模式隐藏建议和关注。

完整记录见[更新日志](CHANGELOG.md)。

[主机回归和 SDK 检查](TEST_REPORT.md)覆盖离线恢复、临时预览、确认进度和异常恢复。早期版本 曾有手机白屏退出反馈，仍缺少设备故障栈。请按[最短复测步骤](docs/RETEST.md)检查签名后的冷启动和覆盖升级。

## 构建

在 Windows 英文路径中检出项目，进入 `HarmonyOS` 目录。按[构建说明](BUILD.md)准备 HarmonyOS CLI 26、JDK 21 和 PowerShell 7。可以使用同级 `.toolchain`，也可以在构建和测试命令中传入 `-ToolRoot`。

```powershell
pwsh -NoProfile -File ./tools/Integrity.ps1
pwsh -NoProfile -File ./tools/Test.ps1
pwsh -NoProfile -File ./tools/Build.ps1 -Mode release -Clean
pwsh -NoProfile -File ./tools/TestLaunch.ps1
pwsh -NoProfile -File ./tools/TestNavigation.ps1
pwsh -NoProfile -File ./tools/TestPages.ps1
```

输出文件为 `entry/build/default/outputs/default/entry-default-unsigned.hap`。仓库包含对应的 ARM64 库、原生代码及依赖源码快照。改动原生实现后请用 `-Native` 重编。

[架构说明](ARCHITECTURE.md) · [依赖与许可](docs/THIRD_PARTY.md) · [验收表](ACCEPTANCE.md) · [开发状态](STATUS.md)

## English

**Adults only (18+ or the higher local minimum age).** The online catalog may contain adult content. The app interface is in Simplified Chinese.

[All platforms](../README.en.md) · [Download the unsigned HAP](https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.6.0/NHshelf-1.6.0-HarmonyOS-release-unsigned.hap) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.6.0/SHA256SUMS.txt) · [Screenshots](docs/PREVIEWS.md)

Explore mixes familiar creators with new topics and prepares the next batch as you approach the end.

NHshelf 1.6.0 is a native ArkUI reader targeting HarmonyOS 7 on phones and tablets. Physical testing is pending. Sign the ARM64 package before installing. Back up your library and keep the original signing identity and bundle ID (`com.nhshelf.reader`) for updates.

Import a CBZ or image ZIP with the plus button under 书架 → 本机. Tap a card to see details or the book icon to resume. Page previews preserve your place until you choose 从此页开始阅读. Completed downloads and imports work offline. Cross-language translation needs a separate local model. The release contains no demo books or GGUF weights.

Rust N-API 库与原生解码及 OCR 库一同打包。参见 [共享库构建](../docs/BUILD.md)。公共书架文件交换支持同账号进度及收藏，首次请先使用完整文件。
