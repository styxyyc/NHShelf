using System.Windows.Threading;
using NativeShelf.UI;
using static NativeShelf.UI.Elements;
using E = NativeShelf.UI.Elements;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    internal bool ReceivingPackage => engine.ReceivingPackage;

    // No request URLs, account data, paths, titles or persistent logs.
    void PackageDiagnostics()
    {
        Pane("下载诊断");
        var title=drawer.Put(Label("官网 CBZ",17,E.Ink,true));
        drawer.Put(Label("本次运行最近 8 次整包下载，仅保留时间、速度和结果。关闭程序后清空。",13,E.Muted,false,true).Gap(0,5,0,16));
        var hint=Label("",13,E.Ink,false,true);
        drawer.Put(E.Box(hint,Pale,9,12).Gap(bottom:16));
        PackageMeter? offered=null;
        var reconnect=Btn(drawer,"尝试断点续传",()=>offered?.RequestRecovery());
        reconnect.Margin=new Thickness(0,0,0,14);
        reconnect.HorizontalAlignment=HorizontalAlignment.Left;
        reconnect.ToolTip="用当前地址重连一次，不重新申请。服务器若返回完整文件，将从头接收。";
        var messages=new List<TextBlock>();
        var copy=Btn(drawerActions,"复制诊断",()=>
        {
            string text=string.Join("\n\n",engine.Transfers.Reverse().Select(m=>m.Description()));
            if(text=="")return;
            try{Clipboard.SetText(text);title.Text="官网 CBZ    ·    已复制";}
            catch(System.Runtime.InteropServices.COMException){title.Text="剪贴板正忙，请重试";}
        });
        void Refresh()
        {
            var history=engine.Transfers.Reverse().ToArray();
            hint.Text=history.Length==0?"还没有整包记录。下载时可以打开这里查看速度、网络等待和写盘情况。":history[0].Hint();
            offered=history.FirstOrDefault();
            reconnect.Visible(offered?.CanRequestRecovery==true);
            copy.IsEnabled=history.Length>0;
            while(messages.Count<history.Length)
            {
                var item=Label("",13,E.Ink,false,true);
                item.LineHeight=22;
                messages.Add(item);
                drawer.Put(E.Box(item,Surface,10,13,Line).Gap(bottom:12));
            }
            for(int i=0;i<history.Length;i++)
            {
                string text=history[i].Description();
                if(messages[i].Text!=text)messages[i].Text=text;
            }
        }
        var clock=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(500)};
        reconnect.Click+=(_,_)=>Refresh();
        clock.Tick+=(_,_)=>Refresh();
        detail.Token.Register(clock.Stop);
        Refresh();clock.Start();
    }
}
