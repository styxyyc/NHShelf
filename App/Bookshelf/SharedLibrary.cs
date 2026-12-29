using NativeShelf.UI;
using CoreCard = NativeShelf.Core.Card;

namespace NativeShelf.Bookshelf;

// The native reader reads and writes the exact 4.5 library that backs the
// manager. There is no second copy of the queue, account or reading journal.
internal partial class Shelf : ILibrary
{
    readonly bool demonstration;
    readonly ReviewSource? demoSource;
    readonly RateGate rates;
    internal RateGate Rates => rates;
    ResponseCache? responses;
    ResponseCache Cache => responses ??= new ResponseCache(Path.Combine(home, "reader-cache"));
    Shell? host;
    bool away, isDisposed;
    TextBox? searchBox;
    IReadOnlyDictionary<int, Entry> archives = new Dictionary<int, Entry>();
    internal Library Books => db;
    internal bool Paused => db.CursorState != null;
    internal bool IsDark => dark;
    internal int FileCount => files.Count;
    internal int PendingCount => db.Queue.Count;
    internal int SelectedCount => db.Pick.Count;
    internal int FavoriteCount => !AwaitingAccount && db.CursorState == null && liveIds == null ? db.Favorites.Count : FavoriteOrder().Count();
    internal bool InQueue(int id) => db.Queue.Contains(id);
    internal bool IsSelected(int id) => db.Pick.Contains(id);
    internal bool HasFavorite(int id) => IsSaved(id);
    internal bool Liked(int id)=>Picks.Votes.GetValueOrDefault(id)?.Value==1;
    internal bool InDrawer => shade.Visibility == Visibility.Visible;
    internal void CloseDrawer() => ClosePane();
    internal bool QueueLoading => exploring != null;
    internal bool ActivePreview => view == ExploreView && !away;
    internal int Offered => Journey?.Current ?? 0;
    internal int SourceId => Picks.Source;
    internal int ViewId => view;
    internal bool ShowCover => db.Covers;
    internal bool CurrentIsFavorite => IsSaved(Offered);
    internal string Status => activity.Text;
    internal void Synchronize(bool full = false)
    {
        if (Syncing) return;
        if (key.Length == 0) { Sync(); return; }
        if (Paused && !full) ResumeFavorites(); else StartFavorites(key, false, allPages: full,live:host!=null&&CanReadFavorites);
    }
    internal void PromptSync() => Sync();
    internal void BatchImport() => Import();
    internal void OpenPreview(int id) {if(LocalBooks.Independent(id))OpenOnline(id);else ShowBook(db.Item(id));}
    internal void ExploreFrom(int id) { if(!LocalBooks.Independent(id))Similar(id); }
    internal void Begin()
    {
        if (Settings.Offline) return;
        KickCache();
        if (!testing) AutoStart();
    }
    internal void Attach(Shell window)
    {
        host = window;
        away = true;
        foreach (var type in new[] { typeof(Button), typeof(TextBox), typeof(ScrollBar), typeof(ToolTip), typeof(Slider) })
            pageSlot.Resources[type] = window.FindResource(type);
        engine.SharedArtwork = window.Artwork;
        RestoreWindow();
        host.Activated += (_, _) =>
        {
            if(!away && view==1 && !InDrawer && !EditingFavorites && DateTimeOffset.UtcNow-checkedFavorites>TimeSpan.FromMinutes(1))
                OpenFavorites();
            if (!away && view == ExploreView && Picks.Mode == Feed.Daily && Picks.Trails.TryGetValue(Feed.Daily, out var t)
                && t.Date != Today && !InDrawer && exploring == null && IsLoaded) Render();
        };
        if (keyUnreadable) host.Notice("本机密钥无法解密，请在设置中重新连接。");
    }
    internal void LeavePage()
    {
        if (away) return;
        RememberListPosition();
        away = true;
        refreshManagement = null;
        DetachNativePage();
        StopExplore(); StopOfferCovers(); paint.Cancel(); ClosePane();
    }
    internal void OpenOnline(int id = 0, bool reader = false)
    {
        if (host == null) return;
        if (id == 0) { host.Go(new()); return; }
        var route = new Route(reader ? Area.Reader : Area.Detail, Id: id,
            Page: reader ? Math.Max(1, LastRead(id)) : 1, LocalCopy: files.ContainsKey(id));
        if (ActivePreview) host.OpenFromQueue(route);
        else host.Go(route);
    }
    void KeySettings()
    {
        if (demonstration) { Note("离线演示使用示例账号。"); return; }
        Open("https://nhentai.net/user/settings#apikeys");
    }
    internal bool HandleKey(KeyEventArgs e)
    {
        if (away) return false;
        if (e.Key==Key.Escape && queueSurface?.CancelDrag()==true) return e.Handled=true;
        if (ExploreKeys(e)) return true;
        if (InDrawer)
        {
            if (e.Key == Key.Escape) { ClosePane(); e.Handled = true; }
            return true;
        }
        if (e.Key == Key.F5) { if (view != 6) RefreshPage(); return e.Handled = true; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F && searchBox?.IsVisible == true)
        { searchBox.Focus(); searchBox.SelectAll(); return e.Handled = true; }
        return false;
    }
    internal bool CanClose()
    {
        if (!BeforeClosing()) return false;
        db.LastView = view; db.LastPage = page;
        db.WasWeb = away;
        return true;
    }
    // A closed window can still have continuations waiting in the dispatcher.
    // Stop all writers before releasing the process-wide library mutex.
    internal void Close()
    {
        if (shutting) return;
        shutting = true;
        if (host != null) Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemTheme;
        TrayController?.Dispose();
        DetachNativePage();
        StopExplore(); StopOfferCovers(); visitTimer.Stop(); cacheStop?.Cancel();
        paint.Cancel(); detail.Cancel(); StopAll(); favoriteLifetime.Cancel();
        if (demoSource != null) db.ReaderState.DemoFavorites = demoSource.SnapshotFavorites();
        db.Save(home); dirtyBooks.Clear();
    }
    public void Dispose()
    {
        if (isDisposed) return;
        Close(); favoriteLifetime.Dispose(); isDisposed = true; responses?.Dispose(); http.Dispose();
    }

    internal void SyncOptions()
    {
        db.ReaderState ??= new();
        var p = Settings;
        rates.Network.Disabled=p.DisabledNetwork;
        p.Compact = db.Compact;
        p.RestoreTabs = db.RestoreTabs;
        p.AutoLoad = db.AutoNext;
        p.Mode = (ReadingMode)Math.Clamp(db.ReaderMode, 0, 2);
        p.RightToLeft = db.RightFirst;
        p.DownloadFolder = db.Folder;
        p.DiskMB = Math.Clamp(p.DiskMB, 128, 8192);
        if (!p.RestoreTabs) p.OpenTabs.Clear();
    }

    public string Root => home;
    public Preferences Settings => db.ReaderState.Options;
    public void SaveSettings()
    {
        if (shutting) return;
        var p = Settings;
        rates.Network.Disabled=p.DisabledNetwork;
        db.Compact = p.Compact;
        db.RestoreTabs = p.RestoreTabs;
        db.AutoNext = p.AutoLoad;
        db.ReaderMode = (int)p.Mode;
        db.RightFirst = p.RightToLeft;
        if (!p.RestoreTabs) { db.Windows.Clear(); p.OpenTabs.Clear(); }
        if (db.Folder != p.DownloadFolder)
        {
            if (FolderInUse) { p.DownloadFolder = db.Folder; throw new UserError("任务进行中，暂时无法切换目录。"); }
            db.Folder = p.DownloadFolder; Scan();
        }
        if (p.Offline) { cacheStop?.Cancel(); StopOfferCovers(); StopExplore(); }
        db.SaveReader(home);
        // Flush the compatibility fields without a full-library rewrite on every page turn.
        visitTimer.Stop(); visitTimer.Start();
    }

    internal void IndexArchives()
    {
        var snapshot = new Dictionary<int, Entry>();
        foreach (var (id, file) in files)
            snapshot[id] = new(ToCard(db.Item(id)), File: file);
        Volatile.Write(ref archives, snapshot);
    }
    static CoreCard ToCard(Manga m) => new(m.Id, m.Name(), m.JP, m.Cover, m.Pages, m.Likes, m.TagIds);
    internal CoreCard CardFor(int id) => ToCard(db.Item(id));

    public Entry? Find(int id)
    {
        // Package decoding runs on a worker. Hand it a stable, immutable file index.
        if (!Dispatcher.CheckAccess()) return Volatile.Read(ref archives).GetValueOrDefault(id);
        if (!db.Items.TryGetValue(id, out var m)) return null;
        var visit = db.Visits.FirstOrDefault(v => v.Id == id);
        string? file = files.GetValueOrDefault(id);
        return new(ToCard(m), visit?.Page ?? 0, visit == null ? 0 : new DateTimeOffset(visit.At).ToUnixTimeMilliseconds(),
            db.ReaderState.Later.GetValueOrDefault(id), file, file == null ? 0 : db.History.FirstOrDefault(h => h.Id == id)?.Time.ToUnixTimeMilliseconds() ?? 1);
    }

    void Observe(CoreCard card)
    {
        if (card.Id < 1) return;
        dirtyBooks.Add(card.Id);
        var m = db.Item(card.Id);
        if (!string.IsNullOrWhiteSpace(card.EnglishTitle)) m.Title = card.EnglishTitle;
        if (!string.IsNullOrWhiteSpace(card.JapaneseTitle)) m.JP = card.JapaneseTitle;
        if (MediaAddress.ValidPath(card.Thumbnail) && m.Cover.Length == 0) m.Cover = card.Thumbnail.TrimStart('/');
        if (card.NumPages > 0) m.Pages = card.NumPages;
        if (card.NumFavorites > 0) m.Likes = card.NumFavorites;
        if (card.TagIds is { Length: > 0 } && m.TagIds.Length == 0) m.TagIds = card.TagIds;
    }
    internal void ObserveBook(Book book, bool local, bool detailPage)
    {
        if (!local)
        {
            Observe(book.Summary);
            var m = db.Item(book.Id);
            if (book.UploadDate > 0) m.Date = book.UploadDate;
            if (book.NumFavorites > 0) m.HasVoteCount = true;
            if (!string.IsNullOrWhiteSpace(book.Title.Pretty)) m.Pretty = book.Title.Pretty;
            if (book.Tags.Length > 0)
            {
                m.Tags = book.Tags.GroupBy(tag => tag.Type).ToDictionary(g => g.Key, g => g.Select(t => t.Name).ToArray());
                m.TagIds = book.Tags.Select(t => t.Id).ToArray();
                foreach (var tag in book.Tags) db.Labels[tag.Id] = new(tag.Type, tag.Name);
            }
            if (book.Pages.All(p => MediaAddress.ValidPath(p.Thumbnail)))
                m.Thumbs = book.Pages.Select(p => p.Thumbnail.TrimStart('/')).ToArray();
            if (book.IsFavorited == true)
            {
                Picks.KeepDisplayed(book.Id);
                Picks.Collected.Add(book.Id);
                if(key!=""&&!keyUnreadable&&!Settings.Offline&&!IsSaved(book.Id)&&observedFavorites.Add(book.Id))
                    host?.FavoriteEvidenceUpdated();
            }
        }
        else if (db.Item(book.Id).Pages != book.NumPages)
        { db.Item(book.Id).Pages = book.NumPages; IndexArchives(); }
        if (detailPage) RecordVisit(book.Id, 0, book.NumPages, book.Summary.Title, "");
        if (dirtyBooks.Count!=0&&!visitTimer.IsEnabled) visitTimer.Start();
    }
    public void Visit(CoreCard card, int page)
    {
        Observe(card);
        RecordVisit(card.Id, Math.Clamp(page, 1, Math.Max(1, card.NumPages)), card.NumPages, card.Title, "");
    }
    public void Mark(CoreCard card, bool saved)
    {
        if (saved) { Observe(card); db.ReaderState.Later[card.Id] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
        else db.ReaderState.Later.Remove(card.Id);
        SaveChanges(); Nav();
    }
    public void Downloaded(CoreCard card, string file)
    {
        Observe(card);
        files[card.Id] = file; IndexArchives();
        db.Queue.Remove(card.Id); db.Pick.Remove(card.Id);
        Save(); Nav();
    }
    internal void Rescan() { Scan(); Nav(); }
    public Listing Local(Route route)
    {
        IEnumerable<int> ids = route.Area switch
        {
            Area.History => db.Visits.Where(v => v.Page > 0).Select(v => v.Id),
            Area.Saved => db.ReaderState.Later.OrderByDescending(p => p.Value).Select(p => p.Key),
            Area.Downloads => db.History.Select(h => h.Id).Where(files.ContainsKey).Union(files.Keys.OrderDescending()),
            _ => throw new UserError("未知的书架目录。")
        };
        var books = ids.Distinct().Select(db.Item).Where(m => route.Query.Length == 0 || m.Match(route.Query) ||
            (Core.RustCore.Available && Core.RustCore.nh_search(string.Join("\n", m.Title, m.JP,
                string.Join("\n", m.Tags.Values.SelectMany(x => x))), route.Query, false))).ToArray();
        return new(books.Skip((int)Math.Min(int.MaxValue, (route.Page - 1L) * 48)).Take(48).Select(ToCard).ToArray(),
            (books.Length + 47) / 48, books.Length);
    }
    public IReadOnlyList<string> Recent() => db.ReaderState.Searches;
    public void Remember(string term)
    {
        if (string.IsNullOrWhiteSpace(term)) return;
        var recent = db.ReaderState.Searches;
        recent.Remove(term.Trim()); recent.Insert(0, term.Trim());
        if (recent.Count > 12) recent.RemoveRange(12, recent.Count - 12);
        db.SaveReader(home);
    }
    public void ForgetHistory()
    {
        db.ReaderState.Searches.Clear(); db.Visits.Clear(); fromReader = 0;
        Picks.Source = 0; Picks.Trails.Remove(Feed.Similar); Picks.Previous.Remove(Feed.Similar); Save(); Nav();
    }
    public void SetKey(string? value)
    {
        if (demonstration || AccountInUse) throw new UserError("当前无法更改账号。");
        if (value == null) { ForgetKey(); return; }
        var normalized = Core.Catalog.NormalizeKey(value);
        bool changed = key != normalized;
        var status = RememberKey(normalized);
        if (key != normalized || keyUnreadable) throw new UserError(status);
        if (changed) { db.CursorState = null; db.NeedFullFavorites=true;db.PendingNewAccount=true; Save(); }
    }
    public string? ReadKey() => key == "" ? null : key;
    void AccountUpdated()
    {
        ResetFavoriteFeed();
        if (host == null) return;
        host.AccountUpdated(ReadKey());
        Cache.ClearAccount();
    }
    public CacheItem? Load(string scope, string path) => Cache.Load(scope, path);
    public void Save(string scope, string path, byte[] body) { if (!shutting) Cache.Save(scope, path, body); }
    public void Invalidate(string scope, string prefix) => Cache.Invalidate(scope, prefix);
    public void ClearCache() => Cache.Clear();
    void InvalidateFavorites() => host?.FavoritesChanged();

    internal void ToggleSelection(CoreCard card)
    {
        if (!Free(card.Id)) return;
        Observe(card); db.Retired.Remove(card.Id); Toggle(card.Id);
    }
    internal int EnqueueSelection()
    {
        int added = db.Enqueue(db.Pick.ToArray(), files);
        Save(); Nav(); return added;
    }
    internal void EnqueueSingle(CoreCard card, bool startNow)
    {
        if (!Free(card.Id)) return;
        Observe(card); db.Retired.Remove(card.Id);
        if (startNow && !QueueBusy && (key.Length > 0 || PageOnly) && !Settings.Offline)
            DownloadBooks(card.Id, PageOnly ? "" : key);
        else
        {
            db.Enqueue([card.Id], files); Save(); Nav();
        }
    }
}
