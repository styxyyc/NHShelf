# 构建、测试与更新

## Windows 构建环境

此次使用 Windows 10 19045、PowerShell 7.6.9、HarmonyOS Command Line Tools Windows x64 26.0.0.865、SDK 26.0.0.105、Hvigor 6.26.9、ohpm 26.0.0.630、工具链内 Node 24.14.1 和 Zulu JDK 21.0.13.1。ohpm 通过本地文件路径安装两份 Node-API 类型声明，脚本没有外部注册表依赖。构建脚本直接使用命令行工具内的 hvigorw.js。

仓库不捆绑 JDK 和数 GB 的华为 SDK。使用全英文路径检出仓库，进入 HarmonyOS 子目录。使用已有的对应版本，或将华为官方命令行工具和 JDK 21 的 ZIP 解压在同一个工作区中。以下为已验证的目录层次，JDK 子目录名可不同。

```text
NHshelfWork/
  .toolchain/
    command-line-tools/
      hvigor/bin/hvigorw.js
      tool/node/node.exe
      sdk/default/openharmony/
      sdk/default/hms/
    jdk-21/bin/javac.exe
  HarmonyOS/
    AppScope/
    entry/
    hvigor/
    build-profile.json5
    native/
    tools/
    tests/
```

原始 Windows CLI ZIP 的 SHA-256 为 `fedd06dccfd6134e93ca7727b6d202fcf47c3bc9c3a26a61ae7f2ccb97cf159a`。使用其他版本时，实际 API、Hvigor 警告或构建产物可能变化。

Git 检出不附带源码摘要。制作源码包时先从指定提交导出干净的 HarmonyOS 目录，在导出的目录中执行 `pwsh -File ./tools/Integrity.ps1 -Generate`，再执行 `pwsh -File ./tools/Integrity.ps1` 验证后打包。接收者在首次构建前只运行验证命令。

## 建立自己的构建

用编辑器或 DevEco Studio 打开含 `build-profile.json5` 的 HarmonyOS 目录，不要只打开 entry。下面的相对路径均从这个目录执行。脚本同时支持工程内 `.toolchain`、工作区同级 `../.toolchain` 或显式传入 `-ToolRoot`。路径中含中文时，当前机器上的工具链曾报 00306003，请优先选用全英文物理路径。

```powershell
# 本版发布命令，使用仓库中的图标和 ARM64 库
pwsh -NoProfile -File ./tools/Build.ps1 -Mode release -Clean

# 可选，从依赖源码重新编译两套引擎，并按母版重绘图标
pwsh -NoProfile -File ./tools/Build.ps1 -Mode release -Clean -Icons -Native

# 调试构建示例，工具链位置可自行指定
pwsh -NoProfile -File ./tools/Build.ps1 -Mode debug -ToolRoot D:/NHshelfWork/.toolchain
```

`-Native` 使用命令行工具内的 OpenHarmony NDK、CMake、Ninja、Clang 和系统的 tar.exe。脚本先核对 `native/vendor` 下两个源码包的摘要，再构建 `libnhshelf.so` 与 `libnhocr.so`。首次构建缺少这两个库时会自动编译，修改 C++ 或对应依赖后请加此参数强制重建。引擎按 arm64-v8a 编译，GGUF 和 Windows 测试编译器不参与 HAP 构建。OCR 权重和字典已随资源提供。参阅 [依赖来源、校验与转换](docs/THIRD_PARTY.md)。

`-Icons` 会重新生成 PNG 和 SVG，直接手改这些生成文件前先备份。需要改造型请优先改 `tools/icons.mjs` 和 `tools/shelf-mark.mjs`。脚本只在当前进程配置 HOME、缓存、JDK、SDK 和临时目录。构建与测试目录可从源码重新生成。

产物为 `entry/build/default/outputs/default/entry-default-unsigned.hap`。生成 Release 后可检查包内容和哈希。第二条使用现有 Python 3 的标准库，脚本按本次版本、包名和权限校验，变更清单后需一起维护。

```powershell
Get-FileHash -Algorithm SHA256 ./entry/build/default/outputs/default/entry-default-unsigned.hap
python -B -X utf8 ./tools/verify_hap.py ./entry/build/default/outputs/default/entry-default-unsigned.hap
```

## 测试与预览

```powershell
pwsh -NoProfile -File ./tools/Test.ps1
pwsh -NoProfile -File ./tools/Test.ps1 -Python python
pwsh -NoProfile -File ./tools/VerifyLaunch.ps1
pwsh -NoProfile -File ./tools/TestLaunch.ps1
pwsh -NoProfile -File ./tools/TestNavigation.ps1
pwsh -NoProfile -File ./tools/TestPages.ps1
pwsh -NoProfile -File ./tools/Preview.ps1 -View Startup
pwsh -NoProfile -File ./tools/Preview.ps1 -View Recovery
pwsh -NoProfile -File ./tools/Preview.ps1 -View StoreError -Dark
pwsh -NoProfile -File ./tools/Preview.ps1 -View Discover
pwsh -NoProfile -File ./tools/Preview.ps1 -View Shelf -Tablet -Dark
```

第一条离线运行产品逻辑和推荐位置比较。第二条另用 Python 3.9 以上重算 dev、holdout、all 指标。两者默认读取源码包内的 `tests/reference`，也可以用 `-Reference` 指向完整解压的 R2 根目录。GUI 预览需同版 SDK Previewer。预览器用临时工程、合成书目和样本图片，输出写入 `test-output/previews`，不会发布或签名。离线套件不执行 `tests/public.mjs`，后者仅适合获授权的独立匿名查询。

执行 VerifyLaunch 前先在同一工程执行 Release 构建。它读取本次 HAP 的字节码和编译产生的同批资源、模块映射，验证路由进入 Index。命令行 Previewer 不创建完整的 UIAbility 沙箱，在本机停于 `B10-05` 符合预期。请勿把这一项记成设备启动通过。

Startup、Recovery、StoreError 使用 `test-output/startup-app` 中的调试副本，传入隔离测试目录，禁用真实网络传输，保留生产页面表和正常的启动调用。StoreError 只在首次访问注入失败，重试应能继续。Discover 等演示页面使用另一份 `test-output/preview-app` 和模拟样本，不验证应用生命周期。

`TestLaunch.ps1` 包含 `VerifyLaunch.ps1`，并以离线副本分别点击恢复入口、重试、本机书架和注入故障的重试。`TestNavigation.ps1` 会实际点击、滑动并读取 ArkUI 组件树，核对卡片、翻页、试读、相关作品和宽屏导航。`TestPages.ps1` 会构建带测试页的隔离副本，在 SDK 中检查 10 组识别、翻译、对照和嵌字操作，使用 `tests/preview/qa-vision.json` 的主机实测回放。预览命令使用同一份输出目录，请顺序执行。

### 单独运行真实模型测试

在 Windows x64 上将 [llvm-mingw 20261215](https://github.com/mstorsjo/llvm-mingw/releases/tag/20261215) 的 `llvm-mingw-20261215-ucrt-x86_64.zip` 解压到工作区的 `.toolchain` 子目录，再将 [模型](docs/MODEL.md) 置于 `OfflineModel`。以下路径可按实际目录调整。

```powershell
$cc = 'D:/NHshelfWork/.toolchain/llvm-mingw-20261215-ucrt-x86_64/bin'
$gguf = 'D:/NHshelfWork/OfflineModel/Index-Translate-2B.Q4_K_M.gguf'
pwsh -NoProfile -File ./tools/TestNative.ps1 -HostCompiler $cc -Model $gguf
Get-FileHash ./test-output/qa-vision.json, ./tests/preview/qa-vision.json
```

脚本通过 JDK 解码四页 CBZ，编译主机版引擎和两份绑定，运行真实识别、翻译、取消、导入、校验、布局与资源释放测试。测试会在工作区生成临时模型副本，请另留数 GB 空间。`-ReuseEngines` 仅适用于本次构建树中的主机目标仍存在且未改引擎时。运行 `-Clean` 后重新编译主机测试即可。不同 CPU 或工具版本可能改变识别的分数、标点或译文，请先检查实际差异，再决定是否更新预览夹具。生成文件不参与签名。

## 签名、安装和更新

1. 本版应用 ID 为 `com.nhshelf.reader`，版本 1.5.0，versionCode 11。转交的 HAP 没有签名。请由签名方用与该包名、目标设备和分发方式匹配的有效证书及描述文件处理。无需把私钥或账号发回给开发人员。
2. 签名后由持机人在获授权设备上使用 DevEco Studio 或其已有的受信安装流程安装。调试包需核对设备授权和有效期。实况窗权益需单独确认。先使用测试书库验证，避免覆盖个人资料。
3. 后续升级保留应用身份、签名体系和用户数据目录，增加 versionCode，先在测试机验证覆盖升级、阅读进度和已下载文件。若提示证书冲突或版本不匹配，先排查签名和版本，不要卸载清库。
4. 持机人按 [复测说明](docs/RETEST.md) 试启动和断网进入书架。对方签名或重新构建后应单独记下新文件的哈希。本次提供的哈希只用于识别已交付的未签名文件。
