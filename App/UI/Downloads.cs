using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    void RequestPackage(Card card)
    {
        if (Store.Find(card.Id)?.File is { } file && File.Exists(file)) { Locate(file); return; }
        if(LocalBooks.Independent(card.Id)||Route.LocalCopy&&Route.Id==card.Id){Note("文件已移走，请从本机重新打开。");return;}
        if (Desk.InQueue(card.Id)) { LibraryPage(4); return; }
        if (Pref.Offline) { Note("当前为离线模式，可以先加入已选清单。"); return; }
        if (Desk.CannotDownload) { Note(Desk.DownloadHint); return; }
        if (!Api.Authorized && !Desk.PageOnly) { Go(new(Area.Settings)); Note("下载官网 CBZ 需要 API Key"); return; }
        bool waiting = Desk.QueueBusy;
        string tip = waiting ? "加入等待列表，在下载队列里安排任务。" : IsPreview ? "演示模式仅生成示例文件。" : Desk.PageOnly ? Desk.DownloadHint : "本次将使用一次官网整包下载请求。";
        if (!Approve("下载 CBZ", card.Title + "\n\n保存到 " + Pref.DownloadFolder + "\n\n" + tip, waiting ? "加入队列" : "开始下载")) return;
        Queue(card);
    }
    internal void Queue(Card card)
    {
        Desk.EnqueueSingle(card, true); UpdateSelected();
        if (Desk.InQueue(card.Id)) Note("已加入下载队列");
        else if (Store.Find(card.Id)?.File == null) Note("未能加入下载，请核对账号和联网设置。");
    }
    void Locate(string path) => FileLocation.Show(path,Note);
    void DownloadTools(DockPanel host, StackPanel tools, CancellationToken ct)
    {
        tools.Put(ActionButton("下载队列", () => LibraryPage(4), "download").Gap(right: 6));
        tools.Put(Tool("folder", "打开下载目录", () => { Directory.CreateDirectory(Pref.DownloadFolder); Locate(Pref.DownloadFolder); }).Gap(right: 8));
    }
}
