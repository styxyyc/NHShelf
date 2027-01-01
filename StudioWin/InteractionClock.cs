using Microsoft.UI.Dispatching;
using System.Runtime.InteropServices;

namespace Shelf;

// WinUI #12073: on Windows 10 a 16 ms compositor fallback can take two 15.6 ms ticks.
// Request precision only during interaction and only where the request is process-local.
internal sealed class InteractionClock
{
    [DllImport("winmm.dll")]
    static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")]
    static extern uint timeEndPeriod(uint period);

    readonly DispatcherQueueTimer idle;
    internal bool Active {get;private set;}

    internal InteractionClock(DispatcherQueue queue){
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,19041) ||
            OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        idle=queue.CreateTimer();
        idle.Interval=TimeSpan.FromMilliseconds(450);
        idle.IsRepeating=false;
        idle.Tick+=(_,_)=>Stop();
    }

    internal void Pulse(){
        if(idle==null)return;
        if(!Active){
            if(timeBeginPeriod(1)!=0)return;
            Active=true;
        }
        idle.Start();
    }

    internal void Stop(){
        if(!Active)return;
        idle.Stop();
        Active=false;
        timeEndPeriod(1);
    }
}
