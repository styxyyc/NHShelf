using System.Windows.Threading;

namespace NativeShelf;

// Keep the library mutex and plain wake-up event compatible with older versions.
internal sealed partial class InstanceActivation : IDisposable
{
    readonly Mutex mutex;
    readonly EventWaitHandle? wake;
    RegisteredWaitHandle? wait;
    volatile bool disposed;
    internal bool IsPrimary {get;}
    internal bool Signalled {get;}
    internal InstanceActivation(string instance)
    {
        pipeName=Channel(instance);
        mutex=new Mutex(false,instance,out bool first);
        IsPrimary=first;
        string channel=instance+".ShowWindow";
        if (first)
        {
            wake=new EventWaitHandle(false,EventResetMode.AutoReset,channel);
            return;
        }
        // A concurrent first launch may still be creating its event.
        for(int attempt=0;attempt<5;attempt++)
        {
            if (EventWaitHandle.TryOpenExisting(channel,out var running))
            {
                using(running) Signalled=running.Set();
                return;
            }
            if(attempt<4)Thread.Sleep(40);
        }
    }
    internal void Listen(Dispatcher dispatcher,Action show,Action<string[]>? open=null)
    {
        if(wake==null||wait!=null||disposed)return;
        if(open!=null)ReceiveFiles(dispatcher,open);
        wait=ThreadPool.RegisterWaitForSingleObject(wake,(_,_) =>
        {
            if(disposed || dispatcher.HasShutdownStarted)return;
            dispatcher.InvokeAsync(() => { if(!disposed)show(); });
        },null,Timeout.Infinite,false);
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        lifetime.Cancel();server?.Dispose();lifetime.Dispose();
        wait?.Unregister(null);
        wake?.Dispose();
        mutex.Dispose();
    }
}
