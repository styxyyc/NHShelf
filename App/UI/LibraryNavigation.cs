using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    internal Bookshelf.Shelf Desk => (Bookshelf.Shelf)Store;
    internal WindowState SavedWindowState => focus ? oldState : Desk.TrayController?.SavedState ?? WindowState;
    internal bool ReadingBusy => started && Route.Area == Area.Reader;
    internal bool PreviewingQueue => previewTab != null && previewTab == current;
    internal Route CurrentRoute => Route;
    internal int PageCount => tabs.Count;
    internal bool IsCompact => compact;
    internal bool IsStarted => started;
    internal Pictures Artwork => session.Pictures;
    BrowserTab? previewTab;
    BrowserTab? trailTab;
    bool refreshPending;
    internal void LibraryPage(int page)
    {
        if (page is < 0 or > 8) return;
        var target = new Route((Area)((int)Area.Advanced + page));
        if (Route.Area == target.Area) Desk.ShowPage(page);
        else Go(target);
    }
    internal void CopyIds(IEnumerable<int> ids) => Copy(string.Join(Environment.NewLine, ids));
    internal bool Confirm(string title, string text, string confirm) => Approve(title, text, confirm);
    internal void Notice(string message) => Note(message);
    internal void OpenFromQueue(Route route)
    {
        if (!PreviewingQueue) trailTab = current;
        if (previewTab != null && tabs.Contains(previewTab))
        {
            Snapshot();
            previewTab.View = new(route);
            previewTab.Back.Clear(); previewTab.Forward.Clear();
            current = previewTab;
        }
        else
        {
            if (tabs.Count >= 24) { Note("请先关闭一个打开的页面。"); return; }
            Snapshot(); previewTab = new(route);
            tabs.Add(previewTab); current = previewTab;
        }
        Start();
    }
    internal void ReturnToQueue()
    {
        if (trailTab != null && tabs.Contains(trailTab) && trailTab.View.Route.Area == Area.Explore)
        {
            SelectTab(trailTab);
            return;
        }
        // The original tab may have been closed or repurposed. Never replace its new page.
        previewTab = null; trailTab = null;
        var existing = tabs.FirstOrDefault(t => t.View.Route.Area == Area.Explore);
        if (existing != null) SelectTab(existing);
        else Go(new(Area.Explore));
    }
    internal void ShelfChanged()
    {
        if (refreshPending || disposed || !started) return;
        refreshPending = true;
        Dispatcher.InvokeAsync(() =>
        {
            refreshPending = false;
            if (disposed || !started) return;
            UpdateSelected(); UpdateCounts();
        }, DispatcherPriority.Background);
    }
    internal void SetTransfer(int id, string value)
    {
        if (disposed) return;
        TransferStatus.ToolTip = id>0 ? "#" + id + "  " + value : null;
        // Only a trailing page count or percentage denotes progress. A size
        // such as "7.0 / 42.0 MB" is not a fractional page count.
        TransferStatus.Text = id>0 ? Regex.Match(value, @"(?:\d+%|\d+\s*/\s*\d+)$").Value : "";
    }
    internal void ApplyShelfAppearance()
    {
        if (disposed) return;
        bool dark = Desk.IsDark;
        SetTheme(dark, Desk.Books.Appearance);
        var artwork = AppIcons.WindowFrame(dark);
        if (!ReferenceEquals(Icon, artwork))
        {
            Icon = artwork;
            BrandMark.Source = artwork;
            Desk.TrayController?.SetAppearance(dark);
            IconAppearanceChanged?.Invoke(dark);
        }
        // Dynamic resources are also used by template instances and popups.
        void Use(string key, string color) => Resources[key] = Paint(color).Clone();
        Use("Paper", Surface); Use("Ink", Ink); Use("Subtle", Muted); Use("Accent", Primary);
        Use("Side", "#F8F9FB"); Use("Field", Pale); Use("BorderColor", Line);
        Use("HoverBg", dark ? "#19BACDFF" : "#0E40485A");
        Use("PressBg", dark ? "#2DBACDFF" : "#1A151B28");
        ApplyDesignChrome();
        if (started) ArrangeNav(true);
    }
    internal void ReloadLibrary()
    {
        ResetMobileTrust();
        ClearViews();
        Api.Http.Offline = Pref.Offline;
        session.Pictures.DiskMB = Pref.DiskMB;
        session.Pictures.ReleaseDecoded();
        FavoritesChanged();
        DrawNav();
    }
    internal BitmapSource? PreviewImage(string path) => session.Pictures.Thumbnail(path);
    internal void AccountUpdated(string? value)
    {
        if(value!=Api.Key)ResetMobileTrust();
        Api.UseKey(value);
        ClearViews(); FavoritesChanged();
        if (started && !disposed) DrawNav();
    }
    internal async Task<Favorite> ConfirmFavorite(int id,bool value,CancellationToken ct,bool verifyExisting=false)
    {
        // An anonymous series result carries no account flags. Only a deliberate
        // heart click may look up the account state or submit a change.
        if(value&&verifyExisting)
        {
            var prior=await Api.Favorite(id,null,ct);
            ct.ThrowIfCancellationRequested();
            if(prior.Favorited){Api.InvalidateFavorites(id);return prior;}
        }
        return await Api.Favorite(id,value,ct);
    }
    internal void FavoriteEvidenceUpdated()
    {
        InvalidateSeries();
        if(started && Route.Area==Area.Series && refreshSeriesMarks!=null)Ready=refreshSeriesMarks();
        if(started && Route.Area==Area.Completion)Ready=LocalOverview();
    }
    internal Task<JsonElement> ReadFavorites(int page,CancellationToken ct,string query="",string order="favorited")
        =>Api.FavoritePage(page,query,order,ct);
    internal void FavoritesChanged(int id = 0, Favorite? state = null)
    {
        if (disposed) return;
        InvalidateSeries();
        // A confirmed write already invalidated the API cache. A sync has no such response.
        if (state == null) Api.InvalidateFavorites(id);
        foreach (var tab in tabs)
        foreach (var view in tab.Back.Concat(tab.Forward).Append(tab.View))
        {
            if (view.Route.Area == Area.Favorites && view != Here) view.Pages.Clear();
            if (view.Book is not { } book || (id != 0 && book.Id != id)) continue;
            bool? confirmed = state?.Favorited ?? (Desk.HasFavorite(book.Id) ? true : null);
            view.Book = book with { IsFavorited = confirmed, NumFavorites = state?.NumFavorites ?? book.NumFavorites };
        }
        if (started && Reader != null && (id == 0 || Route.Id == id)) Reader.UpdateHeart(Here.Book?.IsFavorited);
        if (started && Route.Area == Area.Detail && (id == 0 || Route.Id == id)) updateDetailFavorite?.Invoke(Here.Book?.IsFavorited, state?.NumFavorites);
        if (started && Route.Area==Area.Series && refreshSeriesMarks!=null) Ready=refreshSeriesMarks();
        if(started&&Route.Area==Area.Completion)Ready=LocalOverview();
        Desk.RefreshFavoriteProjection(id,state);
        PaintFavorite(id,state?.NumFavorites);
        ShelfChanged();
    }
    void OnClosing(object? sender, System.ComponentModel.CancelEventArgs args)
    {
        if (disposed) return;
        if (!Desk.CanClose()) { args.Cancel = true; return; }
        Snapshot(); SaveWorkspace();
        // Reader cancellation commits only pages whose image was actually decoded.
        StopHovers();trackingTimer.Stop(); trackingChanged = null;
        closing.Cancel(); navigation.Cancel();
        if(Mobile!=null){Mobile.Cancel();_=Mobile.DisposeAsync();}
        SavePreferences(); Desk.Close();
    }
}
