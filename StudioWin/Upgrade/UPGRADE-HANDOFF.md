# Windows 5.8 → 6.0 本地升级

基线 478ce36。只新增 StudioWin/Upgrade，SDK 自动包含源码。无启动扫描、无网站写操作。由用户在设置中主动选择导入。旧版需先正常退出。

## 主窗口接入

在 BackupRows 附近增加入口。沿用 RunBackup 的弹窗互斥及会话判断，关闭设置弹窗后再调用。先完成 UserStore 和 LocalLibrary 初始化，避免与阅读器、收藏同步、备份恢复、其他导入并行。

```csharp
var token = session.Token;
var source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "NHShelf", "shelf4.sqlite");
var result = await Shelf.Upgrade.UpgradeDialog.ShowAsync(Root, source, DataRoot, Owner, token);
if (result == null || token.IsCancellationRequested) return;
foreach (var tag in store.Read<NativeShelf.Core.Tag>(Owner, "artist")) authors[tag.Id] = tag;
if (Owner > 0)
    foreach (var saved in store.Read<SavedBook>(Owner, "favorite")) online.Restore(saved).Favorite = true;
history.Clear();
RestoreHistory();
foreach (var b in history) NotifyProgress(b);
RefreshLibrary();
Tip($"新增历史 {result.History}，书库 {result.Files}，收藏 {result.Favorites}，关注 {result.Artists}");
```

捕获取消、I/O、权限、格式和 SQLite 异常。将 result.Warnings 在本机展示，不上传本地路径。用户取消返回 null。预览只读，展示来源与目标、缺少的在线记录数及候选文件；文件默认不选。也可直接调用 UpgradeService.Preview 和 ImportAsync(plan, confirmedOwner, approvedPaths)。必须用当前会话创建的同一实例，确认目标身份和路径后才调用导入。

## 5.8 源码核对

- App/Program.cs、Bookshelf/Shelf.cs、Store.cs 明确正式目录及 shelf4.sqlite。只用 Core.Sqlite(readOnly:true) 和只读文件锁。遇到占用、WAL 或回滚日志停止，不调用会转换和保存的 Library.Load。
- settings 1 的 Visits 是浏览与阅读历史，History 是完成下载记录。Favorites、Labels 配合 books.value 中的 Manga。设置 3 的 Opened、Links 及旧版回退 524 对应 ReadingState.cs。设置 4 的 Artists 与 tracking_entries.kind=1 对应 TrackingStore.cs，分表记录优先。
- 旧版仅一套本地库，无可靠逐条账号 ID。由用户确认目标，访客不导入收藏，旧版切换账号待确认时也不导入收藏。只迁移当前本机收藏，网站同步后以网站为准。不读取密钥文件，不迁移账号、下载任务、缓存、分组、稍后阅读、系列报告或配置。
- 仅核验用户勾选的明确路径。复用 LocalBooks.Normalize、Reading.Archive 和 Rust 首页面读取，按记录检查长度与修改时间，不全包重算旧签名。不扫描旧 Folder。未记录的漫画使用现有书库文件夹导入。文件缺失或变化可跳过，原件不复制、不删除。已同时关联网站和本机的旧访问分别写入对应阅读版本，页数不符只保留浏览记录。
- 目标为 DataRoot 下 winui-v1.sqlite 的当前 owner，以及该身份 Library/books.sqlite3 和 progress。复用 478ce36 的表结构及阅读键。已有同键记录和进度文件优先保留。在线和本机历史独立计数。两库通过 ATTACH 在同一事务插入，进度文件仅 CreateNew，常规出错时撤回本次创建的文件。进程突然退出时文件和数据库无法保证跨介质原子性。用户主动移除后再次导入可重新补入。

## 定向检查

PowerShell 7 执行 `./StudioWin/Upgrade/Check.ps1 -CoreDll <可信的nhshelf_core.dll路径>`。临时目录内按实际结构合成旧库、目标库和归档，验证正常导入、拒绝越界、重复导入、身份隔离、旧版回退、锁定、异常回滚和源文件不变。未测试用户真实数据库或前台交互。
