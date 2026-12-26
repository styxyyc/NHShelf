#nullable disable
namespace NativeShelf.Bookshelf;

using System.IO.Compression;
using System.Net.Http.Headers;
class PackageUnavailable(string reason):Exception(reason);
partial class Engine{
 static bool PackageHost(Uri u)=>u!=null&&u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo==""&&(u.Host=="nhentai.net"||u.Host.EndsWith(".nhentai.net",StringComparison.OrdinalIgnoreCase));
 public static DateTimeOffset Slot(List<DateTimeOffset> history,DateTimeOffset now){
  history.RemoveAll(t=>t<=now.AddSeconds(-301));
  return history.Count<7?now:history.Order().ElementAt(history.Count-7).AddSeconds(301);
 }
 void PackageStatus(HttpResponseMessage r){
  int code=(int)r.StatusCode;
  if(code==429){
   RecordLimit(r.Headers.RetryAfter,TimeSpan.FromMinutes(5));
   throw new PackageUnavailable("官网整包限流");
  }
  if(code is 401 or 403)throw new Halt($"官网整包 HTTP {code}，请核对密钥和账号权限");
  if(code!=200)throw new PackageUnavailable("整包 HTTP "+code);
 }
 public async Task<string> Package(Library db,int id,string apiKey,Action commit,Action<string> update,CancellationToken ct){
  if(!Regex.IsMatch(apiKey,@"^[!-~]+$"))throw new Halt("官网整包下载需要 API Key");
  var old=Existing(db.Folder,id);if(old!=null)return old;
  var m=db.Item(id);
  string folder=Path.Combine(db.Folder,".nh-cache",id.ToString());Directory.CreateDirectory(folder);
  string temp=Path.Combine(folder,"official-"+Guid.NewGuid().ToString("N")+".part");
  using var use=NetworkScope.Enter(Feature.Package);
  await gate.WaitAsync(ct);
  var meter=new PackageMeter(TransferMilliseconds);Transfers.Enqueue(meter);while(Transfers.Count>8)Transfers.Dequeue();
  string outcome="未完成";
  try{
   await Delay429(ct);
   await Wait(Slot(db.Grants,DateTimeOffset.UtcNow),"官网整包请求间隔",ct);
   await RequestSlot(next,ct);
   meter.Grant();update("正在申请官网 CBZ");
   using var ask=new HttpRequestMessage(HttpMethod.Post,$"https://nhentai.net/api/v2/galleries/{id}/download?format=cbz");
   ask.Headers.Authorization=new AuthenticationHeaderValue("Key",apiKey);
   ask.Headers.UserAgent.ParseAdd("NHShelf/5.4.3 (Windows x64 desktop reader)");
   db.Grants.Add(DateTimeOffset.UtcNow);commit();
   using var answer=await http.SendAsync(ask,ct);
   meter.Granted();PackageStatus(answer);
   var json=JsonSerializer.Deserialize<JsonElement>(await answer.Content.ReadAsByteArrayAsync(ct));
   if(json.ValueKind!=JsonValueKind.Object||!json.TryGetProperty("url",out var field)||field.ValueKind!=JsonValueKind.String||
      !Uri.TryCreate(field.GetString(),UriKind.Absolute,out var url)||!PackageHost(url))
    throw new PackageUnavailable("官网整包地址无效");
   long? expiry=null;
   if(json.TryGetProperty("expires_at",out var time)&&time.ValueKind==JsonValueKind.Number&&time.TryGetInt64(out long limit))expiry=limit;
   await ReceivePackage(url,expiry,temp,meter,update,ct);
   meter.Verify();
   update("正在校验整包与页数");
   int count=await Task.Run(()=>VerifyArchive(temp,m.Pages,ct),ct);
   var target=QueueFiles.Available(Filename(db,id,m.Name()),id);
   ct.ThrowIfCancellationRequested();File.Move(temp,target);m.Pages=count;outcome="整包校验通过";return target;
  }catch(PackageUnavailable failure){outcome=failure.Message;throw;}
  catch(Halt){outcome="请求受限或没有权限";throw;}
  catch(Exception ex)when(!ct.IsCancellationRequested&&ex is InvalidDataException or JsonException){
   outcome="整包响应或文件校验失败";throw new PackageUnavailable(outcome);
  }catch(Exception ex)when(!ct.IsCancellationRequested&&ex is HttpRequestException or OperationCanceledException){
   outcome="整包连接失败或响应超时";throw new PackageUnavailable(outcome);
  }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){
   outcome="本地文件读写失败";throw;
  }finally{
   meter.Finish(ct.IsCancellationRequested?"已停止":outcome);
   next=DateTimeOffset.UtcNow.AddSeconds(Gap);gate.Release();
   try{File.Delete(temp);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
  }
 }
}
internal partial class Shelf{
 Feature protocol;
 internal bool PageOnly=>Disabled(Feature.Package)&&!Disabled(Feature.Pages);
 internal bool CannotDownload=>Disabled(Feature.Download)||(Disabled(Feature.Package)&&Disabled(Feature.Pages));
 internal string DownloadHint=>Disabled(Feature.Download)?"已关闭「文件下载」，可在设置的联网控制中开启。":
  CannotDownload?"请在联网控制中开启官网整包下载或逐页续传。":PageOnly?"只使用逐页续传，不申请官网整包":
  Disabled(Feature.Pages)?"仅申请官网整包，失败后不会逐页续传":"优先申请官网整包，不可用时逐页续传";
 void AskForPack(int? id){
  if(OfflineTask(Feature.Download))return;
  if(QueueBusy){Note("请先暂停当前下载或停止补全资料");return;}
  if(CannotDownload){Note(DownloadHint);host?.Notice(DownloadHint);return;}
  if(PageOnly){DownloadBooks(id,"");return;}
  if(key!=""){DownloadBooks(id,key);return;}
  Pane("官网整包下载");
  Txt(drawer,"输入 nhentai API Key。整包地址由官网签发，密钥仅发送到官网接口。请求前加密保存。",14,muted);
  var input=Add(drawer,new PasswordBox{Padding=new Thickness(10),Margin=new Thickness(0,18,0,8)});
  var error=Txt(drawer,"",13,"#A03346");
  Btn(drawerActions,"查看官网密钥",KeySettings);
  if(id==null&&!Disabled(Feature.Pages))Btn(drawerActions,"本次只用逐页续传",()=>DownloadBooks(null,""));
  Btn(drawerActions,"官网整包下载",()=>{
   if(!StoreInput(input,error,out var api))return;
   DownloadBooks(id,api);
  },true);
 }
 bool retryFailed;
 void DownloadBooks(int? single,string api,bool fromMobile=false){
  if(QueueBusy||shutting||OfflineTask(Feature.Download))return;
  if(OfflineTask(api==""?Feature.Pages:Feature.Package))return;
  if(replacingAccount&&api!=""){Note("正在核对新账号，请验证完成后再开始整包下载。");return;}
  var batch=db.Queue.Where(id=>!retryFailed||db.Errors.ContainsKey(id)).ToHashSet();retryFailed=false;
  if(single.HasValue)batch=[single.Value];else runningBatch=batch;
  db.ResumeMode=single.HasValue?api==""?"one-pagewise":"single":api==""?"pages":"batch";db.ResumeId=single??0;Save();
  var watch=Stopwatch.StartNew();
  bool inline=single.HasValue&&(away||fromMobile);
  if(single.HasValue){if(!fromMobile)ClosePane();if(!db.Queue.Contains(single.Value))db.Queue.Insert(0,single.Value);db.Pick.Remove(single.Value);Save();if(!inline)Go(4);}
  _=RunPackage();
  async Task RunPackage(){
  await Run(Work.Download,async ct=>{
   Directory.CreateDirectory(db.Folder);
   var prepared=await PrepareQueueNames(batch,ct);
   db.FreezeNames=true;
   try{return await Transfer(ct,prepared);}
   finally{db.FreezeNames=false;}
  });
  protocol=Feature.None;runningBatch=null;eta="";if(!shutting){db.ResumeMode="";Save();Nav();}
  if(!testing&&db.Alerts&&!shutting)TrayController?.Alert(activity.Text);
  if(inline&&away)host?.Notice(files.ContainsKey(single.Value)?"已保存到本地书架":"下载已暂停或失败，请查看下载队列。");
  }
  async Task<string> Transfer(CancellationToken ct,Dictionary<int,JsonElement> prepared){
   int done=0,official=0,failed=0;
   while(db.Queue.FirstOrDefault(batch.Contains) is int id&&id>0){
    batch.Remove(id);
    ct.ThrowIfCancellationRequested();active=id;db.Errors.Remove(id);progress="正在准备";if(view==4)Render();
    try{
     string file=Engine.Existing(db.Folder,id);string reason="";string mode=file==null?"逐页续传":"已有文件";
     if(file==null&&api!=""){
      if(Disabled(Feature.Package))throw new Halt("已关闭官网整包下载，任务已暂停。");
      protocol=Feature.Package;
      try{
       file=await engine.Package(db,id,api,Save,Progress,ct);official++;mode="官网整包";
       if(!shutting&&key!=api)RememberKey(api);
      }catch(PackageUnavailable ex)when(!ct.IsCancellationRequested&&!single.HasValue&&!Disabled(Feature.Pages)){reason=ex.Message+"，改用逐页续传 · ";}
     }
     if(file==null){
      ct.ThrowIfCancellationRequested();
      if(Disabled(Feature.Pages))throw new Halt("已关闭逐页续传，任务已暂停。");
      protocol=Feature.Pages;
      file=await engine.Book(db.Folder,id,(name,p)=>Progress(reason+p),ct,db,prepared.TryGetValue(id,out var data)?data:null);
     }
     prepared.Remove(id);
     if(mode!="已有文件")db.History.Insert(0,new(id,file,mode,DateTimeOffset.Now,new FileInfo(file).Length));
     files[id]=file;IndexArchives();db.Queue.Remove(id);db.Pick.Remove(id);done++;
    }catch(Exception ex)when(ct.IsCancellationRequested&&ex is PackageUnavailable or Halt or IOException or UserError or HttpRequestException){throw new OperationCanceledException("下载已停止",ex,ct);}
    catch(Exception ex)when(ex is not OperationCanceledException and not Halt and not IOException and not UnauthorizedAccessException){
     failed++;db.Errors[id]=ex.Message;
     if(single.HasValue)throw;
    }
    protocol=Feature.None;active=0;Save();Nav();if(view==4)Render();
    if(batch.Count>0&&done>0)eta="约 "+Math.Ceiling((watch.Elapsed.TotalSeconds/done+db.Between)*batch.Count/60)+" 分钟";
    if(batch.Count>0)await engine.Wait(DateTimeOffset.UtcNow.AddSeconds(db.Between),"下一本",ct);
   }
   return $"已完成 {done} 本（官网整包 {official} 本） · 失败 {failed} 本";
  }
 }
}
