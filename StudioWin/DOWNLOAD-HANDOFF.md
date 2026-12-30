# 下载接入

Main.Enqueue 将单本、右键或批量请求交给 IDownloadSubmission.Submit。任务按站点编号去重。下载页的全部下载、暂停全部跨筛选和选区操作。

Accounts.UseProfile 先销毁旧调度器并取消会话，再绑定新 DownloadAccess 和 OnlineCatalog。访客使用开发目录根，各账号使用 account-<ID>，首次创建 Downloads6/queue.json 时将同目录上级 downloads.json 转为暂停的任务，不删除原文件。

逐页模式通过当前 Catalog 请求详情，并发获取媒体，保留校验过的分片。授权整包使用 Catalog.Download 取得临时地址，交给 PackageStream 处理传输中断和 If-Range。不会保存密钥或临时地址。整包中断恢复不等于跨进程保存整包分片。

完成事件提供 DownloadResult(Path, Metadata)。在下载页点击打开时直接使用正式阅读器。

LibraryHost.RegisterDownload 在当前身份调用 LocalLibrary.AddDownloadAsync。登记成功后持久化 Job.Indexed，重启只补登尚未登记的完成任务。移出索引不会删除文件。用户若在入库失败后清除下载记录，可通过书库手动添加文件。
