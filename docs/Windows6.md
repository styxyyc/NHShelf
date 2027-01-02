# NHShelf Windows 6.1.3

仅供成年人使用。Windows x64，系统版本至少 10.0.19041，推荐 Windows 11。安装程序未签名。安装前请备份书库和漫画原文件，单独保存恢复码。

[下载 Windows 6.1.3](https://github.com/styxyyc/NHShelf/releases/tag/v6.1.3) · 安装前对照同页 SHA256SUMS.txt 核对文件。

## 相比 6.1.2 的变化

- 浏览列表改进连续滚轮输入、快速反向和回到顶部时的定位。
- 卡片操作按钮按需显示，长作者名单单行省略，悬停可查看完整名单。修复部分预取封面进入视口后仍为空白的问题。
- 调整阅读器和详情预览的资源释放与转场中断处理。

## 6.1.2 的变化

- 点击相似作品时，封面从原卡片展开。点击内页预览可直接打开所选页，返回时优先缩回当前页的可见预览。可在设置中减少动态效果。
- 安装与卸载向导更新图标和配色。安装时可选开始菜单快捷方式，完成页可定位快捷方式，再右键固定到开始屏幕。

## 开始使用

- 安装版运行 Setup.exe。免安装版先完整解压到新文件夹，再启动 NHShelf.exe。不要单独复制 EXE。
- 在发现页浏览热门和最新内容。点封面看详情，点作者或标签继续查找。点“以此探索”可用这部作品作为推荐起点。
- 账户入口使用网站 API Key。只在自己的设备上输入，不要将密钥、备份或恢复码发给其他人。
- 单本点击下载即可入队。在列表点“选择”后可以批量下载，也可用 Ctrl 或 Shift 选择。Esc 退出选择。
- 下载页的“全部下载”和“暂停全部”作用于整个队列，无须先选作品。整包暂停或重启后可能需要重新获取地址，逐页任务可复用已完成页面。
- 下载完成后在书库打开作品。也可以导入本地 CBZ 和图片 ZIP。移出书库保留原文件。
- 阅读时单击中央或按 H 显示工具栏，M 切换模式，Ctrl 加滚轮缩放，F11 切换全屏。Esc 逐层返回。

## 智能书架与版本

在书库中筛选作品，将常用条件保存为智能书架。不同版本分别保留阅读进度。自动关联无法确认作品编号或版本时，会保留本地记录。

## 数据与恢复

登录后可在设置中使用 [WebDAV 手动同步](../StudioWin/WebDav/MANUAL-SYNC.md)。先预览再确认，恢复码请单独保存。同步不包括漫画文件。

在设置中按账号导出加密书架备份。恢复前请核对账号和预览。恢复只合并本机书架，不会代替你向网站写入收藏。缺少元数据的旧备份只能恢复本机可识别的作品。备份不替代漫画文件，请保留原件。

## 从 6.0.0 或 6.1.0 升级

先从托盘退出旧版，再运行安装程序并沿用原安装目录。免安装版请解压至新目录。书库自动关联会优先检查缓存，编号或版本不明确时保留本地记录。

## 从 5.8 升级

先退出旧程序，在设置中预览旧书库，核对当前身份并确认导入。旧库无法逐条识别账号。访客不导入收藏，登录后网站同步以官网为准。只处理确认选中的漫画文件。旧版账号密钥、未完成任务、缓存、分组和设置不会自动迁移，请先在旧版完成需要的下载。导入保留旧库。

## English

Exit 6.0.0 or 6.1.0 from the tray before upgrading. Reuse the installation folder or extract the portable ZIP into a new folder.

Extract the entire archive before starting NHShelf.exe. Use Select for batch downloads or Ctrl/Shift to select titles. Download all and Pause all act on the whole queue. In Settings, preview the old library and confirm the destination account before importing. Keep a separate backup of your original files and recovery code. Credentials and pending tasks are not imported.

## 日本語

6.0.0 または 6.1.0 を通知領域から終了し、同じインストール先に更新してください。ポータブル版は新しいフォルダーに展開してください。

ZIP はすべて展開し、NHShelf.exe を起動してください。複数選択には Ctrl / Shift が使えます。一括ダウンロードと一時停止はキュー全体に適用されます。旧版からの移行時は、設定画面で対象アカウントと内容を確認してください。認証情報と未完了のタスクは移行されません。原本と復旧コードは別に保管してください。

## 设备同步

在设置的设备管理中手动开启。配对和同步使用未加密 HTTP，仅限可信私人局域网。关闭应用或切换账号后停止共享。
