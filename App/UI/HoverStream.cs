namespace NativeShelf.UI;

public partial class Shell
{
    internal HoverStream? Hover { get; private set; }
    HoverStream? PrepareHovers()
    {
        StopHovers();
        if(!Track.Hover||Route.IsLocal||Route.LocalCopy)return null;
        return Hover=new HoverStream(this,Api,Artwork);
    }
    void StopHovers(){Hover?.Dispose();Hover=null;}
}

internal sealed class HoverStream:IDisposable
{
    readonly Shell window;
    internal readonly HoverBuffer Buffer;
    int[] viewport=[];
    CancellationTokenSource? playing;
    HoverBuffer.Clip? current;
    HoverSurface? surface;
    TaskCompletionSource? seek;
    double wanted=-1;
    bool active,disposed;
    internal int Playing=>current?.Id??0;
    internal int Page=>Pages.FirstOrDefault();
    internal int[] Pages=>surface?.Pages??[];
    internal bool Active=>active&&!disposed;
    internal HoverStream(Shell shell,Catalog api,Pictures pictures)
    {
        window=shell;
        Buffer=new(api,pictures,id=>window.Desk.Books.Items.GetValueOrDefault(id)?.Thumbs??[]);
        shell.Activated+=FocusChanged;shell.Deactivated+=FocusChanged;shell.StateChanged+=FocusChanged;
        FocusChanged(this,EventArgs.Empty);
    }
    void FocusChanged(object? sender,EventArgs args)=>Focus(window.IsActive&&window.WindowState!=WindowState.Minimized);
    internal void Focus(bool focused)
    {
        if(disposed||focused==active)return;
        active=focused;
        ApplyViewport();
    }
    internal void Viewport(IEnumerable<int> ids)
    {
        if(disposed)return;
        var next=ids.Where(i=>i>0).Distinct().ToArray();
        if(viewport.SequenceEqual(next))return;
        viewport=next;ApplyViewport();
    }
    void ApplyViewport()
    {
        int[] next=Active?viewport:[];
        if(current!=null&&!next.Contains(current.Id))Stop();
        Buffer.Restrict(next);
    }
    internal void Bind(int id,Grid cover,Button hit)
    {
        var target=new HoverSurface(window,id,cover,hit);
        cover.Background=Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(cover,"封面预览 "+id);
        double enteredAt=0;
        bool dismissed=false;
        cover.MouseEnter+=(_,e)=>{
            dismissed=false;
            enteredAt=e.GetPosition(cover).X;
            if(e.LeftButton==MouseButtonState.Released&&e.RightButton==MouseButtonState.Released)Enter(target);
        };
        cover.MouseMove+=(_,e)=>{
            if(dismissed||e.LeftButton!=MouseButtonState.Released||e.RightButton!=MouseButtonState.Released)return;
            double x=e.GetPosition(cover).X;
            if(surface==null&&cover.IsMouseOver){enteredAt=x;Enter(target);return;}
            if(target!=surface||cover.ActualWidth<1)return;
            if(Page==0){enteredAt=x;return;}
            if(Math.Abs(x-enteredAt)<Math.Max(10,cover.ActualWidth*.08))return;
            enteredAt=x;
            Scrub(x/cover.ActualWidth);
        };
        void Exit(){if(target==surface)Stop();}
        cover.PreviewMouseDown+=(_,_)=>{dismissed=true;Exit();};
        cover.MouseLeave+=(_,_)=>Exit();
        cover.Unloaded+=(_,_)=>Exit();
        target.Dismiss=()=>{dismissed=true;Exit();};
    }
    void Enter(HoverSurface target)
    {
        if(!Active||surface==target||Buffer.Find(target.Id) is not {} clip)return;
        Stop();
        playing=new();current=clip;surface=target;
        target.Enable();
        _=Play(clip,target,playing.Token);
    }
    internal bool Dismiss()
    {
        if(surface==null)return false;
        surface.Dismiss();return true;
    }
    internal void Scrub(double fraction)
    {
        if(current==null||Page==0)return;
        wanted=Math.Clamp(fraction,0,1);seek?.TrySetResult();
    }
    async Task Play(HoverBuffer.Clip clip,HoverSurface target,CancellationToken ct)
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
                bool rotate=!manual && clip.Valid.Length>3 && !window.Desk.Disabled(Feature.Warmup);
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
                if(Page==0){target.Hint("暂时无法加载预览");return;}
                if(!rotate)
                {
                    await prompt.WaitAsync(ct);continue;
                }
                // One new thumbnail per interval. After both sets are ready,
                // animation uses only these cached frames, even on long books.
                if(await Task.WhenAny(Task.Delay(2150,ct),prompt)==prompt)continue;
                ct.ThrowIfCancellationRequested();
                if(window.Desk.Busy||window.Desk.QueueLoading||window.Desk.EditingFavorites)continue;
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
    void Stop()
    {
        var old=playing;playing=null;
        old?.Cancel();old?.Dispose();seek=null;wanted=-1;
        if(current!=null)Buffer.Park(current);
        surface?.Reset();current=null;surface=null;
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        window.Activated-=FocusChanged;window.Deactivated-=FocusChanged;window.StateChanged-=FocusChanged;
        viewport=[];ApplyViewport();
    }
}
