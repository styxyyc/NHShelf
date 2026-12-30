using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    sealed class HoverPlayback(Main window,HoverBuffer Buffer,HoverSurface target)
    {
        TaskCompletionSource? seek;
        double wanted=-1;
        internal Task Start(HoverBuffer.Clip clip,CancellationToken token)=>Play(clip,token);
        internal void Scrub(double fraction)
        {
            if(!target.HasPage)return;
            wanted=Math.Clamp(fraction,0,1);seek?.TrySetResult();
        }
        async Task Play(HoverBuffer.Clip clip,CancellationToken ct)
        {
            try
            {
                await Task.Delay(340,ct);
                var manifest=Buffer.Prepare(clip,ct);
                if(!manifest.IsCompleted&&await Task.WhenAny(manifest,Task.Delay(320,ct))!=manifest&&!ct.IsCancellationRequested)
                    target.Hint("正在查找缩略图…");
                bool ready=await manifest;
                ct.ThrowIfCancellationRequested();
                if(!ready){target.Hint("暂无可用缩略图");return;}
                var picks=clip.First.ToArray();
                var failed=new HashSet<int>();
                bool manual=false;
                int turn=0;
                while(true)
                {
                    ct.ThrowIfCancellationRequested();
                    if(wanted>=0)
                    {
                        // Wait for the pointer to settle. Abandon previous fetches
                        // immediately, without discarding thumbnails already decoded.
                        clip.Reset();
                        while(true)
                        {
                            seek=new(TaskCreationOptions.RunContinuationsAsynchronously);
                            if(await Task.WhenAny(Task.Delay(175,ct),seek.Task)!=seek.Task)break;
                        }
                        ct.ThrowIfCancellationRequested();
                        picks=clip.Around(wanted);wanted=-1;manual=true;
                        Buffer.Trim(clip,picks);
                    }
                    seek=new(TaskCreationOptions.RunContinuationsAsynchronously);
                    var prompt=seek.Task;
                    bool rotate=!manual && clip.Valid.Length>3 && (window.http.Rates.Network.Disabled & Feature.Warmup)==0;
                    target.Prepare(picks.Length,clip.Paths!.Length,manual,rotate);
                    var pending=new Dictionary<Task<BitmapSource?>,int>();
                    for(int slot=0;slot<picks.Length;slot++)
                    {
                        int index=picks[slot];
                        if(failed.Contains(index)){target.Unavailable(slot,manual);continue;}
                        using var scope=NetworkScope.Enter(!manual&&clip.First[slot]!=index?Feature.Warmup:Feature.Hover);
                        var frame=Buffer.Frame(clip,index);
                        if(frame.IsCompletedSuccessfully)Show(slot,frame.Result);
                        else pending.Add(frame,slot);
                    }
                    void Show(int slot,BitmapSource? frame)
                    {
                        if(frame==null){failed.Add(picks[slot]);target.Unavailable(slot,manual);return;}
                        target.Show(slot,frame,clip.Valid[picks[slot]]+1);
                    }
                    while(pending.Count>0)
                    {
                        var next=await Task.WhenAny(pending.Keys.Cast<Task>().Append(prompt)).WaitAsync(ct);
                        ct.ThrowIfCancellationRequested();
                        if(prompt.IsCompleted)break;
                        var frame=(Task<BitmapSource?>)next;
                        Show(pending[frame],await frame);pending.Remove(frame);
                    }
                    if(prompt.IsCompleted)continue;
                    if(!target.HasPage){target.Hint("暂时无法加载预览");return;}
                    if(!rotate)
                    {
                        await prompt.WaitAsync(ct);continue;
                    }
                    // One new thumbnail per interval. After both sets are ready,
                    // animation uses only these cached frames, even on long books.
                    if(await Task.WhenAny(Task.Delay(2150,ct),prompt)==prompt)continue;
                    ct.ThrowIfCancellationRequested();
                    if(window.Loading.Visibility==Visibility.Visible || window.appending!=null || window.editingFavorites)continue;
                    for(int i=0;i<picks.Length;i++)
                    {
                        int slot=turn++%picks.Length;
                        int replacement=picks[slot]==clip.First[slot]?clip.Next[slot]:clip.First[slot];
                        if(replacement==picks[slot]||failed.Contains(replacement))continue;
                        picks[slot]=replacement;break;
                    }
                }
            }
            catch(OperationCanceledException){ }
            catch(Exception e)when(e is not OutOfMemoryException)
            {
                if(!ct.IsCancellationRequested)target.Hint(e is UserError {Kind:ErrorKind.Limited}?"稍后再试":"暂时无法加载预览");
            }
        }

    }
}
