# WinUI 账号书架备份

基线 5580224，仅新增 StudioWin/Backup。SDK 默认编译两个 .cs 文件。无需修改项目文件。保留 5.8 App/Core/ShelfFiles.cs 的 NHSF1 布局、Base64 恢复码及版本命名，改为调用参数传码。生产代码不读写环境变量，不写明文中间文件。合并和协议校验直接调用已验证的 Rust 核心 nh_exchange。

## 主窗口接入

在 UseProfile 完成验证和 UserStore 初始化后，为 Owner > 0 的会话创建一个实例。传 DataRoot，不要传 ProfileRoot。仅在用户主动操作时使用文件选择器。推荐后台执行以下同步方法。

```csharp
var token = session.Token;
var service = new Shelf.Backup.AccountBackup(DataRoot, Owner, token);

// 导出。用户自行保存恢复码，禁止记录到日志、数据库、文件名或命令行。
var code = Shelf.Backup.AccountBackup.NewRecoveryCode();
int count = await Task.Run(() => service.Export(newFilePath, code), token);

// 恢复。使用用户输入的恢复码和所选 .nhbackup 路径。
var plan = await Task.Run(() => service.Preview(selectedPath, enteredCode), token);
// 显示 plan.Items 的 Kind、Id、Title、Page、Furthest 以及 plan.Skipped。
// 仅在同一会话用户确认后执行，先关闭阅读器并暂停收藏同步与其他书架写入。
await Task.Run(() => service.Apply(plan), token);
```

合并后刷新当前账号的本地收藏和历史视图，重新载入进度。不要调用网站收藏写接口。切换身份时取消旧 session，丢弃旧预览和恢复码。捕获取消、格式、认证、I/O 及预览过期异常，避免日志包含用户数据。文件已存在时导出失败，需选择新路径。恢复码丢失无法恢复。

## 范围和限制

- 只读取 winui-v1.sqlite 的 shelf 当前 owner 的 history、favorite 和 backup-v1。仅在线作品，不含本地路径、漫画文件、密钥、账号表、评论、投票或下载任务。用户主动导出会更新本地 backup-v1/exchange 版本记录，包含上次快照的进度和公开卡片信息。清除账号数据时应同步清除此记录。
- 采用 account-数字ID。按 site-ID、版本和字段合并，跳过删除、稍后阅读、未知项和不匹配版本。新增 winCardV1 扩展仅含标题、页数和缩略图相对路径，支持同一账号的空库恢复。没有卡片扩展的旧包只应用到本机已知作品。不恢复原阅读时间和完整标签。收藏仅在本机合并，后续官网同步仍以网站为准。
- Preview 只读。Apply 绑定实例及书架快照，SQLite 事务与 account-ID/progress 下的阅读位置同步更新，保留阅读偏好。常规异常回滚已替换文件，进程突然退出时文件与数据库不具备跨介质原子性。仅支持 NHSF1，最大 32 MiB。
- PowerShell 7 执行 `./StudioWin/Backup/Check.ps1 -CoreDll <可信的nhshelf_core.dll路径>`。临时工程只用合成身份及临时 SQLite，无 accounts 表。测试进程调用 5.8 原版命令做双向互通，仅该进程短暂设置随机测试恢复码。
