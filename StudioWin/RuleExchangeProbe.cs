using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace Shelf;
public sealed partial class Main
{
    async Task CheckRuleExchange(Action<int> login,Action<bool,string> check,Func<Func<bool>,Task> until,
        Func<ContentDialog,string,bool,Task> invoke){
        var token=session.Token;
        var folder=Directory.CreateDirectory(Path.Combine(checkRoot,"exchange")).FullName;
        async Task Review(string path,bool import,bool confirm,bool disabled=false){
            ruleDialog=null;
            var pending=ReviewRules(path,import,session.Token);
            await until(()=>ruleDialog!=null || pending.IsCompleted);
            if(pending.IsCompleted)await pending;
            await Shot(import?(disabled?"rules-duplicates":path.EndsWith("mixed.json")?"rules-mixed":"rules-import"):"rules-export",530);
            check(ruleDialog.IsPrimaryButtonEnabled!=disabled,"preview enabled state");
            await invoke(ruleDialog,confirm?"PrimaryButton":"CloseButton",true);
            await pending;
        }
        OpenShelfMenu(null,null);
        check(!ShelfMenu.Items.OfType<MenuFlyoutItem>().Last().IsEnabled,"no saved rules disables export");
        var a=new SmartShelf("private-a","长篇在读",new("reading","月 🌙","ja",32,true));
        var b=new SmartShelf("private-b","English",new("unread","","en",1));
        ChooseShelf(a,[a,b]);
        await Review(folder,false,false);
        check(!Directory.EnumerateFiles(folder).Any(),"export cancelled");
        await Review(folder,false,true);
        var file=Directory.GetFiles(folder,"*.json").Single();
        var raw=await File.ReadAllTextAsync(file);
        using var json=JsonDocument.Parse(raw);
        var root=json.RootElement;
        check(root.EnumerateObject().Select(p=>p.Name).SequenceEqual(new[]{"version","rules"}) &&
            root.GetProperty("version").GetInt32()==1 && root.GetProperty("rules").GetArrayLength()==2 &&
            root.GetProperty("rules").EnumerateArray().All(r=>r.EnumerateObject().Select(p=>p.Name)
                .SequenceEqual(new[]{"name","state","query","language","minPages","multiOnly"})) &&
            !raw.Contains("private-") && !raw.Contains(checkRoot),"v1 whitelist only");
        login(13);
        check(customShelves.Length==0,"separate account");
        var keep=new SmartShelf("keep","english",new("finished"));
        ChooseShelf(keep,[keep]);
        await Review(file,true,false);
        check(customShelves.SequenceEqual(new[]{keep}),"import cancelled");
        await Review(file,true,true);
        check(activeShelf==keep && customShelves.Length==2 && customShelves[0]==keep &&
            customShelves[1].Rule==a.Rule && customShelves[1].Name==a.Name && customShelves[1].Id!=a.Id,
            "round trip, fresh identity, same name retained");
        await Review(file,true,false,true);
        login(13);
        check(customShelves.Length==2 && activeShelf==keep,"persisted without replacement");
        login(12);
        check(customShelves.SequenceEqual(new[]{a,b}) && activeShelf==a,"source unchanged");
        await ReviewRules(file,true,token);
        check(customShelves.Length==2 && !dialogOpen,"expired session ignored");
        var mixed=Path.Combine(folder,"mixed.json");
        var seed=new PortableRule("未读","unread","","",0,false);
        await File.WriteAllBytesAsync(mixed,JsonSerializer.SerializeToUtf8Bytes(new RuleFile(1,
            [seed,seed with{Name="新书架"},seed with{Name=" 新书架 ",MultiOnly=true}]),ruleJson));
        await Review(mixed,true,true);
        check(customShelves.Length==3 && customShelves.Last().Name=="新书架" && !customShelves.Last().Rule.MultiOnly,"built-in and duplicate names skipped");
        foreach(var invalid in new[]{raw.Replace("\"version\": 1","\"version\": 2"),raw.Replace("reading","other"),raw.Replace("multiOnly","credential")}){
            var bad=Path.Combine(folder,"bad.json");
            await File.WriteAllTextAsync(bad,invalid);
            try{await ReadRules(bad,session.Token);throw new Exception("invalid accepted");}
            catch(Exception e) when(e is JsonException or InvalidDataException){check(true,"invalid file rejected");}
        }
    }
}
