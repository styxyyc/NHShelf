# 下载接入边界

- 主会话维护 StudioWin/Downloads.cs 中的 DownloadRequest、IDownloadSubmission，及 Accounts.cs、DownloadAccess.cs、OnlineCatalog.cs 和身份切换。下载会话维护任务管理、调度、暂停继续、重试、输出及下载页，勿复制账号或传输实现。
- Main.xaml.cs 的 Download、Context 及 Tiles.cs 的 QuickDownload 均走 Main.Enqueue。下载会话实现 IDownloadSubmission.Pending 及 Submit(IReadOnlyList<DownloadRequest>)。传入站点 ID、标题、缩略图路径、页数和 AutoStart。以账号 ID 与站点 ID 判重，接收成功后按 AutoStart 开始。接收失败需抛出 IOException，不要假报入队。
- 在 Accounts.cs 的 UseProfile 装配点，由主会话将当前 downloadAccess 传入任务服务。DownloadAccess.Owner 为验证过的账号 ID，访客为 0。任务保留提交时的实例。切换账号时旧实例的会话令牌被取消。切勿在旧任务里重新查找当前账号。
- 等待额度参考 access.Wait，实际传输调用 await access.Transfer(job.Id, outputStream, (written,total) => Report(written,total), cancellationToken)。服务通过已有 Catalog.Download 请求临时地址和 Transport.StreamFile 写入调用方提供的流，复用全局限流。调用方关闭流并管理临时文件。未登录抛 UserError(Auth)。不要自行读取密钥或保存临时 URL。
- 过渡期 DownloadInbox 使用 %LOCALAPPDATA%/NHShelf.WinUI 下的 downloads.json 保存访客意图，各账号使用 account-<ID>/downloads.json。接管前核对账号，不自动将访客请求归到登录账号。只有确认引擎持久化成功后才能清理对应意图。
