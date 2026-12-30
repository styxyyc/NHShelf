using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shelf.Library;

namespace Shelf;

public sealed partial class Main
{
    sealed record RuleFile(int Version,PortableRule[] Rules);
    sealed record PortableRule(string Name,string State,string Query,string Language,int MinPages,bool MultiOnly);
    static readonly JsonSerializerOptions ruleJson=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true,
        AllowDuplicateProperties=false,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters=true,RespectNullableAnnotations=true
    };

    static async Task<PortableRule[]> ReadRules(string path,CancellationToken token){
        using var input=File.OpenRead(path);
        if(input.Length>4*1024*1024)throw new InvalidDataException("规则文件不能超过 4 MiB。");
        var file=await JsonSerializer.DeserializeAsync<RuleFile>(input,ruleJson,token);
        if(file==null || file.Version!=1)throw new InvalidDataException("请选择版本为 1 的智能书架规则文件。");
        if(file.Rules==null)throw new JsonException();
        foreach(var r in file.Rules){
            if(r==null || string.IsNullOrWhiteSpace(r.Name) || r.Name.Length>28 || r.Query==null || r.Query.Length>120 ||
               r.Name.Any(char.IsControl) || r.Query.Any(char.IsControl) || !states.Contains(r.State) ||
               !Book.Codes.Contains(r.Language) || r.MinPages is <0 or >20000)
                throw new InvalidDataException("规则名称或筛选条件无效，未导入任何规则。");
        }
        return file.Rules;
    }

    async void ExchangeRules(bool import){
        if(dialogOpen)return;
        var token=session.Token;
        try{
            string path;
            if(import){
                var picker=new FileOpenPicker(AppWindow.Id);
                picker.FileTypeFilter.Add(".json");
                path=(await picker.PickSingleFileAsync())?.Path;
            }else path=(await new FolderPicker(AppWindow.Id).PickSingleFolderAsync())?.Path;
            if(path==null || token.IsCancellationRequested)return;
            await ReviewRules(path,import,token);
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception e){
            if(!token.IsCancellationRequested)Tip(e switch{
                InvalidDataException=>e.Message,
                JsonException=>"规则文件格式不正确，未导入任何规则。",
                _=>import?"无法读取规则文件，请检查文件权限。":"无法导出规则，请检查目录权限和可用空间。"
            });
        }
    }

    async Task ReviewRules(string path,bool import,CancellationToken token){
        if(token.IsCancellationRequested || dialogOpen)return;
        var rules=import?await ReadRules(path,token):customShelves.Select(s=>
            new PortableRule(s.Name,s.Rule.State,s.Rule.Query,s.Rule.Language,s.Rule.MinPages,s.Rule.MultiOnly)).ToArray();
        if(token.IsCancellationRequested || dialogOpen)return;
        if(rules.Length==0){Tip("没有可用的自定义规则。");return;}
        var before=customShelves;
        var names=builtins.Concat(before).Select(s=>s.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var additions=new List<SmartShelf>();
        var rows=new List<string>();
        foreach(var r in rules){
            var label=r.Name.Trim();
            bool skip=import && !names.Add(label);
            if(import && !skip)additions.Add(new(Guid.NewGuid().ToString("N"),label,
                new SmartRule(r.State,r.Query.Trim(),r.Language,r.MinPages,r.MultiOnly)));
            var tags=new List<string>{r.State=="all"?"不限进度":builtins[Array.IndexOf(states,r.State)].Name,
                Book.Names[Array.IndexOf(Book.Codes,r.Language)]};
            if(r.MinPages>0)tags.Add($"至少 {r.MinPages} 页");
            if(r.MultiOnly)tags.Add("仅多版本");
            if(r.Query.Length>0)tags.Add("包含“"+r.Query+"”");
            rows.Add((skip?"同名跳过 · ":"")+label+"\n"+string.Join(" · ",tags));
        }
        var filename=$"NHShelf-rules-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        var body=new StackPanel{Spacing=10};
        body.Children.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,Text=import?
            $"将新增 {additions.Count} 个书架，跳过 {rules.Length-additions.Count} 个同名规则。当前书架保持不变。":
            $"导出 {rules.Length} 条自定义规则到 {filename}。名称与关键词会以明文保存，不包含书目、路径或账号信息。"});
        body.Children.Add(new ListView{ItemsSource=rows,SelectionMode=ListViewSelectionMode.None,
            ItemTemplate=(DataTemplate)Root.Resources["BackupEntry"],ItemContainerTransitions=new(),MinHeight=Math.Min(3,rules.Length)*68,MaxHeight=310});
        var dialog=BackupDialog(import?"导入智能书架规则":"导出智能书架规则",body,import?"确认导入":"确认导出");
        dialog.IsPrimaryButtonEnabled=!import || additions.Count>0;
        bool confirmed=false;
        dialog.PrimaryButtonClick+=(_,_)=>confirmed=true;
#if SHELF_CHECKS
        ruleDialog=dialog;
#endif
        await Present(dialog);
        if(!confirmed || token.IsCancellationRequested || before!=customShelves)return;
        if(import){
            if(SaveShelves(activeShelf,[..before,..additions]))Tip($"已导入 {additions.Count} 个智能书架");
            return;
        }
        var data=JsonSerializer.SerializeToUtf8Bytes(new RuleFile(1,rules),ruleJson);
        if(data.Length>4*1024*1024)throw new InvalidDataException("导出内容超过 4 MiB。");
        await using(var output=new FileStream(Path.Combine(path,filename),FileMode.CreateNew,FileAccess.Write))
            await output.WriteAsync(data,token);
        if(!token.IsCancellationRequested)Tip("已导出 "+filename);
    }
}
