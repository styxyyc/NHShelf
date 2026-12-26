using System.Security.Cryptography;

namespace NativeShelf.Mobile;

// This file belongs to the current Windows account and library. Only the
// digest of a random browser credential, never the credential, is retained.
// A different LAN address or port or site account starts with no trusted devices.
internal sealed class DesktopTrustedDevices(string root,Func<string> origin,Func<string> account) : Pairing.ITrustedDevices
{
    sealed record Record(int Format,string Origin,string Account,Pairing.SavedGrant[] Grants);
    static readonly byte[] entropy="NHShelf / local device grants / v1"u8.ToArray();
    internal static string PathFor(string directory)=>Path.Combine(directory,"mobile-lan-devices-v1.dpapi");
    internal static void Forget(string directory)
    {
        try{File.Delete(PathFor(directory));}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException)
        {throw new UserError("无法清除已信任的设备，请检查书库写入权限。");}
    }
    static UserError Error()=>new("无法读取或保存设备信任。请检查 Windows 用户和书库权限，或清除旧信任后重新配对。");
    public Pairing.SavedGrant[] Load()
    {
        var file=PathFor(root);
        if(!File.Exists(file))return [];
        try
        {
            var info=new FileInfo(file);
            if(info.LinkTarget!=null||info.Length is 0 or >65536)throw Error();
            var raw=ProtectedData.Unprotect(File.ReadAllBytes(file),entropy,DataProtectionScope.CurrentUser);
            try
            {
                var record=JsonSerializer.Deserialize<Record>(raw);
                if(record is not {Format:1,Grants.Length:<=12})throw Error();
                if(record.Origin!=origin()||record.Account!=account())
                {
                    Forget(root);return [];
                }
                return record.Grants;
            }
            finally{CryptographicOperations.ZeroMemory(raw);}
        }
        catch(Exception ex)when(ex is CryptographicException or IOException or UnauthorizedAccessException or JsonException)
        {throw Error();}
    }
    public void Replace(Pairing.SavedGrant[] grants)
    {
        if(grants.Length==0){Forget(root);return;}
        var path=PathFor(root);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        byte[] raw=JsonSerializer.SerializeToUtf8Bytes(new Record(1,origin(),account(),grants));
        try
        {
            var encrypted=ProtectedData.Protect(raw,entropy,DataProtectionScope.CurrentUser);
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {stream.Write(encrypted);stream.Flush(true);}
            var verified=ProtectedData.Unprotect(File.ReadAllBytes(temp),entropy,DataProtectionScope.CurrentUser);
            try{if(!CryptographicOperations.FixedTimeEquals(raw,verified))throw Error();}
            finally{CryptographicOperations.ZeroMemory(verified);}
            File.Move(temp,path,true);
        }
        catch(Exception ex)when(ex is CryptographicException or IOException or UnauthorizedAccessException or UserError)
        {
            Forget(root);
            throw Error();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
            try{if(File.Exists(temp))File.Delete(temp);}
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
        }
    }
}
