#nullable disable
namespace NativeShelf.Bookshelf;

using System.Security.Cryptography;
using System.Text;
internal partial class Shelf{
 string KeyPath=>Path.Combine(home,"favorites-key.dpapi");
 bool keyUnreadable;
 void RestoreKey(){
  key="";keyUnreadable=false;
  if(!File.Exists(KeyPath))return;
  try{
   var raw=ProtectedData.Unprotect(File.ReadAllBytes(KeyPath),null,DataProtectionScope.CurrentUser);
   try{key=Encoding.UTF8.GetString(raw);}finally{CryptographicOperations.ZeroMemory(raw);}
  }catch(Exception ex)when(ex is CryptographicException or IOException or UnauthorizedAccessException){keyUnreadable=true;}
 }
 bool StoreInput(PasswordBox box,TextBlock status,out string value,bool replace=false){
  value=Regex.Replace(box.Password.Trim().Trim('\uFEFF','\u200B').Trim(),@"^(?:Authorization:[ \t]*)?Key[ \t]+","",RegexOptions.IgnoreCase);
  status.Foreground=ColorOf("#AF3444");
  if(!Regex.IsMatch(value,@"\A[!-~]{1,512}\z")){status.Text="请粘贴完整的 API Key，检查中间是否有空格。";return false;}
  if(key!=value&&AccountInUse){status.Text="请等待收藏确认或暂停下载与同步后再切换账号。";return false;}
  if(key!=""&&key!=value&&!replace)return true;
  bool changed=key!=value;
  string result=RememberKey(value);
  if(key!=value||!File.Exists(KeyPath)||keyUnreadable){status.Text=result;return false;}
  if(changed){db.CursorState=null;db.NeedFullFavorites=true;db.PendingNewAccount=true;Save();}
  status.Foreground=ColorOf("#26755D");status.Text="已在本机加密保存并验证可读取。";
  return true;
 }
 string RememberKey(string value){
  if(key!=value&&EditingFavorites)return "收藏正在确认，请稍后切换账号。";
  if(demonstration)return value=="preview-only"?"":"演示模式不保存密钥。";
  if(key==value&&File.Exists(KeyPath)&&!keyUnreadable)return "";
  var raw=Encoding.UTF8.GetBytes(value);
  try{
   byte[] encrypted=ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser);
   File.WriteAllBytes(KeyPath+".new",encrypted);
   var check=ProtectedData.Unprotect(File.ReadAllBytes(KeyPath+".new"),null,DataProtectionScope.CurrentUser);
   try{if(!CryptographicOperations.FixedTimeEquals(raw,check))throw new CryptographicException();}
   finally{CryptographicOperations.ZeroMemory(check);}
   File.Move(KeyPath+".new",KeyPath,true);
   // A replacement key may belong to a different account. Keep requiring a
   // verified full list if the first scan is interrupted after it was saved.
   if(key!=""&&key!=value){db.CursorState=null;db.NeedFullFavorites=true;db.PendingNewAccount=true;}
   key=value;keyUnreadable=false;AccountUpdated();return "密钥已加密保存。";
  }catch(Exception ex)when(ex is CryptographicException or IOException or UnauthorizedAccessException){
   return "本机未能保存密钥，请检查数据目录权限。";
  }finally{CryptographicOperations.ZeroMemory(raw);}
 }
 void ForgetKey(){
  if(AccountInUse||demonstration)return;
  File.Delete(KeyPath+".new");File.Delete(KeyPath);db.CursorState=null;db.NeedFullFavorites=true;db.PendingNewAccount=true;Save();key="";keyUnreadable=false;AccountUpdated();
  Render();Note("已清除本机保存的 API Key，网站上的密钥仍有效。");
 }
}
