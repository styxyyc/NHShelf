using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NativeShelf.Mobile;

namespace Shelf;

public sealed partial class Main
{
    readonly DispatcherTimer deviceClock=new(){Interval=TimeSpan.FromSeconds(2)};
    Action showPeers;
    bool switchingHost;

    void DeviceSettings(){
        var open=SettingButton("管理设备");
        open.Click+=(_,_)=>Move("设备管理");
        PreferenceRow("设备同步",open,host?.Running==true?"正在共享 · "+host.Url:"已关闭 · 通过局域网与手机、平板同步");
    }
    void DevicePage(){
        Heading.Text="设备管理";
        Section("局域网同步", "仅在可信的私人网络中开启。配对和同步通过未加密的 HTTP 传输。关闭应用或切换账号后自动停止。");
        var active=host;
        var token=session.Token;
        var start=SettingButton(active==null?"开启同步":"停止同步");
        start.IsEnabled=!switchingHost;
        PreferenceRow(account?.Username??"访客",start,"仅同步双方已知且版本一致的在线作品、阅读进度和本机收藏，不修改网站。");
        if(active==null){
            var adapters=LanInterface.Available();
            var adapter=new ComboBox{ItemsSource=adapters,SelectedIndex=0,MaxWidth=290};
            var port=new NumberBox{Minimum=1024,Maximum=65535,Value=MobileHost.DefaultPort,Width=112};
            PreferenceRow("用于设备连接的网络",adapter,"只监听选中的 IPv4 地址");
            PreferenceRow("端口",port);
            var trust=new ToggleSwitch{OnContent="开",OffContent="关",MinWidth=92};
            PreferenceRow("信任已配对设备",trust,"信任记录与当前账号、地址及端口绑定，更改地址或端口可能需要重新配对。");
            start.Click+=async (_,_)=>{
                if(adapter.SelectedItem is not LanInterface selected || !double.IsInteger(port.Value)){
                    Tip("请选择地址并填写有效端口");return;
                }
                await ChangeHost(()=>StartDevices(selected,(int)port.Value,trust.IsOn));
            };
            var forget=SettingButton("清除信任");
            forget.IsEnabled=File.Exists(DesktopTrustedDevices.PathFor(ProfileRoot));
            forget.Click+=(_,_)=>{
                try{DesktopTrustedDevices.Forget(ProfileRoot);forget.IsEnabled=false;Tip("已清除当前身份的信任记录");}
                catch(UserError e){Tip(e.Message);}
            };
            PreferenceRow("已记住的设备",forget);
            return;
        }
        start.Click+=async (_,_)=>await ChangeHost(StopDevices);
        Section("添加设备","在手机或平板的 NHShelf 中输入地址和一次性配对码。请勿将配对码提供给他人。");
        var address=new TextBlock{Text=active.Url,IsTextSelectionEnabled=true};
        PreferenceRow("连接地址",address);
        var renew=SettingButton("换一个码");
        var line=PreferenceRow("配对码",renew,"");
        Section("已配对设备");
        var devices=new StackPanel{Spacing=6};
        PreferencesPane.Children.Add(devices);
        string previous=null;
        showPeers=()=>{
            if(active!=host || token.IsCancellationRequested)return;
            try{
                var ticket=active.Pairing.Current;
                line.Text=$"{ticket.Digits}    ·    {ticket.Expires.LocalDateTime:HH:mm:ss} 到期";
                line.FontSize=18;
                var peers=active.Pairing.Devices;
                var key=string.Join(',',peers.Select(p=>p.Id));
                if(previous==key)return;
                previous=key;
                devices.Children.Clear();
                if(peers.Length==0)devices.Children.Add(new TextBlock{Text="尚无配对设备",Opacity=.72});
                foreach(var peer in peers){
                    var row=new Grid{Style=(Style)PreferencesPane.Resources["PreferenceRow"]};
                    row.ColumnDefinitions.Add(new());
                    row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                    string duration=peer.Permanent?"长期信任":peer.TrustedUntil is {} until?$"信任至 {until.LocalDateTime:g}":"临时连接";
                    row.Children.Add(new TextBlock{Text=$"{peer.Kind??"设备"} · {peer.Address}\n{duration}",TextWrapping=TextWrapping.Wrap});
                    var revoke=SettingButton("撤销配对");
                    revoke.Click+=(_,_)=>{
                        try{active.Pairing.Revoke(peer.Id);showPeers?.Invoke();}
                        catch(UserError e){Tip(e.Message);}
                    };
                    Grid.SetColumn(revoke,1);
                    row.Children.Add(revoke);
                    devices.Children.Add(row);
                }
            }catch(UserError e){deviceClock.Stop();Tip(e.Message);}
        };
        showPeers();
        renew.Click+=(_,_)=>{active.Pairing.Renew();showPeers?.Invoke();};
        deviceClock.Start();
    }
    async Task ChangeHost(Func<Task> change){
        if(switchingHost)return;
        switchingHost=true;
        try{await change();}
        catch(OperationCanceledException){}
        catch(UserError e){Tip(e.Message);}
        catch(Exception){Tip("无法启动或停止同步，请检查地址和端口占用");}
        finally{
            switchingHost=false;
            if(page is "设备管理" or "设置")ShowPreferences();
        }
    }
}
