using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    internal string LanguageFor(Card card,IEnumerable<Tag>? explicitTags=null)
    {
        var labels=Desk.Books.Labels;
        Desk.Books.Items.TryGetValue(card.Id,out var saved);
        IEnumerable<string?> FromIds(IEnumerable<int> ids)
        {
            foreach(int id in ids)
            {
                if(labels.TryGetValue(id,out var tag))
                {
                    if(tag.Type=="language")yield return tag.Name;
                    continue;
                }
                if(IsPreview && id is >=1 and <=3)
                    yield return id switch {1=>"chinese",2=>"english",_=>"japanese"};
                else if(PublicationLanguage.Known(id) is string language)yield return language;
            }
        }
        var names=explicitTags==null?FromIds(card.TagIds??[]).ToList():PublicationLanguage.Names(explicitTags).Cast<string?>().ToList();
        if(!names.Any(x=>PublicationLanguage.Canonical(x)!="") && saved!=null)
        {
            names.AddRange(saved.Tags.GetValueOrDefault("language",[]));
            if(!names.Any(x=>PublicationLanguage.Canonical(x)!=""))names.AddRange(FromIds(saved.TagIds));
        }
        return PublicationLanguage.Describe(names);
    }
    static Border LanguageChip(string language,double room)
    {
        var text=Label(language,11,White,true);
        var badge=Box(text,"#E0293043",5);
        badge.HorizontalAlignment=HorizontalAlignment.Left;
        badge.VerticalAlignment=VerticalAlignment.Bottom;
        badge.Padding=new Thickness(7,2,7,2);
        badge.Margin=new Thickness(7,0,2,8);
        badge.MaxWidth=Math.Max(44,room);
        badge.ToolTip="作品语言 · "+language;
        System.Windows.Automation.AutomationProperties.SetName(badge,"作品语言 "+language);
        return badge;
    }
}
