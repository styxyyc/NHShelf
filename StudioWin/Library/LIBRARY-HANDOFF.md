# 本地书库接入

基线 94daaaf。StudioWin 默认包含此目录源码，无需改项目文件。使用现有 NativeShelf.Core.Sqlite、LocalBooks 和 Shelf.Reading.Archive。每个 ProfileRoot 下单独建立 Library/books.sqlite3。索引不复制漫画，不保存凭据。

在 UseProfile 确定身份后创建实例。下载队列、书库和 session.Token 使用同一会话的局部引用，避免回调读到下一账号。切换时先取消并解除回调，等在途操作结束后 Dispose。关闭时同样释放。

```csharp
var library = new Shelf.Library.LocalLibrary(ProfileRoot);
var token = session.Token;
var report = await library.ImportAsync(selectedPaths, token); // 文件或目录选择器返回的绝对路径
var rows = library.Search(query); // 空字符串列出全部
await OpenArchive(rows[0].Path); // 用户打开选中行时调用
library.Remove(rows[0].Path); // 用户移出选中行时调用
```

下载完成回调内调用 `await library.AddDownloadAsync(result.Path, result.Metadata, token)`。捕获索引错误并提示，保留下载成功状态。后台线程通过 DispatcherQueue 刷新当前账号视图。按规范化路径忽略大小写去重，同一作品不同副本分列。不要在每次启动时重放所有已完成记录，否则会恢复用户主动移出的作品。

- 只导入选中目录的直接子文件，跳过子目录和目录内的重解析点。支持本机 CBZ 和图片 ZIP。ImportResult.Issues 列出失败路径，成功项逐条提交，取消不回滚已提交项。
- 导入检查 Rust 归档索引和第一页读取，不逐页解码。下载端仍负责全包校验。手动导入默认以文件名为标题，下载元数据补充标题、作者、站点编号。LocalKey 与阅读器进度一致。SiteId 为 0 表示无站点关联，不用于线上查询。
- Search 只查询索引，支持标题、文件名、作者和编号。文件在外部移动后需重导入并移出旧记录。Remove 不删除源文件及阅读进度。
- 测试使用 PowerShell 7 运行 `./StudioWin/Library/Check.ps1 -CoreDll <本机可信的nhshelf_core.dll路径>`，临时目录内生成合成文件和测试数据库。
