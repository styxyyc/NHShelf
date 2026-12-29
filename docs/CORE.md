# Rust Core · ABI 1

Core/src 与 Core/nhshelf.h 提供推荐排序、主题选择、归档读取、解压和校验、ComicInfo、搜索、目录、续传判断、进度与书架合并。Windows App/Core 通过 P/Invoke 加载 DLL，Android 通过 Core/android JNI，Apple 通过 Swift 和 C 静态库，HarmonyOS 通过 Core/ohos N-API。各端管理文件权限、解码、UI、数据与网络。Apple 自行管理 ZIP 索引和排序，Windows 的 Native 图像模块独立构建。App/Mobile 和 WebBuild 提供 Windows 手机访问。

## 数据交换

v1 JSON 的 profile 为 guest 或 account-站点用户号。作品 site-编号，收藏和稍后阅读按作品，删除值为 null。进度按 media-媒体号-pages-页数区分，未知媒体号才使用 pages-页数。当前页允许回读，最远页取最近一次明确删除之后的最大值。reading 的 null 以 revision 为重置边界，同 revision 删除优先。可选 extensions.nhReadingV1 存 reset 和 peaks（按 revision 降序的 [revision, 最远页]，只保留未被较新页码覆盖的峰值），用于迟到删除及增量合并。旧 v1 无此字段时按记录自身 revision 解释，已被旧端丢弃的删除历史无法反推。仅合并同账号，保留事件扩展。示例见 [交换样本](../Core/samples/exchange/) 和 [Apple 样本](../iOS/Tests/AppleShelf-account-77-v1.json)。

Windows 命令行以新文件为目标。先合并再应用，保留上次完整包作为共同基线。不同接收端没有共同基线时重新完整交换。

    NHShelf.exe --export-shelf account-77 desktop snapshot.json - full.json
    NHShelf.exe --merge-shelf full.json incoming.json merged.json
    NHShelf.exe --delta-shelf full.json merged.json delta.json
    NHShelf.exe --apply-shelf account-77 snapshot.json merged.json copy.json

导出、合并或增量的目标后缀 .nhbackup 启用 NHSF1。进程变量 NHSHELF_RECOVERY_CODE 提供随机 32 字节密钥的标准 Base64，用后清除。详情见 [交换格式](specifications/exchange.md)。同步仅在可信局域网主动配对，范围以各端实际选项为准。

## 扩展

公共行为先核对现有调用语义，在 Core 增加批量计算与匿名样本，明确头文件的内存释放和兼容规则，再逐端接桥。平台独有操作留在原生模块。参阅 [构建](BUILD.md) 和 [Apple 接入](../iOS/Docs/BUILD.zh-CN.md)。
