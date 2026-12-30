# 智能书架 JSON 契约与合成样本

基线 c3eb2b8。四端都可以复用 Core/src/discovery/smart.rs。入口为 nh_discovery，UTF-8 JSON 输入按字节计长，无 BOM。成功返回 UTF-8 JSON 字符串数组。已有桥接负责 nh_text_free。旧核心可能也报告 ABI 1，接入时用 request.json 检查实际能力，不要把旧二进制拒绝请求当成空书架。

## 数据

直接发送 request.json，期望 ["007","本地🌙"]。cases.json 各行可替换完整 items 或 rule，未指定的部分取样本原值。expected 只在测试端使用，null 表示桥接拒绝，实际协议不返回 JSON null。

- op 固定为 smart。items 数组与 rule 对象必传，允许 [] 和 {}。字段名区分大小写，不传 null。
- 每项必传字符串 id、title、author、language，有符号 32 位整数 pages、current、furthest 和布尔值 finished、multi。未知文字传空串，未知语言可用 und。ID 始终为字符串，保留前导零、非 ASCII 和大整数原文。按当前书库逻辑作品生成一项，multi 表示具有多个版本，不表示多语言。
- rule.state 默认为 all。finished 为真时归入 finished。否则 current 或 furthest 大于零归入 reading，其余归入 unread。调用方计算完成标志，核心不根据最后一页另行推断。
- query 默认空，去首尾空白，对标题或作者独立做 NFKC 和小写后的字面子串匹配。language 默认空，去除规则首尾空白后按 ASCII 忽略大小写精确匹配，不自动折叠地区。minPages 默认 0，负值按 0，含边界。multiOnly 默认 false。全部条件同时满足，输出保留原顺序和重复 ID，不排序、不去重。

## 接入

**Windows** 使用 Shelf.Library.SmartRules.Filter(items, rule)。未知状态会导致 JsonException。

**Android** 现有 Core/android/main/CorePage.kt 已通过 Android/app/build.gradle 纳入源码。DiscoveryCore.call 为私有，独立调用可以直接使用同一包内的 JNI 方法。payload 是已经编码好的请求 JSON 字符串。

~~~kotlin
check(CorePage.available)
val bytes = requireNotNull(CorePage.discovery(payload.encodeToByteArray()))
val ids = org.json.JSONArray(bytes.decodeToString())
val result = List(ids.length()) { ids.getString(it) }
~~~

**HarmonyOS** 通过 entry/src/main/ets/core/DiscoveryCore.ets 的 calculate 传递对象，勿把已经序列化的字符串再编码一次。NativeShelf.ets 已导出 discovery。原生返回空指针会抛错。

~~~typescript
const ids = JSON.parse(calculate(request)) as string[]
~~~

**Apple** 现有 iOS/Scripts/apple-core.sh 提供 NHShelfRust 模块与 NHSHELF_DISCOVERY 编译条件。确保实际链接的 Rust 静态库包含 smart。用 AppleCore.discovery(request, as: [String].self)，nil 为失败。SmartCheck.swift 可与 AppleCore.swift 放在同一测试构建模块中，传入两个 JSON 文件内容执行：

~~~swift
try SmartCheck.verify(request: Data(contentsOf: sampleURL), cases: Data(contentsOf: casesURL))
~~~

## Windows x64 宿主验证

需要 PowerShell 7.4+、Visual Studio x64 C++ 工具链、.NET 10、JDK 21、Kotlin 编译器及依赖（实测 Gradle 8.10.2 的 lib 目录自带 Kotlin 1.9.24）、Node 26 和对应头文件、node.lib。Release 目录放同次构建的 nhshelf_core.dll 和 nhshelf_core.dll.lib。可在 Core 下用 cargo build --locked --release 生成。各路径参数使用绝对路径。

~~~powershell
./Core/samples/smart/Check.ps1 -JavaHome $jdk -KotlinLib $gradleLib -NodeInclude $nodeHeaders -NodeLib $nodeLib -VsDevCmd $vsDevCmd -Release $rustRelease
~~~

脚本在临时目录生成合成输入并逐条断言，任何差异导致失败。只编译验证所需的宿主桥接，不构建各平台应用。Windows 走实际 SmartRules 和哈希验证；Android 走实际 CorePage.kt、bridge.cpp 和桌面 JVM；HarmonyOS 使用原始 discovery 回调，在临时副本中将模块注册替换为 Node N-API，沿用 calculate 源码并适配 ArkTS TextEncoder。三者使用同一 Windows Rust DLL。

实测每条宿主路径各通过 16 个用例。没有在 Android ART、鸿蒙设备或 Apple 工具链上运行。宿主测试不覆盖 ArkTS 原生编码器、移动端打包、设备 ABI 或产品 UI。应用侧仍须按目标架构更新 Rust 二进制并确认字段映射。
