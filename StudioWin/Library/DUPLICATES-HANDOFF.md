# 当前书库的重复文件检查

基线 b6eb09c。只在用户主动点击后执行。扫描器接收当前身份的 LibraryEntry 快照，不访问账号库，不枚举目录，不写入索引，不移动或删除文件。SDK 默认编译 DuplicateScanner.cs。

## WinUI 调用

在主窗口加入 using Shelf.Library。下例使用现有 library 与 session。取消按钮调用 duplicateCheck?.Cancel()。切换身份或关闭窗口时已有的 session.Cancel() 同样生效。

```csharp
CancellationTokenSource duplicateCheck;

async Task<DuplicateReport> CheckCurrentLibraryAsync(IProgress<DuplicateProgress> progress)
{
    if (library == null || duplicateCheck != null) return null;
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
    duplicateCheck = stop;
    try
    {
        var snapshot = library.Search();
        var report = await DuplicateScanner.ScanAsync(snapshot, stop.Token, progress);
        stop.Token.ThrowIfCancellationRequested();
        return report;
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested) { return null; }
    finally { duplicateCheck = null; }
}
```

在 UI 线程构造 Progress<DuplicateProgress>。Candidates 是长度相同、需要哈希的文件数，Completed 包含读取失败的候选项。可传 null。结果为 null 时不展示；否则逐组展示 Groups 的 Length、Entries 中的路径和标题，单独展示 Issues。UniquePaths 为规范化后去重的路径数，HashedFiles 为完成 SHA-256 的文件数。

## 识别范围

- 使用 LocalBooks.Normalize 校验本机归档路径。按路径忽略大小写去重。缺失、空文件、重解析点和打不开的候选项单独报告。
- 只读取有等长候选的完整文件，逐个以只读句柄执行 SHA256.HashDataAsync。相同长度和摘要才会成组；名称、作者、站点编号及翻译标记不参与。不同压缩方式或元数据可能产生不同摘要。不会自动合并。
- 返回前再次检查匹配文件的长度和最后写入时间。报告是本次快照，无法防止同长度同时间戳的文件替换。硬链接的不同路径可能进入同一组，不可据此估算可释放空间。
- PowerShell 7 运行 `./StudioWin/Library/CheckDuplicates.ps1 -CoreDll <可信的nhshelf_core.dll路径>`。Rust DLL 仅用于现有书库导入合成 CBZ/ZIP。合成测试在独立临时目录内执行。
