namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    // Mutations and their UI continuations stay on the dispatcher. A download's
    // pause button owns only that task, never the lifetime of a confirmed heart click.
    readonly CancellationTokenSource favoriteLifetime = new();
    readonly Dictionary<int,bool> editing = [];
    TaskCompletionSource? editsDrained;
    CancellationTokenSource? syncPass;
    readonly Dictionary<int,bool> syncEdits = [];
    bool replacingAccount;
    Button? offerHeart;
    internal bool EditingFavorites => editing.Count > 0;
    internal bool EditingFavorite(int id) => editing.ContainsKey(id);
    internal bool DisplayFavorite(int id) => editing.TryGetValue(id,out var desired)?desired:IsSaved(id);

    internal string? FavoriteUnavailable => Settings.Offline ? "离线时无法修改官网收藏" :
        Disabled(Feature.Favorite) ? "已关闭「收藏与取消收藏」，可在设置的联网控制中开启。" : null;

    void UpdateFavorite(int id, bool add, Action<string>? onDetail,Core.Card? card=null)
    {
        if (EditingFavorite(id) || host?.CheckingFavorite(id) == true)
        {
            Note("正在确认这本作品的收藏状态。"); refreshDetail?.Invoke(); return;
        }
        if (FavoriteUnavailable is string reason)
        {
            Note(reason); host?.Notice(reason); refreshDetail?.Invoke(); return;
        }
        if (!add && !ConfirmRemoval(id)) { refreshDetail?.Invoke(); return; }
        _ = ChangeFavorite(id, add, onDetail,card:card);
    }

    internal async Task<Core.Favorite?> ChangeFavorite(int id, bool add, Action<string>? onDetail = null,
        bool fromReader = false, bool verifyExisting = false, bool fromMobileExplore = false,Core.Card? card=null)
    {
        string? reason = LocalBooks.Independent(id) ? "本机独立文件没有官网收藏编号。" : shutting ? "书架正在关闭。" : replacingAccount ? "正在验证新账号，请稍后再试。" :
            FavoriteUnavailable is string blocked ? blocked : key == "" ? "请先连接账号。" :
            EditingFavorite(id) ? "正在确认这本作品的收藏状态。" : null;
        if (reason != null)
        {
            if (fromReader) throw new UserError(reason);
            Note(reason); onDetail?.Invoke(reason); refreshDetail?.Invoke(); return null;
        }

        var ct = favoriteLifetime.Token;
        string account = key;
        var trail = Journey?.Current == id && (fromMobileExplore || view == ExploreView && (!fromReader || host?.PreviewingQueue == true))
            ? Journey : null;
        editsDrained ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        editing.Add(id,add);
        bool changed = false;
        try
        {
            host?.PaintFavorite(id);
            refreshManagement?.Invoke();
            refreshDetail?.Invoke();
            if (trail != null && offerHeart != null)
            {
                offerHeart.IsEnabled = false;
                if(host!=null)offerHeart.Content=add?"正在收藏…":"正在取消…";
            }
            Core.Favorite result;
            if (host != null) result = await host.ConfirmFavorite(id, add, ct, verifyExisting);
            else { await engine.Favorite(id, add, account, ct); result = new(add, null); }
            ct.ThrowIfCancellationRequested();
            if (account != key) throw new UserError("账号已切换，请重新核对收藏。");
            if(add&&card?.Id==id)ObserveCard(card);
            if (result.NumFavorites is int count) db.Item(id).Likes = count;
            CommitFavorite(id, add, trail, fromReader || onDetail != null);
            changed = true;
            host?.FavoritesChanged(id, result);
            if (!fromReader)
                Note(add && trail != null ? "已收藏到官网，已勾选「多推这类」" : add ? "已收藏" : "已取消收藏");
            return result;
        }
        catch (Exception error)
        {
            if (fromReader) throw;
            if (!shutting)
            {
                string text = error is Halt ? error.Message : UserError.Explain(error);
                onDetail?.Invoke(text); Note(text);
                if (away || InDrawer) host?.Notice(text);
            }
            return null;
        }
        finally
        {
            editing.Remove(id);
            if (!EditingFavorites)
            {
                editsDrained!.TrySetResult();
                editsDrained = null;
            }
            if (!shutting)
            {
                host?.PaintFavorite(id);
                refreshManagement?.Invoke();
                refreshDetail?.Invoke();
                if (!away && view == ExploreView && Journey?.Current == id)
                {
                    if (changed)
                    {
                        double y = scroll.VerticalOffset;
                        Render(); scroll.ScrollToVerticalOffset(y);
                    }
                    else if (offerHeart != null)
                    {
                        if(host!=null)offerHeart.Content=IsSaved(id)?"已收藏":"收藏到官网";
                        offerHeart.IsEnabled = key != "" && FavoriteUnavailable == null;
                    }
                }
                else if (changed && !away && view == 1) Results(false, true);
                if (changed) { Nav(); KickCache(); }
            }
        }
    }
}
