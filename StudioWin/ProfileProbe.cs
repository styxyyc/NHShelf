using Api=NativeShelf.Core;
using System.Net;
using Microsoft.UI.Xaml;

namespace Shelf;

public sealed partial class Main
{
    // No network adapter beneath this handler. Never uses the normal profile root.
    sealed class TestService : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            var path=req.RequestUri.AbsolutePath;
            if(path.StartsWith("/galleries/901/") && Environment.GetCommandLineArgs().Any(a=>a is "--overview" or "--detail-pages"))
                return OverviewResponse(path,ct);
            var key=req.Headers.Authorization?.Parameter;
            var status=key=="expired-test"?HttpStatusCode.Unauthorized:HttpStatusCode.OK;
            object payload=new {};
            if(path.EndsWith("/galleries/902") && Environment.GetCommandLineArgs().Contains("--detail-pages")){
                const string image="galleries/902/1.png";
                payload=new Api.Book(902,new("海岸","","海岸"),new(image),new(image),[new(7,"artist","北川")],1,120,[new(1,image,240,340,image)]);
            }
            else if(path.EndsWith("/user"))payload=new Api.Account(key=="first-test-secret"?12:13,"Test");
            else if(path.EndsWith("/favorites"))payload=new Api.Listing([new Api.Card(55,"A",Thumbnail:"galleries/55/t.jpg",NumPages:20)],1,1);
            else if(path.Contains("/66/favorite"))status=HttpStatusCode.BadRequest;
            else if(path.EndsWith("/favorite"))payload=new Api.Favorite(req.Method==HttpMethod.Post,12);
            else status=HttpStatusCode.NotFound;
            return Task.FromResult(new HttpResponseMessage(status){Content=new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload,Api.Codec.Json))});
        }
    }
    async Task VerifyProfiles()
    {
        Directory.CreateDirectory(output);
        var trace=Path.Combine(output,"profile.txt");
        File.WriteAllText(trace,"");
        void Check(bool passed,string test){
            if(!passed)throw new InvalidOperationException(test);
            File.AppendAllText(trace,test+" OK\n");
        }
        try{
            store=new(checkRoot);
            await Authenticate("first-test-secret");
            Check(Owner==12 && store.Active==12,"verified account");
            var first=await Favorites(new(Api.Area.Favorites),session.Token);
            var b=first.Items.Single();
            Check(b.Favorite,"website list");
            await ChangeFavorites([b],false);
            Check(!b.Favorite,"confirmed delete");
            var bad=online.Map(new(66,"B",Thumbnail:"galleries/66/t.jpg",NumPages:20));
            await ChangeFavorites([b,bad],true);
            Check(b.Favorite && !bad.Favorite,"partial confirmation and rollback");
            RecordVisit(b,new(3,16));
            await Browse(new(Api.Area.Favorites,"A"),"收藏","A");
            await Task.Delay(360);
            Check(page=="收藏" && results.Count==1 && query=="A","favorite search");
            SyncCollection(null,null);
            for(int i=0;i<30 && syncFavorites!=null;i++)await Task.Delay(50);
            Check(query=="" && feed.Items.Count==1,"full favorites");
            StartSelect(null,null);
            SelectLoaded(null,null);
            await Shot("favorite-tools-test",240);
            Clear();
            var label=new Api.Tag(34,"artist","A");
            ToggleAuthor(label);
            Check(authors.ContainsKey(34),"follow by artist id");
            Move("关注作者");
            await Shot("authors-test",400);
            Check(page=="关注作者" && Authors.TryGetElement(0)!=null,"following list");
            Vote(bad,-1);
            var ranked=await online.Rank([b,bad],null,history,votes.Values);
            Check(ranked.Contains(b) && !ranked.Contains(bad),"rust rank with history favorites and negative feedback");
            await Authenticate("second-test-secret");
            Check(Owner==13 && history.Count==0 && authors.Count==0 && !all.Any(x=>x.Favorite),"account isolation");
            await store.Visits.FlushAsync();store.Dispose();
            store=new(checkRoot);
            Check(store.Active==13 && store.Accounts.Count==2 && store.Key(12)=="first-test-secret","DPAPI reopen");
            await Authenticate(store.Key(12),12);
            b=history.Single();
            Check(b.LastPage==3 && b.Furthest==16 && authors.ContainsKey(34) && b.Favorite,"restored profile");
            ToggleAuthor(label);
            Check(!authors.ContainsKey(34) && votes[66].Value==-1,"unfollow and restored vote");
            Check(b.Edition!=new Book{Id=b.Id,Pages=b.Pages,FileName="galleries/88/t.jpg"}.Edition,"edition isolation");
            Directory.CreateDirectory(Path.Combine(ProfileRoot,"progress"));
            File.WriteAllText(ProgressPath(b.Edition),"{}");
            Move("历史");
            await Task.Delay(400);
            Check(results.Contains(b) && b.Caption.Contains("16"),"history list");
            await DeleteVisit(b);
            Check(store.Read<SavedBook>(Owner,"history").Count==0 && b.LastPage==0 && !File.Exists(ProgressPath(b.Edition)),"delete and reset");
            try{await Authenticate("expired-test");}catch(Api.UserError e) when(e.Kind==Api.ErrorKind.Auth){}
            Check(Owner==12 && store.Active==12,"expired credentials rejected");
            store.Forget(Owner);
            UseProfile(null,null);
            Check(Owner==0 && store.Active==0 && store.Accounts.Count==1,"logout");
        }catch(Exception ex){File.AppendAllText(trace,ex.GetType().Name+" "+ex.Message+" "+ex.StackTrace);}
        finally{if(store!=null){await store.Visits.FlushAsync();store.Dispose();}Application.Current.Exit();}
    }
}
