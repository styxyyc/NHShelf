using System.Buffers.Binary;
using System.IO.Pipes;
using System.Windows.Threading;

namespace NativeShelf;

// A secondary launch never opens the library. Accept only bounded, fully
// qualified local paths from a process with the same Windows identity.
internal sealed partial class InstanceActivation
{
    const int MaxBytes=128*1024;
    readonly string pipeName;
    readonly CancellationTokenSource lifetime=new();
    NamedPipeServerStream? server;
    static string Channel(string instance)
    {
        using var process=Process.GetCurrentProcess();
        return instance.Replace('\\','.')+".OpenBook.v1."+process.SessionId;
    }
    internal async Task<bool> ForwardAsync(string[] input,int timeoutMs=4500)
    {
        if(disposed||IsPrimary||!Signalled)return false;
        try
        {
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(LocalBooks.Paths(input,true));
            if(bytes.Length>MaxBytes)return false;
            using var timer=new CancellationTokenSource(timeoutMs);
            var ct=timer.Token;
            using var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,System.Security.Principal.TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(ct).ConfigureAwait(false);
            byte[] header=new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(header,bytes.Length);
            await pipe.WriteAsync(header,ct).ConfigureAwait(false);
            await pipe.WriteAsync(bytes,ct).ConfigureAwait(false);
            byte[] ack=new byte[1];
            await pipe.ReadExactlyAsync(ack,ct).ConfigureAwait(false);
            return ack[0]==1;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or OperationCanceledException or UserError or TimeoutException)
        {return false;}
    }
    void ReceiveFiles(Dispatcher dispatcher,Action<string[]> open)
    {
        try
        {
            server=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly|PipeOptions.FirstPipeInstance);
            _=Accept(server,dispatcher,open,lifetime.Token);
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException)
        {server?.Dispose();server=null;}
    }
    async Task Accept(NamedPipeServerStream pipe,Dispatcher dispatcher,Action<string[]> open,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(2500);
                var ct=timeout.Token;
                byte[] header=new byte[4];
                await pipe.ReadExactlyAsync(header,ct).ConfigureAwait(false);
                int count=BinaryPrimitives.ReadInt32LittleEndian(header);
                if(count<=0||count>MaxBytes)continue;
                byte[] body=new byte[count];
                await pipe.ReadExactlyAsync(body,ct).ConfigureAwait(false);
                string[] paths=LocalBooks.Paths(JsonSerializer.Deserialize<string[]>(body)??[],true);
                if(disposed||dispatcher.HasShutdownStarted)return;
                _=dispatcher.BeginInvoke(() => {if(!disposed)open(paths);},DispatcherPriority.Normal);
                await pipe.WriteAsync(new byte[]{1},ct).ConfigureAwait(false);
            }
            catch(Exception e)when(e is IOException or OperationCanceledException or JsonException or UserError or UnauthorizedAccessException or InvalidOperationException)
            {
                if(stop.IsCancellationRequested||disposed)return;
            }
            finally
            {
                try { if(!disposed&&pipe.IsConnected)pipe.Disconnect(); }
                catch(Exception e)when(e is IOException or InvalidOperationException){ }
            }
        }
    }
}
