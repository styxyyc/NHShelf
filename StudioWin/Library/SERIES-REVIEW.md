# 系列整理预览

基线 c3eb2b8。主窗口添加 using Shelf.Library，在用户主动检查当前书库时调用。使用已有的已验证 Rust DLL，无需改动 ABI。界面保留当前版本分组，不向网站请求信息。

~~~csharp
var token = session.Token;
var snapshot = library.Editions();
var report = await SeriesReview.ScanAsync(snapshot, token);
if (token.IsCancellationRequested) return;
foreach (var group in report.Series)
{
    var heading = $"{group.Name} · {group.Author}";
    var gap = group.Missing.Length == 0 ? "" : "缺卷提示 " + string.Join("、", group.Missing);
    foreach (var volume in group.Volumes)
    {
        // 每个数组对应一项已有版本组，组内首项仍是用户首选。
        foreach (var versions in volume.Editions)
        {
            var preferred = versions[0];
            // 显示卷号、preferred.Title、Language，并允许沿用原版本选择器。
        }
    }
}
~~~

调用方处理 OperationCanceledException，可用关联的 CancellationTokenSource 接入取消按钮。返回后若身份或书库改变，应放弃旧结果。只在用户点击已有条目时打开对应本机路径；缺卷序号只作提示，不创建占位作品，不触发查询或下载。

- ScanAsync 在后台按快照读取本机 CBZ/ZIP，核对路径、长度、修改时间生成的阅读键及页数。复用 nh_open、nh_count、nh_field、nh_close 读取 ComicInfo 的 Title、Series、Number、Writer。不解码图片，不枚举目录，不写库或修改文件。取消在各文件之间生效。
- 仅识别末尾明确卷标，如 第三卷、２巻、Vol. 03、Volume 3。支持正整数至 9999 和常用一至九十九的中文卷号。裸数字、单独的 ComicInfo.Number、章号、范围号和小数卷不作为卷次依据。只有明确语言能佐证的方括号语言后缀才从书库标题去除。
- 规范化后必须同系列名、同完整作者名，且至少有两个不同卷号。作者只有姓名，没有稳定作者 ID，不能消除完全同名的歧义。跨语言标题或译名不同可能漏报。原版本组若存在冲突或证据不足则整组跳过，绝不拆组。同卷多个条目保留为独立选项。
- Missing 仅列两个已知卷号之间的空档，不推测首卷或后续卷。Specials 单列番外、特别篇、合集等，Unresolved 统计未归类的版本组（含读取失败或只有单卷），Issues 提供文件级原因。提示基于当前可识别条目，不能证明其他卷不存在。
- PowerShell 7 定向验证命令为 `./StudioWin/Library/CheckSeriesReview.ps1 -CoreDll <已验证的nhshelf_core.dll路径>`。使用临时合成 CBZ、独立 SQLite 书库和真实 Rust DLL。
