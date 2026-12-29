# 统一内核进度

分支 core-unification。Windows 和 Mac 初始 ABI 交接 31f9ed8，移动端桥接 7844818。构建与样本命令见 [CORE_HANDOFF.md](CORE_HANDOFF.md)。

| 功能 | 本地验证 | 尚未覆盖 |
| --- | --- | --- |
| CBZ 打开、排序、读页、释放 | Windows WPF 翻页和取消通过，移动端主机桥接读页通过 | Android、鸿蒙设备和 Apple |
| ComicInfo、封面、搜索、语言筛选 | Windows 独立预览读出元数据，覆盖指定封面和回退。JNI 与 N-API 返回原始标题 | 移动端筛选界面仍用原生实现 |
| 校验下载的 CBZ | Windows 独立命令已核对页数、逐页长度和 CRC，定位损坏页 | 未接管下载任务、恢复或图片尺寸检查 |

正式客户端的阅读器、目录和数据库未变。下一项从 App/Core/Catalog.cs 和 Android 的 Catalog.kt 提取实际重复的请求参数或响应字段，用脱敏输入对比。凭据、网络调用和任务调度仍由各端管理。
