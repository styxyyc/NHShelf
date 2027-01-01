using NativeShelf.Mobile;
using System.Net.Http.Json;
using Microsoft.UI.Xaml;

namespace Shelf;

public sealed partial class Main
{
    async Task CheckDevices(){
        Directory.CreateDirectory(output);
        var trace=Path.Combine(output,"devices.txt");
        File.WriteAllText(trace,"");
        void Check(bool ok,string name){
            if(!ok)throw new InvalidOperationException(name);
            File.AppendAllText(trace,"PASS "+name+"\n");
        }
        try{
            store=new(checkRoot);
            UseProfile(new(12,"Test"),"synthetic-A");
            Check(host==null && page=="发现","default listener off");
            await Browse(new(),"发现",replace:true);
            Check(Failure.IsOpen && retryRequest!=null && results.Count==0,"request failure empty and retryable");
            NextNavigation();
            page="设备管理";
            ShowList();
            await Shot("devices-off",360);
            var book=online.Map(new(42,"Synthetic",Thumbnail:"galleries/71/thumb.jpg",NumPages:50));
            var adapter=LanInterface.Available().Single(a=>a.Address.Equals(IPAddress.Loopback));
            await StartDevices(adapter,0,true);
            int port=host.Port;
            using var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){BaseAddress=new Uri(host.Url),Timeout=TimeSpan.FromSeconds(6)};
            client.DefaultRequestHeaders.Add("X-NHShelf","mobile");
            client.DefaultRequestHeaders.Add("Origin",host.Url.TrimEnd('/'));
            async Task<HttpStatusCode> Post(string path,object body){
                using var response=await client.PostAsJsonAsync("api/"+path,body);
                return response.StatusCode;
            }
            object Sync(string profile,string edition,int p,int high,int from=0)=>new{
                op="shelfSync",profile,version=1,items=new[]{new{id=42,edition,total=50,
                @base=from==0?null:new ShelfPoint(from,from,false,false),value=new ShelfPoint(p,high,p>0,false)}}};
            const string ed="media-71-pages-50";
            var read=Sync("account-12",ed,0,0);
            Check(await Post("action",read)==HttpStatusCode.Unauthorized,"unpaired rejected");
            var pair=new{code=host.Pairing.Current.Digits,remember=true};
            Check(await Post("pair",pair)==HttpStatusCode.OK && host.Pairing.Devices.Single().Trusted,"pair and DPAPI trust");
            Check(await Post("pair",pair)==HttpStatusCode.Unauthorized,"one time ticket rotates");
            Check(await Post("action",Sync("account-13",ed,3,3))==HttpStatusCode.UnprocessableEntity && history.Count==0,"other account rejected");
            Check(await Post("action",Sync("account-12","pages-50",3,3))==HttpStatusCode.OK && history.Count==0 && !book.Favorite,"edition mismatch no write");
            Check(await Post("action",Sync("account-12",ed,7,12))==HttpStatusCode.OK && book.LastPage==7 && book.Furthest==12 && book.Favorite,"progress and local favorite");
            using(var reply=await client.PostAsJsonAsync("api/action",read)){
                var change=(await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("changes")[0];
                Check(change.GetProperty("same").GetBoolean() && change.GetProperty("value").GetProperty("page").GetInt32()==7,"Apple read returns matching position");
            }
            using(var reply=await client.PostAsJsonAsync("api/action",Sync("account-12",ed,5,5,2))){
                var change=(await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("changes")[0];
                Check(change.GetProperty("conflict").GetBoolean() && book.LastPage==7,"stale edit conflicts");
            }
            Check(await Post("action",new{op="download"})==HttpStatusCode.UnprocessableEntity,"unsupported commands denied");
            await StopDevices();
            await StartDevices(adapter,port,true);
            Check(await Post("action",read)==HttpStatusCode.OK,"trusted grant restored at same origin");
            host.Pairing.Revoke(host.Pairing.Devices.Single().Id);
            Check(await Post("action",read)==HttpStatusCode.Unauthorized,"revocation effective");
            Check(await Post("pair",new{code=host.Pairing.Current.Digits})==HttpStatusCode.OK,"temporary pairing");
            Check(await Post("logout",new{})==HttpStatusCode.OK && host.Pairing.Devices.Length==0,"remote logout");
            var old=host;
            UseProfile(new(13,"B"),"synthetic-B");
            Check(host==null && !old.Running && history.Count==0,"account change closes host");
            UseProfile(new(12,"A"),"synthetic-A");
            var saved=history.Single();
            Check(saved.Favorite && saved.LastPage==7 && saved.Furthest==12 && File.Exists(ProgressPath(saved.Edition)),"profile reload and reader progress");
            var source=Path.Combine(Directory.CreateDirectory(Path.Combine(checkRoot,"legacy")).FullName,"shelf4.sqlite");
            using(var oldDb=new Sqlite(source)){
                oldDb.Run("CREATE TABLE settings(id INTEGER PRIMARY KEY,value TEXT)");
                oldDb.Run("CREATE TABLE books(id INTEGER PRIMARY KEY,value TEXT)");
                oldDb.Run("INSERT INTO settings VALUES(1,?)",JsonSerializer.Serialize(new{
                    Visits=new[]{new{Id=66,Page=2,Total=8,Furthest=4,At=DateTime.UtcNow}},Favorites=new[]{66}}));
                oldDb.Run("INSERT INTO settings VALUES(4,?)",JsonSerializer.Serialize(new{
                    Artists=new Dictionary<int,object>{{5,new{Artist=new Tag(5,"artist","Sample artist")}}}}));
                oldDb.Run("INSERT INTO books VALUES(66,?)",JsonSerializer.Serialize(new{Id=66,Pages=8,Title="Synthetic upgrade",Cover="galleries/72/c.jpg"}));
            }
            var service=new Upgrade.UpgradeService(DataRoot,Owner,session.Token);
            var plan=service.Preview(source);
            Check(plan.History==1 && plan.Favorites==1 && plan.Artists==1 && history.Count==1,"legacy preview no writes");
            await service.ImportAsync(plan,Owner,[]);
            ReloadImportedShelf();
            var imported=history.Single(b=>b.Id==66);
            Check(imported.Favorite && imported.LastPage==2 && imported.Furthest==4 && authors.ContainsKey(5) && history.Contains(saved),"legacy merge refresh and existing history retained");
        }catch(Exception e){Environment.ExitCode=1;File.AppendAllText(trace,"FAIL "+e.GetType().Name+" "+(e is InvalidOperationException?e.Message:"")+"\n"+e.StackTrace);}
        finally{await StopDevices();session.Cancel();manager?.Dispose();ReleaseLibrary();if(store!=null){await store.Visits.FlushAsync();store.Dispose();}Application.Current.Exit();}
    }
}
