using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace NativeShelf.Mobile;

internal sealed record LanInterface(IPAddress Address, int Prefix, string Name)
{
    internal static bool IsPrivate(IPAddress a) => a.AddressFamily == AddressFamily.InterNetwork &&
        a.GetAddressBytes() is [10, ..] or [172, >=16 and <=31, ..] or [192, 168, ..];

    // Bind exactly one adapter. Never expand a disappearing interface to Any,
    // even if the machine comes back from sleep on a different network.
    internal static LanInterface[] Available()
    {
        List<(LanInterface Item,bool Gateway)> all=[];
        NetworkInterface[] adapters;
        try{adapters=NetworkInterface.GetAllNetworkInterfaces();}
        catch(Exception ex)when(ex is NetworkInformationException or PlatformNotSupportedException)
        {adapters=[];}
        foreach(var nic in adapters)
        {
            try
            {
                if(nic.OperationalStatus!=OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                var config=nic.GetIPProperties();
                // Gateways are only a sorting hint. The management panel and
                // local preview must survive missing adapter details.
                bool gateway=false;
                try{gateway=config.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork);}
                catch(Exception e)when(e is NetworkInformationException or PlatformNotSupportedException){}
                foreach(var a in config.UnicastAddresses)
                    if(IsPrivate(a.Address) && a.PrefixLength is >0 and <=32)
                        all.Add((new(a.Address,a.PrefixLength,nic.Name),gateway));
            }
            catch(Exception ex)when(ex is NetworkInformationException or PlatformNotSupportedException) { }
        }
        return all.OrderByDescending(n=>n.Gateway).Select(n=>n.Item).DistinctBy(n=>n.Address)
            .Append(new(IPAddress.Loopback,8,"仅本机预览")).ToArray();
    }

    internal bool Allows(IPAddress? peer)
    {
        if(peer==null) return false;
        if(Address.Equals(IPAddress.Loopback)) return peer.Equals(IPAddress.Loopback);
        if(!IsPrivate(peer) || !IsPrivate(Address) || Prefix is <1 or >32) return false;
        var host=Address.GetAddressBytes();
        var client=peer.GetAddressBytes();
        for(int i=0;i<Prefix;i++)
            if(((host[i/8]^client[i/8]) & (128>>(i%8)))!=0) return false;
        return true;
    }
    public override string ToString() => $"{Address}   ·   {Name}";
}

internal sealed class Pairing
{
    internal record Ticket(string Digits,string Scan,DateTimeOffset Expires);
    internal record Device(int Id,string Address,DateTimeOffset LastSeen,DateTimeOffset? TrustedUntil=null,string? Kind=null,bool Permanent=false)
    {
        internal bool Trusted=>Permanent||TrustedUntil!=null;
    }
    internal record SavedGrant(string Digest,Device Device,DateTimeOffset Started);
    internal interface ITrustedDevices
    {
        SavedGrant[] Load();
        void Replace(SavedGrant[] grants);
    }
    sealed record Grant(Device Device,DateTimeOffset Started,CancellationTokenSource Stop)
    {
        // Share the shelf, but keep transient page lookups for this browser.
        internal MobileCatalog Catalog {get;}=new();
    }
    readonly Dictionary<string,Grant> grants=[];
    readonly Queue<DateTimeOffset> failures=[];
    readonly Func<DateTimeOffset> clock;
    ITrustedDevices? trusted;
    internal const int TrustDays=30;
    // Zero is an explicit user selection. Omitted durations retain the
    // original 30-day limit and can never upgrade an existing grant.
    internal static readonly int[] TrustPeriods=[1,7,30,90,180,365,0];
    internal bool CanRemember=>trusted!=null;
    internal static TimeSpan Lifetime(bool remember,int days=TrustDays)=>TimeSpan.FromDays(remember?(days==0?365:days):7);
    Ticket ticket;
    int next;
    bool closed;
    internal Pairing(Func<DateTimeOffset>? now=null)
    {
        clock=now??(()=>DateTimeOffset.UtcNow);
        ticket=NewTicket();
    }
    // Called only by an opt-in LAN listener, before the listener starts.
    // Cookie secrets never leave the browser or get written to disk.
    internal void Restore(ITrustedDevices store)
    {
        lock(grants)
        {
            if(trusted!=null||grants.Count!=0||closed)throw new InvalidOperationException();
            trusted=store;
            foreach(var item in store.Load().Take(12))
            {
                if(item.Device.Id<=0||item.Device.Id>=int.MaxValue||item.Digest.Length!=64||
                    !item.Digest.All(char.IsAsciiHexDigit)||!IPAddress.TryParse(item.Device.Address,out _)||
                    item.Started>clock().AddMinutes(5))continue;
                next=Math.Max(next,item.Device.Id);
                var until=item.Device.TrustedUntil;
                if(item.Device.Permanent?until!=null:until==null||
                    !TrustPeriods.Any(days=>days>0&&until.Value-item.Started==TimeSpan.FromDays(days)))continue;
                grants[item.Digest]=new(item.Device,item.Started,new())
                    {Catalog={TrustedId=item.Digest,TrustedUntil=until,Permanent=item.Device.Permanent}};
            }
            Prune();
        }
    }
    void Persist()=>trusted?.Replace(grants.Where(kv=>kv.Value.Device.Trusted)
        .Select(kv=>new SavedGrant(kv.Key,kv.Value.Device,kv.Value.Started)).ToArray());
    static string Digest(string secret,string? login)=>Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes((login??"")+"\0"+secret)));
    Ticket NewTicket()
    {
        string digits;
        do digits=RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");while(digits==ticket?.Digits);
        return new(digits,Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16)),clock().AddMinutes(5));
    }
    void Prune()
    {
        var now=clock();
        if(now>=ticket.Expires)ticket=NewTicket();
        bool changed=false;
        foreach(var pair in grants.ToArray())
        {
            var device=pair.Value.Device;
            if(!device.Permanent&&(device.TrustedUntil is {} until?now>=until:
                now-device.LastSeen>=TimeSpan.FromHours(12)||now-pair.Value.Started>=Lifetime(false)))
            {
                changed|=device.Trusted;
                Remove(pair.Key);
            }
        }
        // A storage error must not interrupt the admin UI's status timer.
        // Time is checked again at every restore even if pruning can't write.
        if(changed)try{Persist();}catch(Exception e)when(e is UserError or IOException or UnauthorizedAccessException){}
        while(failures.TryPeek(out var time) && now-time>=TimeSpan.FromMinutes(1)) failures.Dequeue();
    }
    internal Ticket Current { get { lock(grants){Prune();return ticket;} } }
    internal Device[] Devices { get { lock(grants){Prune();return grants.Values.Select(g=>g.Device).ToArray();} } }
    internal void Renew()
    {
        lock(grants){ticket=NewTicket();failures.Clear();}
    }
    internal void ClearPreviews()
    {
        lock(grants)foreach(var grant in grants.Values)grant.Catalog.ClearPreviews();
    }
    static bool Matches(string candidate,string value)=>CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(candidate),Encoding.UTF8.GetBytes(value));
    internal (string? Key,bool Limited) TryPair(string proof,IPAddress remote,string? login=null,bool remember=false,string? kind=null,int days=TrustDays)
    {
        lock(grants)
        {
            Prune();
            if(closed||remember&&trusted==null||trusted!=null&&string.IsNullOrWhiteSpace(login))return (null,false);
            if(!TrustPeriods.Contains(days)||!remember&&days!=TrustDays)return (null,false);
            if(failures.Count>=6)return (null,true);
            if(proof==null||!Matches(proof,ticket.Digits)&&!Matches(proof,ticket.Scan))
            {
                failures.Enqueue(clock());
                return (null,false);
            }
            bool persist=remember;
            if(grants.Count>=12)
            {
                var victim=grants.Where(g=>!g.Value.Device.Trusted).OrderBy(g=>g.Value.Device.LastSeen).FirstOrDefault();
                if(victim.Key==null)throw new UserError("已信任 12 台设备，请先在主机撤销一台设备的信任。");
                Remove(victim.Key);
            }
            var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var hash=Digest(key,login);
            var now=clock();
            bool permanent=remember&&days==0;
            DateTimeOffset? until=remember&&!permanent?now+Lifetime(true,days):null;
            grants[hash]=new(new(++next,remote.ToString(),now,until,kind,permanent),now,new())
                {Catalog={TrustedId=remember?hash:null,TrustedUntil=until,Permanent=permanent}};
            Renew();
            try{if(persist)Persist();}catch{Remove(hash);throw;}
            return (key,false);
        }
    }
    internal bool Authorize(string? key,IPAddress remote,out CancellationToken lifetime,out MobileCatalog catalog,string? login=null)
    {
        lifetime=default;catalog=null!;
        lock(grants)
        {
            Prune();
            if(closed || key is not {Length:64})return false;
            var hash=Digest(key,login);
            if(!grants.TryGetValue(hash,out var grant)||grant.Device.Address!=remote.ToString())return false;
            grants[hash]=grant with {Device=grant.Device with {LastSeen=clock()}};
            lifetime=grant.Stop.Token;
            catalog=grant.Catalog;
            return true;
        }
    }
    void Remove(string key)
    {
        if(grants.Remove(key,out var grant))
        {
            _=grant.Stop.CancelAsync();
            grant.Stop.Dispose();
        }
    }
    internal void Logout(string key,string? login=null)
    {
        lock(grants){Remove(Digest(key,login));Persist();}
    }
    internal void Revoke(int id=0,bool close=false)
    {
        lock(grants)
        {
            if(closed)return;
            if(close)closed=true;
            foreach(var pair in grants.ToArray())
                if(id==0 || pair.Value.Device.Id==id) Remove(pair.Key);
            if(!close)Persist();
            if(id==0) Renew();
        }
    }
}
