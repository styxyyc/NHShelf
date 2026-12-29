# 统一内核进度

分支 core-unification。Windows 和 Mac 初始 ABI 交接 31f9ed8，移动端桥接 7844818。构建与样本命令见 [CORE_HANDOFF.md](CORE_HANDOFF.md)。

| 功能 | 本地验证 | 尚未覆盖 |
| --- | --- | --- |
| CBZ 打开、排序、读页、释放 | Windows WPF 翻页和取消通过，移动端主机桥接读页通过 | Android、鸿蒙设备和 Apple |
| ComicInfo、封面、搜索、语言筛选 | Windows 独立预览读出元数据，覆盖指定封面和回退。JNI 与 N-API 返回原始标题 | 移动端筛选界面仍用原生实现 |
| 校验下载的 CBZ | Windows 独立命令已核对页数、逐页长度和 CRC，定位损坏页 | 未接管下载任务、恢复或图片尺寸检查 |
| 在线目录与下载续传 | 正式 Windows 目录、缓存路径与 206 范围判断接入，7 项定向验证通过 | 移动端保留原生请求和调度 |

书架交换与局域网进度已完成 Windows 定向验证。--rust-shelf 通过 5 项；文件交换支持导出、增量、合并和应用至独立快照。设备端验证待办。正式 Windows 读页与导入已接入，--rust-reader 8 项及 --rust-import 2 项通过。移动桥接支持目录与交换。
