using NativeShelf.Mobile;
using System.Net.NetworkInformation;
using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    sealed record BindingChoice(string Address,int Prefix,int Port,bool Automatic,bool Trust=false,string? Remote=null);
    internal MobileHost? Mobile {get;private set;}
    BindingChoice? binding;
    string mobileNote="";
    bool switchingMobile;
    Action? refreshMobile;
    string BindingFile=>Path.Combine(Store.Root,"mobile-lan.json");
    static LanInterface[] Interfaces()
    {
        try{return LanInterface.Available();}
        catch(NetworkInformationException){return [new(IPAddress.Loopback,8,"仅本机预览")];}
    }
    void RestoreMobile()
    {
        try
        {
            if(!File.Exists(BindingFile))return;
            binding=JsonSerializer.Deserialize<BindingChoice>(File.ReadAllBytes(BindingFile));
            if(binding?.Remote!=null){binding=null;return;}
            if(binding?.Automatic!=true||binding.Port is <1024 or >65535)return;
            var nic=Interfaces().FirstOrDefault(i=>i.Address.ToString()==binding.Address&&i.Prefix==binding.Prefix);
            if(nic==null){Note("上次的局域网地址不可用，请在「手机访问」重新选择。");return;}
            _=SwitchMobile(nic,binding.Port,true,binding.Trust);
        }
        catch(Exception e)when(e is IOException or JsonException or UnauthorizedAccessException)
        {Note("无法读取手机访问设置，请手动开启。");}
    }
    void RememberMobile(BindingChoice choice)
    {
        binding=choice;
        try
        {
            var file=BindingFile;
            File.WriteAllBytes(file+".tmp",JsonSerializer.SerializeToUtf8Bytes(choice));
            File.Move(file+".tmp",file,true);
        }
        catch(Exception error)when(error is IOException or UnauthorizedAccessException)
        { mobileNote="手机访问设置未能保存，请检查书库目录权限。"; }
    }
    void ResetMobileTrust()
    {
        try
        {
            Mobile?.DisconnectAll();
            if(Mobile?.Pairing.CanRemember!=true)DesktopTrustedDevices.Forget(Store.Root);
        }
        catch(UserError e){Note(e.Message);}
    }
    internal async Task SwitchMobile(LanInterface? nic,int port=0,bool automatic=false,bool trustDevices=false)
    {
        if(switchingMobile||disposed||closing.IsCancellationRequested)return;
        switchingMobile=true;
        mobileNote="";
        var prior=Mobile;
        try
        {
            if(prior!=null)
            {
                Mobile=null;
                await prior.DisposeAsync();
                if(nic==null&&binding!=null)RememberMobile(binding with {Automatic=false});
            }
            if(nic!=null&&!closing.IsCancellationRequested)
            {
                var server=new MobileHost(this);
                try
                {
                    var ledger=trustDevices?new DesktopTrustedDevices(Store.Root,
                        ()=>$"{nic.Address}/{nic.Prefix}:{port}",()=>Api.Scope):null;
                    await server.Start(nic,port,ledger);
                    if(closing.IsCancellationRequested){await server.DisposeAsync();return;}
                    if(!trustDevices&&File.Exists(DesktopTrustedDevices.PathFor(Store.Root)))DesktopTrustedDevices.Forget(Store.Root);
                    Mobile=server;
                    RememberMobile(new(nic.Address.ToString(),nic.Prefix,server.Port,automatic,trustDevices));
                }
                catch {await server.DisposeAsync();throw;}
            }
        }
        catch(Exception e)
        {
            mobileNote=e is UserError?e.Message:e is IOException or System.Net.Sockets.SocketException?
                "端口被占用或无法监听。请换一个端口，或检查所选网卡。":"手机访问未开启，请检查地址和端口。";
            if(!disposed)Note(mobileNote);
        }
        finally
        {
            switchingMobile=false;
            if(!disposed&&!closing.IsCancellationRequested){UpdateCounts();refreshMobile?.Invoke();}
        }
    }

    void RenderMobile(CancellationToken ct)
    {
        var panel=new StackPanel{Margin=new(30,22,30,34),MaxWidth=824};
        Body.Content=scroll=Scroll(panel);
        var title=panel.Put(Columns(-1,0));
        title.Put(Label("手机访问",25,Ink,true));
        var status=title.Put(Label("",13,Primary,true),1);
        panel.Put(Label("保持 NHShelf 运行，用同一局域网的手机浏览器打开书架。",13,Muted,false,true).Gap(top:4,bottom:20));
        var options=new StackPanel();
        panel.Put(Box(options,Surface,14,20,Line));
        var head=options.Put(Columns(-1,105,0));
        var selector=head.Put(new StackPanel().Gap(right:14));
        selector.Put(Label("电脑地址",13,Muted,true).Gap(bottom:7));
        var address=selector.Put(new ComboBox{Height=36,ToolTip="选择连接手机的局域网网卡",FontSize=14,VerticalContentAlignment=VerticalAlignment.Center});
        var field=head.Put(new StackPanel().Gap(right:12),1);
        field.Put(Label("TCP 端口",13,Muted,true).Gap(bottom:7));
        var port=field.Put(new TextBox{Text=(binding?.Port??MobileHost.DefaultPort).ToString(),Height=36,MaxLength=5,Padding=new(9,4,9,4),ToolTip="手机访问端口"});
        var toggle=head.Put(ActionButton("开启访问",main:true).Gap(top:26),2);
        toggle.Height=36;toggle.MinWidth=114;
        var row=options.Put(Columns(-1,0).Gap(top:12));
        var auto=row.Put(new CheckBox{Content="下次启动时自动开启此地址",IsChecked=binding?.Automatic==true,Foreground=Paint(Ink),VerticalAlignment=VerticalAlignment.Center});
        var scan=row.Put(ActionButton("刷新地址",null,"reload",outline:true),1);
        var allow=options.Put(new CheckBox{Content="允许手机选择信任时长或永久信任",IsChecked=binding?.Trust==true,
            Foreground=Paint(Ink),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,10,0,0)});
        var warning=options.Put(Label("仅在自己的家庭 Wi-Fi 开启。HTTP 未加密，长期凭据会通过此网络传输。电脑或手机地址变更后需重新配对。",13,Muted,false,true).Gap(top:7));
        var error=options.Put(Label("",13,Primary,false,true).Gap(top:7));
        void Scan()
        {
            var all=Interfaces();
            address.ItemsSource=all;
            address.SelectedItem=all.FirstOrDefault(i=>i.Address.ToString()==binding?.Address)??all[0];
        }
        Scan();
        scan.Click+=(_,_)=>Scan();
        var body=new StackPanel();
        var section=panel.Put(Box(body,Surface,14,20,Line).Gap(top:14));
        var block=body.Put(Columns(0,-1));
        var qr=block.Put(new Image{Width=185,Height=185,Stretch=Stretch.Uniform}.Gap(right:24));
        RenderOptions.SetBitmapScalingMode(qr,BitmapScalingMode.NearestNeighbor);
        var help=block.Put(new StackPanel{VerticalAlignment=VerticalAlignment.Center},1);
        var pairTitle=help.Put(Label("扫码打开书架",18,Ink,true));
        var pairInfo=help.Put(Label("",13,Muted,false,true).Gap(top:4,bottom:8));
        var link=help.Put(Columns(-1,0));
        var url=link.Put(Label("",17,Primary,true));
        link.Put(Tool("copy","复制网页地址",()=>Copy(url.Text)),1);
        var pairing=help.Put(Row().Gap(top:6));
        pairing.Put(Label("配对码",13,Muted,true).Gap(right:12));
        var digits=pairing.Put(Label("",26,Ink,true));
        var expires=help.Put(Label("",12,Muted,false,true));
        body.Put(Rule().Gap(top:16,bottom:12));
        var sessions=body.Put(Columns(-1,0));
        var count=sessions.Put(Label("",14,Ink,true));
        var revoke=sessions.Put(ActionButton("断开全部",()=>ResetMobileTrust(),outline:true),1);
        var devices=body.Put(new StackPanel());
        var notes=new StackPanel();
        panel.Put(Box(notes,Pale,12,18).Gap(top:14));
        notes.Put(Label("连接提示",14,Ink,true));
        notes.Put(Label("仅在信任的家庭网络开启。配对设备可以读写书库、修改收藏、上传和下载漫画。HTTP 连接未加密，请勿将端口映射到公网。",13,Muted,false,true).Gap(top:7));
        notes.Put(Label("可使用 Safari 或 Chrome。防火墙提示时仅允许专用网络。若打不开，请核对地址、端口及路由器设备隔离。手机端可从「我的」断开配对。",13,Muted,false,true).Gap(top:7));
        notes.Put(Label("最小化到托盘可继续使用。关闭访问会停用自动开启。临时配对随服务停止失效。",13,Muted,false,true).Gap(top:7));
        var clear=notes.Put(ActionButton("清除设备信任",()=>{ResetMobileTrust();refreshMobile?.Invoke();},outline:true).Gap(top:10));
        string lastCode="",lastDevices="";
        pairing.Put(Tool("reload","更换配对码",()=>{Mobile?.Pairing.Renew();Tick();}).Gap(left:12));
        void Tick()
        {
            if(ct.IsCancellationRequested||Mobile is not {} service)return;
            clear.Visible(File.Exists(DesktopTrustedDevices.PathFor(Store.Root)));
            var ticket=service.Pairing.Current;
            if(ticket.Scan!=lastCode)
            {
                qr.Source=PairingQr.Draw(service.ScanUrl);
                digits.Text=ticket.Digits[..3]+" "+ticket.Digits[3..];
                lastCode=ticket.Scan;
            }
            int left=Math.Clamp((int)Math.Ceiling((ticket.Expires-DateTimeOffset.UtcNow).TotalSeconds),0,300);
            expires.Text=$"配对成功或 {left/60}:{left%60:D2} 后自动更换";
            var active=service.Pairing.Devices;
            var descriptions=active.Select(d=>(d.Kind==null?"":d.Kind+"  ·  ")+d.Address+$"  ·  {d.LastSeen.LocalDateTime:MM-dd HH:mm} 活跃"+
                (d.Permanent?"  ·  永久信任":d.TrustedUntil is {} until?$"  ·  信任至 {until.LocalDateTime:yyyy-MM-dd}":"  ·  临时配对")).ToArray();
            string key=string.Join(",",active.Select((d,i)=>d.Id+descriptions[i]));
            if(lastDevices==key&&count.Text!="")return;
            lastDevices=key;
            count.Text=$"已配对设备   {active.Length}";revoke.IsEnabled=active.Length>0;
            devices.Children.Clear();
            for(int i=0;i<active.Length;i++)
            {
                var id=active[i].Id;
                var line=devices.Put(Columns(-1,0).Gap(top:5));
                line.Put(Label(descriptions[i],13,Muted,false,true));
                line.Put(ActionButton(active[i].Trusted?"撤销信任":"断开",()=>{try{service.Pairing.Revoke(id);}catch(UserError e){Note(e.Message);}Tick();},active:true),1);
            }
        }
        void Draw()
        {
            bool on=Mobile!=null;
            status.Text=on?"服务已开启":"尚未开启";
            if(on)
            {
                var service=Mobile!;
                port.Text=service.Port.ToString();
                address.SelectedItem=service.Adapter;
                url.Text=service.Url;url.ToolTip=service.Url;
                bool preview=service.Adapter.Address.Equals(IPAddress.Loopback);
                status.Text=preview?"仅本机预览":"局域网已开启";
                pairTitle.Text=preview?"在本机浏览器预览":"扫码打开书架";
                pairInfo.Text=preview?"手机无法使用此地址。请先关闭访问，改选局域网地址。":
                    "也可以在手机或 iPad 的 Safari、Chrome 输入以下网址，再填写配对码。";
            }
            toggle.Content=Label(on?"关闭访问":"开启访问",13,White,true);
            toggle.ToolTip=on?"关闭手机访问":"开启手机访问";
            toggle.IsEnabled=!switchingMobile;
            port.IsEnabled=address.IsEnabled=scan.IsEnabled=!on&&!switchingMobile;
            auto.IsEnabled=!switchingMobile;
            if(on)allow.IsChecked=Mobile!.Pairing.CanRemember;
            allow.IsEnabled=!on&&!switchingMobile;
            warning.Visible(allow.IsChecked==true);
            clear.Visible(File.Exists(DesktopTrustedDevices.PathFor(Store.Root)));
            error.Text=mobileNote;error.Visible(mobileNote.Length>0);
            section.Visible(on);Tick();
        }
        allow.Click+=(_,_)=>Draw();
        toggle.Click+=async (_,_)=>{
            if(Mobile!=null)
            {
                toggle.IsEnabled=false;
                auto.IsChecked=false;
                await SwitchMobile(null);
                return;
            }
            if(address.SelectedItem is not LanInterface selected||!int.TryParse(port.Text,out int p)||p is <1024 or >65535)
            {mobileNote="请选择网卡，并输入 1024 到 65535 之间的端口。";Draw();return;}
            toggle.IsEnabled=false;
            await SwitchMobile(selected,p,auto.IsChecked==true,allow.IsChecked==true);
        };
        auto.Click+=(_,_)=>{
            if(Mobile!=null&&binding!=null)RememberMobile(binding with {Automatic=auto.IsChecked==true});
            Draw();
        };
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(_,_)=>Tick();
        timer.Start();refreshMobile=Draw;
        ct.Register(()=>{timer.Stop();refreshMobile=null;});
        Draw();
    }
}
