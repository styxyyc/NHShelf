using NativeShelf.Mobile;
using Shelf.Reading;

namespace Shelf;

public sealed partial class Main
{
    MobileHost host;
    sealed class SyncBackend(Main shell,int owner,CancellationToken session):MobileBackend
    {
        readonly Microsoft.UI.Dispatching.DispatcherQueue dispatcher=shell.DispatcherQueue;
        internal override Task<object> Action(MobileCatalog catalog,MobileRequest request,CancellationToken ct){
            var completion=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            if(!dispatcher.TryEnqueue(()=>{
                try{
                    session.ThrowIfCancellationRequested();
                    ct.ThrowIfCancellationRequested();
                    if(shell.Owner!=owner)throw new UserError("账号已切换，请重新配对。");
                    if(request.Op=="state"){
                        completion.SetResult(new{version=1,remembered=catalog.TrustedId!=null,catalog.TrustedUntil,catalog.Permanent});
                        return;
                    }
                    if(request.Profile!=(owner==0?"guest":"account-"+owner))
                        throw new UserError("两端书架账号不一致。");
                    completion.SetResult(shell.SyncShelf(request.Items));
                }catch(Exception e){completion.SetException(e);}
            }))completion.SetCanceled();
            return completion.Task.WaitAsync(ct);
        }
    }
    async Task StartDevices(LanInterface adapter,int port,bool trust){
        if(host!=null)return;
        var owner=Owner;
        var token=session.Token;
        var next=new MobileHost(new SyncBackend(this,owner,token));
        var credentials=trust?new DesktopTrustedDevices(ProfileRoot,()=>next.Url,()=>owner.ToString()):null;
        host=next;
        try{
            await next.Start(adapter,port,credentials);
            token.ThrowIfCancellationRequested();
        }catch{
            if(host==next)await StopDevices();
            throw;
        }
    }
    async Task StopDevices(){
        var old=host;
        host=null;
        if(old!=null){
            old.Cancel();
            await old.DisposeAsync();
        }
    }

    // App/Bookshelf/LanShelf.cs semantics. Local edits never call the website.
    object SyncShelf(ShelfEdit[] edits){
        if(authenticating || editingFavorites || syncFavorites!=null || !membershipLoad.IsCompleted ||
            readingView!=null || dialogOpen)throw new UserError("书架正在更新或阅读中，请稍后重试。");
        var changes=new List<object>();
        bool dirty=false;
        foreach(var edit in edits){
            var book=all.FirstOrDefault(b=>b.Id==edit.Id && b.LocalPath==null);
            if(book==null)continue;
            var before=edit.Base;
            var next=edit.Value??before;
            bool same=book.Pages==edit.Total && book.Edition==$"web-{book.Id}-{edit.Edition}";
            int page=book.LastPage,high=book.Furthest;
            bool conflict=false;
            if(same && next.Page>0 && (next.Page!=before?.Page || next.Furthest!=before?.Furthest)){
                int far=RustCore.Progress(page,Math.Max(high,next.Furthest),before?.Page??0,next.Page,book.Pages);
                conflict=far==0 || (before!=null && page!=next.Page && high!=before.Furthest);
                if(!conflict && (page!=next.Page || high!=far)){
                    var file=ProgressPath(book.Edition);
                    var state=File.Exists(file)?JsonSerializer.Deserialize<Position>(File.ReadAllText(file)):
                        desktopPrefs.Reader??new Position();
                    state=state with{Page=next.Page,Furthest=far};
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllBytes(file+".tmp",JsonSerializer.SerializeToUtf8Bytes(state));
                    File.Move(file+".tmp",file,true);
                    RecordVisit(book,state);
                    page=state.Page;
                    high=far;
                    dirty=true;
                }
            }
            if(same && next.Favorite!=book.Favorite && (before?.Favorite==book.Favorite || before==null && next.Favorite)){
                if(next.Favorite)store.Put(Owner,"favorite",book.Id.ToString(),SavedBook.From(book));
                else store.Remove(Owner,"favorite",book.Id.ToString());
                SetFavorite(book,next.Favorite);
                membershipRevision++;
                dirty=true;
            }
            // Later is not part of the Windows 6 shelf. Echo the peer's flag without clearing it.
            var value=new ShelfPoint(same?page:next.Page,same?high:next.Furthest,same?book.Favorite:next.Favorite,next.Later);
            if(!same || value!=before || value!=next || conflict)changes.Add(new{id=book.Id,value,conflict,same});
        }
        if(dirty){
            if(current!=null)Details();
            else if(page=="历史")ShowList(Scroll.VerticalOffset);
        }
        return new{version=1,changes};
    }
}
