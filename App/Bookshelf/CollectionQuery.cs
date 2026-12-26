using NativeShelf.UI;
using static NativeShelf.UI.Elements;
using E = NativeShelf.UI.Elements;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    // Compose the library filters once per search. The discarded 4.5 path
    // allocated a set and split all the filter strings for every book.
    internal static int[] FilterBooks(Manga[] source, string query, SelectionRule filter, int language, int state, int sort,
        HashSet<int>? group, HashSet<int> fresh, HashSet<int> files, HashSet<int> queue, HashSet<int> picked,
        Dictionary<int, int> progress, HashSet<int>? indexed, CancellationToken ct)
    {
        static string[] Split(string terms) => terms.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[] positive = Split(filter.Include), negative = Split(filter.Exclude);
        string[] search = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.TrimStart('#')).Where(s => s.Length > 0).ToArray();
        bool Keep(Manga m)
        {
            ct.ThrowIfCancellationRequested();
            int id = m.Id;
            if (group != null && !group.Contains(id) || filter.Fresh && !fresh.Contains(id) ||
                indexed != null && !indexed.Contains(id) || m.Pages < filter.Min || filter.Max > 0 && m.Pages > filter.Max) return false;
            if (state switch
                {
                    1 => files.Contains(id) || queue.Contains(id), 2 => !files.Contains(id),
                    3 => !queue.Contains(id), 4 => !picked.Contains(id), _ => false
                }) return false;
            if (language > 0)
            {
                var langs = m.Tags.GetValueOrDefault("language", []);
                var codes=PublicationLanguage.Codes(langs);
                if(codes.Length==0)codes=PublicationLanguage.Codes(m.TagIds.Select(PublicationLanguage.Known));
                if (language == 4 ? codes.Length != 0 : !codes.Contains(Discovery.Languages[language], StringComparer.OrdinalIgnoreCase)) return false;
            }
            if (filter.Reading > 0)
            {
                int last = progress.GetValueOrDefault(id);
                if ((last <= 0 ? 1 : m.Pages > 0 && last >= m.Pages ? 3 : 2) != filter.Reading) return false;
            }
            if (filter.Artist.Length > 0 && !m.Tag("artist").Contains(filter.Artist, StringComparison.OrdinalIgnoreCase)) return false;
            bool Tagged(string name)
            {
                foreach (var values in m.Tags.Values)
                    if (values.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
                return false;
            }
            foreach (var name in positive) if (!Tagged(name)) return false;
            foreach (var name in negative) if (Tagged(name)) return false;
            foreach (var term in search)
            {
                if (m.Title.Contains(term, StringComparison.OrdinalIgnoreCase) || m.JP.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    id.ToString().Contains(term, StringComparison.Ordinal)) continue;
                bool hit = false;
                foreach (var values in m.Tags.Values)
                {
                    foreach (var s in values)
                        if (s.Contains(term, StringComparison.OrdinalIgnoreCase)) { hit = true; break; }
                    if (hit) break;
                }
                if (!hit) return false;
            }
            return true;
        }
        IEnumerable<Manga> result = source.Where(Keep);
        result = sort switch
        {
            1 => result.OrderByDescending(m => m.Date), 2 => result.OrderByDescending(m => m.Likes),
            3 => result.OrderBy(m => m.Pages), 4 => result.OrderByDescending(m => m.Pages), 5 => result.OrderBy(m => m.Name()), 6=>result.OrderBy(m=>m.Date),
            _ => result
        };
        return result.Select(m => m.Id).ToArray();
    }

    sealed partial class CollectionView
    {
        CancellationTokenSource? computing;
        void More(Button button)
        {
            var commands = new List<(string Name, Action Action, bool Selected)>
            {
                (Paged ? "切换为连续浏览" : "每页 12 本", () =>
                {
                    var index = Paged ? Math.Max(0, owner.page - 1) * 12 : Tiles!.FirstVisible;
                    library.ReaderState.Paged = !Paged;
                    owner.page = 1 + index / 12; owner.offsets[section] = 0; owner.SaveSettings(); owner.Render();
                }, false),
                (section==1?"刷新收藏    F5":"重新读取本地记录    F5", owner.RefreshPage, false)
            };
            if (section == 1)
            {
                commands.Add(("管理分组", () => owner.GroupsPane(0), false));
                commands.Add(("随机查看一本", () => { if (!pending && Ids.Length != 0) owner.OpenPreview(owner.matched[Random.Shared.Next(owner.matched.Count)]); }, false));
                if (!owner.Syncing)
                {
                    if(owner.key!="")
                        commands.Add(("完整核对官网收藏",()=>owner.Synchronize(true),false));
                    if(owner.Paused)commands.Add(("从第一页重新检查",()=>owner.StartFavorites(owner.key,false,allPages:true),false));
                    if (library.CursorState == null && library.Favorites.Count > 0)
                        commands.Add(("补全作者与标签", () => _ = owner.Run(Work.Labels,async token =>
                        {
                            await owner.engine.Tags(library, library.Favorites.ToArray(), (n, t) => owner.Note($"标签  ·  {n} / {t}"), token);
                            return "作者和标签已更新。";
                        }), false));
                }
            }
            if (section != 5 && section != 3)
                commands.Add(("选中全部筛选结果", () => Select(owner.matched, true), false));
            if (section != 5) commands.Add(("批量导入", () => { if (section != 3) owner.Go(3); owner.Import(); }, false));
            if (!IsList)
            {
                foreach (var size in new[] { (150, "小封面"), (180, "标准封面"), (230, "大封面") })
                {
                    commands.Add((size.Item2, () =>
                    {
                        library.CardWidth = size.Item1; owner.RememberListPosition();
                        owner.SaveChanges(); owner.Render();
                    }, library.CardWidth == size.Item1));
                }
            }
            Menu(button, commands);
        }
        bool Interacting => Mouse.LeftButton == MouseButtonState.Pressed && (viewer.IsMouseOver || viewer.IsMouseCaptureWithin);
        public void Request(bool live)
        {
            if (lifetime.IsCancellationRequested) return;
            if (live || Interacting || filtered)
            {
                if (!debounce.IsEnabled) debounce.Start();
            }
            else Refresh(passive:true);
        }
        void Reset()
        {
            owner.page = 1; owner.offsets[section] = 0;
            viewer.ScrollToTop(); Refresh();
        }
        void FilterNow()
        {
            debounce.Stop();
            if (lifetime.IsCancellationRequested) return;
            if (filtered){filtered=false;Refresh();}
            else Request(false);
        }
        async void Refresh(bool restore = false, bool passive = false)
        {
            if (lifetime.IsCancellationRequested) return;
            computing?.Cancel(); computing?.Dispose();
            computing = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            var ct = computing.Token;
            int current = ++revision;
            if (!passive) Pending(true);
            try
            {
                IEnumerable<int> source = section switch
                {
                    1 => owner.VisibleFavorites(), 3 => library.Pick, 5 => owner.files.Keys, 7 => library.Visits.Select(v => v.Id), _ => []
                };
                string text = owner.query.Trim();
                int language = owner.localLang, state = owner.filter, sort = owner.sort;
                if(section==1 && owner.ShowingOfficialResults && owner.projection is {Page:>0} response)
                {
                    if(response.Term!=""&&text==response.Term)text="";
                    if(owner.UsesRemoteOrder)sort=0;
                }
                var rule = section == 1 ? owner.rule : new SelectionRule();
                var group = rule.Group.Length == 0 ? null : library.Groups.GetValueOrDefault(rule.Group)?.ToHashSet() ?? [];
                var fresh = rule.Fresh ? library.Fresh.ToHashSet() : [];
                var localIds = state is 1 or 2 ? owner.files.Keys.ToHashSet() : [];
                var queued = state is 1 or 3 ? library.Queue.ToHashSet() : [];
                var picks = library.Pick.ToHashSet();
                var progress = new Dictionary<int, int>();
                if (rule.Reading > 0) foreach (var visit in library.Visits) progress.TryAdd(visit.Id, visit.Page);
                // Snapshot order on the dispatcher. Metadata refresh replaces each
                // tag dictionary instead of mutating its members on the worker.
                var rows = source.Select(library.Item).ToArray();
                bool allowIndex = text.Length >= 3 && !owner.Busy && owner.dirtyBooks.Count == 0 && section != 5;
                int[] Run()
                {
                    HashSet<int>? indexed = null;
                    if (allowIndex)
                    {
                        try { indexed = library.SearchIndex(owner.home, text); }
                        catch (IOException) { /* Search can still use the in-memory terms. */ }
                    }
                    return FilterBooks(rows, text, rule, language, state, sort, group, fresh, localIds, queued, picks, progress, indexed, ct);
                }
                int[] result = rows.Length > 750 || text.Length != 0 ? await Task.Run(Run, ct) : Run();
                if (ct.IsCancellationRequested || current != revision) return;
                if (passive && Interacting) { Request(true); return; }
                Pending(false);
                priorPicks = picks;
                owner.matched = result.ToList();
                int count = Math.Max(1, (result.Length + 11) / 12);
                bool jumpRequested=section==1 && owner.requestedOffset>0 &&
                    (result.Length>owner.requestedOffset || result.Length>0 && !owner.Syncing&&!owner.FavoritePagesPending&&!owner.QueryingFavorites);
                if(jumpRequested){owner.page=1+owner.requestedOffset/12;owner.requestedOffset=0;}
                int targetIndex=!populated&&target>0?Array.IndexOf(result,target):-1;
                if(targetIndex>=0)owner.page=1+targetIndex/12;
                owner.page = Math.Clamp(owner.page, 1, count);
                var previousIds = Ids;
                Ids = Paged ? result.Skip((owner.page - 1) * 12).Take(12).ToArray() : result;
                owner.visible = Ids.ToList();
                int top = Tiles!.FirstVisible;
                if (passive && !Paged && top>0 && top<previousIds.Length)
                {
                    int newTop=Array.IndexOf(Ids,previousIds[top]);
                    if (newTop>=0 && newTop!=top)
                        viewer.ScrollToVerticalOffset(Math.Max(0,viewer.VerticalOffset + Tiles.RowTop(newTop)-Tiles.RowTop(top)));
                }
                var visible = Tiles.Realized.Keys.Where(i => i < Ids.Length && (i >= previousIds.Length || previousIds[i] != Ids[i])).ToList();
                if (!populated || visible.Count > 20) Tiles.Refresh(Ids.Length);
                else { Tiles.InvalidateItems(visible); Tiles.Resize(Ids.Length); }
                total.Text = $"{result.Length:N0} 本" + (result.Length != rows.Length ? $"  /  共 {rows.Length:N0} 本" : "");
                total.ToolTip = total.Text;
                if (section != 1) status.Text = section switch
                {
                    3 => "只将当前筛选结果加入队列，其余勾选会保留",
                    5 => library.ReaderState.Opened.Count==0?library.Folder:"打开的文件保留在原位置 · Ctrl+O 继续添加",
                    _ => "按浏览时间排列，已读作品可直接续读"
                };
                if (section==1 && !owner.Syncing)status.Text=owner.CollectionStatus;
                pages.Text = "/  " + count;
                previous.IsEnabled = owner.page > 1; next.IsEnabled = owner.page < count;
                if (!passive || !jump.IsKeyboardFocusWithin) jump.Text = owner.page.ToString();
                batch.Visible(Paged && count > 1);
                end.Visible(Ids.Length > 0);
                UpdateAction();
                bool empty = result.Length == 0;
                blank.Visible(empty); viewer.Visible(!empty);
                if (empty)
                {
                    string label = rows.Length != 0 ? "没有匹配的作品" : section switch
                    {
                        1 when owner.Syncing||owner.QueryingFavorites => "正在读取收藏…",
                        1 when owner.ShowingOfficialResults&&owner.submitted!="" => "官网没有匹配的收藏",
                        1 when owner.key.Length==0 => "连接官网账号",
                        1 when owner.Paused => "收藏更新已暂停",
                        1 => "尚无收藏记录", 3 => "还没有选中的作品", 5 => "书架里还没有本地文件", _ => "还没有浏览记录"
                    };
                    var box = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                    box.Put(Icon(section == 5 ? "books" : section == 1 ? "heart" : "book", Quiet, 33));
                    box.Put(Label(label, 17, E.Ink, true).Gap(0, 12, 0, 17)).TextAlignment = TextAlignment.Center;
                    if (rows.Length != 0)
                        box.Put(ActionButton("清除筛选", () => owner.ApplyRule(new()), main: true));
                    else if (section==1 && !owner.Syncing && !owner.QueryingFavorites)
                    {
                        if(owner.key.Length==0 || owner.keyUnreadable)
                            box.Put(ActionButton("打开设置",()=>window.Go(new(Area.Settings)),"gear",true));
                        else if(owner.submitted.Length>0)
                            box.Put(ActionButton("返回全部收藏",input.Clear,"back",true));
                        else if(owner.Paused)box.Put(ActionButton("继续更新",owner.RefreshPage,"reload",true));
                        else box.Put(ActionButton("浏览最新作品",()=>window.Go(new()),"book",true));
                    }
                    else if (section == 5) box.Put(ActionButton("选择下载目录", () => owner.Go(6), "folder", true));
                    else if (section != 1) box.Put(ActionButton("浏览最新作品", () => window.Go(new()), "book", true));
                    blank.Content = box;
                }
                if (restore && !populated || jumpRequested)
                {
                    _ = viewer.Dispatcher.InvokeAsync(() =>
                    {
                        if (ct.IsCancellationRequested) return;
                        var y = owner.offsets[section];
                        if (y <= 0 && !Paged && owner.page > 1) y = Tiles.RowTop((owner.page - 1) * 12);
                        if(targetIndex>=0)
                        {
                            int index=Paged?targetIndex%12:targetIndex;
                            y=Math.Max(0,Tiles.RowTop(index)-Math.Max(0,viewer.ViewportHeight-Tiles.RowHeight)/2);
                        }
                        viewer.ScrollToVerticalOffset(y);
                    }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                }
                populated = true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested || current != revision) return;
                Pending(false);
                total.Text = "未能完成筛选";
                owner.Note(UserError.Explain(ex));
            }
        }
        void Page(int number)
        {
            owner.page = Math.Clamp(number, 1, Math.Max(1, (owner.matched.Count + 11) / 12));
            viewer.ScrollToTop(); Refresh();
        }
        void SelectScreen(bool add)
        {
            var ids = Paged ? Ids : Tiles!.OnScreen().Where(i => i < Ids.Length).Select(i => Ids[i]);
            Select(ids, add);
        }
        void Select(IEnumerable<int> source, bool add)
        {
            if (pending || lifetime.IsCancellationRequested) return;
            var ids = source.Where(owner.Free).ToHashSet();
            if (add)
            {
                ids.ExceptWith(library.Pick);
                library.Pick.AddRange(owner.matched.Where(ids.Contains));
            }
            else library.Pick.RemoveAll(ids.Contains);
            owner.Changed();
        }
        void UpdateAction()
        {
            if (section == 5) return;
            int n = section == 3 ? owner.matched.Count : library.Pick.Count;
            batchAction.Content = Label((section == 3 ? "加入队列" : "查看已选") + $"  {n}", 13, White, true);
            batchAction.IsEnabled = n > 0;
        }
        public void SelectionChanged()
        {
            if (lifetime.IsCancellationRequested) return;
            if (section == 3 || owner.filter == 4) { Refresh(); return; }
            var selected = library.Pick.ToHashSet();
            Tiles!.InvalidateItems(Tiles.Realized.Keys.Where(i => i < Ids.Length && priorPicks.Contains(Ids[i]) != selected.Contains(Ids[i])).ToArray());
            priorPicks = selected;
            UpdateAction();
        }
        public void AvailabilityChanged(int id)
        {
            if (lifetime.IsCancellationRequested || Tiles == null) return;
            if (section==3 || owner.filter!=0) { Request(false); return; }
            Tiles.InvalidateItems(Tiles.Realized.Keys.Where(i=>i<Ids.Length && Ids[i]==id).ToArray());
            UpdateAction();
        }
        void InstallRangeSelection(Tiles tiles)
        {
            Point? start = null; bool dragging = false;
            tiles.PreviewMouseLeftButtonDown += (_, e) =>
            {
                start = null;
                if (Keyboard.Modifiers != ModifierKeys.None || pending) return;
                if (e.OriginalSource is System.Windows.Documents.TextElement || PageSelection.Selectable(e.OriginalSource as DependencyObject))return;
                for (var source=e.OriginalSource as DependencyObject;source is Visual && source!=tiles;source=VisualTreeHelper.GetParent(source))
                    if (source is ButtonBase button && button.Tag!=RangeSurface) return;
                start = e.GetPosition(tiles);
            };
            tiles.MouseLeave += (_, _) => { if (!tiles.IsMouseCaptureWithin) start=null; };
            tiles.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) { start=null; return; }
                if (start == null) return;
                var p = e.GetPosition(tiles);
                if (!dragging && (p - start.Value).Length < 10) return;
                if (!dragging && !(dragging=tiles.CaptureMouse())) { start=null; return; }
                var area = new Rect(start.Value, p);
                foreach (var tile in tiles.Realized.Values)
                    tile.Opacity = area.IntersectsWith(new Rect(tile.TranslatePoint(new(), tiles), tile.RenderSize)) ? .55 : 1;
            };
            tiles.PreviewMouseLeftButtonUp += (_, e) =>
            {
                start = null;
                if (!dragging) return;
                e.Handled = true;
                var selection = tiles.Realized.Where(p => p.Key < Ids.Length && p.Value.Opacity < 1).Select(p => Ids[p.Key]).ToArray();
                dragging = false; tiles.ReleaseMouseCapture(); Select(selection, true);
            };
            tiles.LostMouseCapture += (_, e) =>
            {
                if (e.OriginalSource != tiles) return;
                dragging = false; start = null;
                foreach (var tile in tiles.Realized.Values) tile.Opacity = 1;
            };
        }
    }
}
