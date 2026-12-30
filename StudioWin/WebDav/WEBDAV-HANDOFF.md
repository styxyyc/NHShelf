# WebDAV 手动加密备份接入

基线 c3eb2b8。SDK 自动编译 WebDavBackup.cs。使用既有 Shelf.Backup.AccountBackup，设置页需加入 using Shelf.WebDav。只在用户主动点击时操作。复用 BackupHost.RunShelfAction 的当前身份、弹窗互斥和收藏同步检查。每次打开设置会话创建实例，关闭或切换身份时取消令牌并释放。

~~~csharp
var token = session.Token;
var local = backup ??= new Shelf.Backup.AccountBackup(DataRoot, Owner, token);
using var dav = new WebDavBackup(new Uri(folderUrl, UriKind.Absolute), username, appPassword);

// 以下为不同按钮的调用，按用户所选动作执行。
await dav.CheckAsync(token);
RemoteBackup[] choices = await dav.ListAsync(token);

// 新建备份。先显示恢复码，用户确认已另行保存后再上传。
string code = Shelf.Backup.AccountBackup.NewRecoveryCode();
RemoteBackup created = await dav.UploadAsync(local, code, token);

// 用户从列表指定文件并输入该文件的恢复码。
var plan = await dav.DownloadPreviewAsync(selected.Name, local, enteredCode, token);
token.ThrowIfCancellationRequested();
if (await ReviewBackup(plan).ShowAsync() == ContentDialogResult.Primary)
    await ApplyBackup(plan, token);
~~~

- 仅登录账号使用。目录、用户名、应用密码和恢复码由调用方临时提供；不要传入站点 API Key。不要写入设置、命令行、日志或遥测。清空密码框、恢复码和 UI 引用。托管字符串在进程内无法保证即时擦除。不要向用户原样显示含服务器信息的底层异常。
- 要求已有的 HTTPS WebDAV 目录和 Basic 身份验证。目录 URL 不含用户信息、查询或片段。正式服务使用系统默认证书及主机名校验，关闭 Cookie 与所有自动重定向。遇 3xx 请改填最终目录。连接检查要求 Depth 0 PROPFIND 返回 DAV:collection；只验证可读性，不创建测试文件。
- Depth 1 列表只接受当前目录的直接子文件。名称允许字母、数字、空格、短横线、下划线、点和圆括号，最长 255 字符，扩展名 .nhbackup。目录响应上限 2 MiB，禁用 DTD。使用文件名重新生成同源地址，不向返回的 href 直接发送请求。
- 上传使用 UTC 时间与随机 GUID 生成新名称，PUT 携带 If-None-Match: *，只接受 201。服务器须遵守条件写入；412 时不覆盖、不重试。超时或异常响应后先刷新列表确认远端状态。未实现自动重试、覆盖、删除、建目录或后台同步。调用既有 Export 会更新当前账号的本地备份版本记录，即使后续上传失败。
- 下载仅接受 200，校验 NHSF1 头及 32 MiB 限额，交由现有 Preview 验证恢复码、认证标签与账号。只在独立随机临时目录周转密文，正常返回和异常退出路径清理本次临时文件；进程被强制终止时可能留下临时密文。服务不调用 Apply。调用方需处理取消、网络超时、HTTP 状态、密码错误、账户不符、无效 XML/JSON 与磁盘错误。
- 验证命令为 `./StudioWin/WebDav/CheckWebDav.ps1 -CoreDll <可信的nhshelf_core.dll路径>`。PowerShell 7 和 .NET 10，临时 SQLite、Kestrel 仅绑定 127.0.0.1 的两个随机 HTTPS 端口，测试客户端只在本进程设置临时根证书策略，不改系统信任库。脚本不使用用户 WebDAV 或网站账号。
