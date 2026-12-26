using System.Globalization;
using static NativeShelf.Bookshelf.QueueTitle;

namespace NativeShelf.Bookshelf;

internal enum Relation { Source, Episode, Extra, Edition, Collection, Possible }
internal sealed record SeriesRules(Dictionary<string,string> Aliases,Dictionary<int,QueueEdit> Edits,bool ChineseFirst)
{
    internal static SeriesRules Capture(NamingOptions names) => new(
        names.Aliases.GroupBy(x=>Fold(x.Key)).ToDictionary(g=>g.Key,g=>Fold(g.First().Value)),
        new(names.Edits),names.ChineseFirst);
    internal string Credit(string name)
    {
        string key=Fold(name);
        return Aliases.GetValueOrDefault(key,key);
    }
}

// A family, an installment and a release are separate identities. Candidates
// with missing evidence can be reviewed, but never drive automatic completion.
internal sealed partial class SeriesTitle
{
    internal readonly SeriesBook Book;
    internal int Id=>Book.Id;
    internal readonly string Title;
    internal readonly string[] Headings;
    internal readonly HashSet<string> Keys=[],Whole=[],Authors=[],Byline=[],Groups=[],Aliased=[],Traits=[];
    readonly HashSet<string> originals=[],subtitles=[];
    internal readonly HashSet<int> ArtistIds=[];
    internal readonly Issue? Part;
    internal readonly string Unit="",Sub="",Division="",SpecialName="";
    readonly string extraId="",extraPart="";
    internal readonly bool Compilation,Ambiguous;
    internal bool IsSample{get;private set;}
    internal bool Numbered=>Part!=null&&!Part.Extra;
    internal bool Supplement=>!Compilation&&SpecialName.Length!=0;
    internal bool Searchable=>Keys.Count>0;
    internal readonly string Artist;
    internal string DisplayPart=>Compilation?RangeEnd!=null?"合订 "+Part!.Label+Unit:"合集":
        Supplement?SpecialName+(extraPart==""?"":" "+extraPart):Part is {} p?p.Label+(Sub.Length>0?" · "+Sub:""):"无卷号";
    internal string PartName
    {
        get
        {
            if(!Numbered||Supplement||Compilation)return DisplayPart;
            if(Part!.Label==Division&&Division.Length>0)return Division+"篇";
            string n=Part.Label.TrimStart('0');
            if(n==""||n.StartsWith('.'))n="0"+n;
            return (Unit!=""?"第 "+n+" "+Unit:Part.Label)+(Sub==""?"":" · "+Sub+" 话")+(Division==""?"":" · "+Division);
        }
    }
    internal string EpisodeKey=>Compilation?"set."+Unit+"."+Name(DisplayPart):
        Supplement?"extra."+extraId+":"+Name(Part?.Label)+":"+Division:
        Part==null?"plain":Part.Label+"#"+Sub+":"+Division;
    internal decimal? RangeEnd{get;}
    internal string EditionText=>IsSample?"试阅 / 节选":string.Join(" · ",Traits.Take(2));
    internal SeriesTitle(SeriesBook book,SeriesRules rules)
    {
        Book=book;
        var credits=new List<string>();
        var parodies=book.Labels.Where(t=>t.Type=="parody").Select(t=>t.Name).ToArray();
        var edit=rules.Edits.GetValueOrDefault(book.Id);
        List<string> headings=[];
        List<(Issue Part,string Unit,string Sub,string Division)> issues=[];
        bool manual=edit is {AutomaticSeries:false}&&!string.IsNullOrWhiteSpace(edit.Series);
        if(manual&&Distinctive(Name(edit!.Series)))
        {
            Keys.Add(Name(edit.Series));headings.Add(edit.Series);
            if(ManualIssue(edit.Part) is {} fixedPart)issues.Add((fixedPart,"","",""));
        }

        var seen=new HashSet<string>();
        foreach(var (raw,original,pretty) in new[]{(book.Info.EnglishTitle,false,false),(book.Info.JapaneseTitle,true,false),(book.Pretty,false,true)})
        {
            string basis=Clean(raw);
            if(basis.Length==0||basis.StartsWith("作品 #",StringComparison.Ordinal)||!seen.Add(basis))continue;
            if(original&&book.Info.EnglishTitle is {Length:>0}&&basis.Split(" / ") is [_,var imprint]&&Revision.IsMatch(imprint))continue;
            var variants=VariantSplit.Split(basis);
            if(!basis.Contains('|')&&!variants.Any(HasNativeText))variants=[basis];
            foreach(string piece in variants.Take(8))
            {
                string clean=Strip(piece.Trim(),parodies);
                List<TitleForm> forms=[];
                Extract(clean,original,parodies,credits,forms);
                foreach(var initial in forms)
                {
                    string s=CanonicalNumbers(initial.Text);
                    var prefix=FollowPrefix.Match(s);
                    if(prefix.Success)
                    {
                        s=s[prefix.Length..];SpecialName="续篇";extraId="sequel:";
                    }
                    var bundle=Bundle.Match(s);
                    var extra=Special.Match(s);
                    bool set=bundle is {Success:true,Index:>0};
                    bool bonus=extra is {Success:true,Index:>0};
                    // A marker inside a name ("Special Delivery", "Collection
                    // Agency") is not itself evidence of another installment.
                    bool Embedded(Match m)
                    {
                        if(!m.Success||!char.IsAsciiLetter(m.Value[0]))return false;
                        string rest=s[(m.Index+m.Length)..].TrimStart();
                        return ContentWord.IsMatch(rest)&&!ExtraNumber.IsMatch(rest)&&
                            !Chapter.IsMatch(rest)&&!Volume.IsMatch(rest);
                    }
                    bool literal=set&&Embedded(bundle)||bonus&&Embedded(extra);
                    if(literal)set=bonus=false;
                    if(set){Compilation=true;s=s[..bundle.Index].TrimEnd(TrimMarks);}
                    if(PlusSet.IsMatch(s))Compilation=true;
                    if(bonus&&!set)
                    {
                        var stem=s[..extra.Index].TrimEnd(TrimMarks);
                        var tail=s[(extra.Index+extra.Length)..].Trim();
                        if(SpecialName.Length==0&&!(s[..extra.Index].TrimEnd().EndsWith('+')&&initial.Issue is {Extra:false}))
                        {
                            SpecialName=extra.Value;
                            var n=ExtraNumber.Match(tail);
                            if(n.Success&&TryNumber(n.Groups["n"].Value,out var value))extraPart=Format(value);
                            else if(tail is not ("篇" or "编" or "編"))extraPart=Name(tail);
                            extraId=ExtraType(extra.Value)+":"+extraPart;
                        }
                        s=stem;
                    }
                    string division="";
                    var split=SplitPart.Match(s);
                    if(split.Success&&split.Index>0)
                    {
                        division=split.Groups["p"].Value.ToUpperInvariant() switch{"前"=>"上","後" or "后"=>"下",var token=>token};
                        s=s[..split.Index].TrimEnd(TrimMarks);
                    }
                    if(s.Length==0)continue;
                    var f=initial;
                    if(s!=initial.Text)
                    {
                        List<TitleForm> parsed=[];
                        Extract(s,original,parodies,credits,parsed);
                        if(parsed.Count==0)continue;
                        f=parsed[0];
                    }
                    if(literal)f=Parse(s,initial.Language,false);
                    if(f.Issue is {Tentative:true} && NumberInTitle.Match(s) is {Success:true} numeric &&
                        TryNumber(numeric.Groups["n"].Value,out var last))
                        f=f with{Heading=numeric.Groups["base"].Value,Subtitle="",Issue=new(Format(last),last,true)};
                    if(Dates.IsMatch(s))f=f with{Heading=s,Issue=null};
                    else if(f.Issue is {Tentative:true}&&PlainRange.Match(s) is {Success:true} range&&
                        ManualIssue(range.Groups["a"].Value+"-"+range.Groups["b"].Value) is {} block)
                        f=f with{Heading=range.Groups["base"].Value,Issue=block};
                    var part=f.Issue;
                    if(part==null&&division!="")part=new(division,division switch{"上"=>1,"中"=>2,_=>3});
                    if(part?.Label.Contains('-')==true)Compilation=true;
                    string h=f.Heading.Trim(TrimMarks);
                    string key=Name(h);
                    if(!Distinctive(key))continue;
                    // A short, lossy display title must not create another
                    // family. It can still supply a missing part for this one.
                    if(pretty&&Keys.Count!=0&&!Keys.Contains(key))continue;
                    if(Keys.Add(key))headings.Add(h);
                    if(original&&HasNativeText(h))originals.Add(key);
                    Whole.Add(Name(s));
                    if(part is not {Extra:false})continue;
                    string unit=Season.IsMatch(s)?"季":Volume.IsMatch(s)?"卷":Chapter.IsMatch(s)?"话":"";
                    if(!part.Label.Contains('-')&&DecimalToken.Match(s) is {Success:true} dec&&
                        TryNumber(dec.Value,out var d)&&d==part.Number)part=part with{Label=DecimalLabel(dec.Value,d)};
                    string sub="";
                    if(unit is "卷" or "季"&&MultipleParts.IsMatch(f.Subtitle))Compilation=true;
                    if(unit is "卷" or "季"&&Segment.Match(f.Subtitle) is {Success:true} m)
                    {
                        var token=m.Groups["n"].Value;
                        if(TryNumber(token,out var ch))sub=DecimalLabel(token,ch);
                    }
                    else if(f.Subtitle.Length>0&&!f.Subtitle.StartsWith('[')&&!f.Subtitle.StartsWith('(')&&
                        !Annotation.IsMatch(f.Subtitle)&&!Revision.IsMatch(f.Subtitle)&&Name(f.Subtitle) is {Length:>=3} subtitle)
                        subtitles.Add(subtitle);
                    issues.Add((part,unit,sub,division));
                }
            }
        }
        if(issues.Count!=0)
        {
            bool fixedPart=manual&&ManualIssue(edit!.Part)!=null;
            var picked=fixedPart?issues[0]:issues.OrderBy(x=>x.Part.Tentative)
                .ThenByDescending(x=>x.Sub.Length).ThenByDescending(x=>x.Division.Length).ThenByDescending(x=>x.Unit.Length).First();
            Part=picked.Part;Unit=picked.Unit;Sub=picked.Sub;Division=picked.Division;
            if(Part.Label.Split('-') is [_,var end]&&TryNumber(end,out var n)&&n>=Part.Number)RangeEnd=n;
            // Even unlabelled numbers in parallel titles can disagree.
            Ambiguous=!fixedPart&&(issues.Select(i=>i.Part.Label).Distinct().Count()>1||
                issues.Select(i=>i.Unit).Where(s=>s!="").Distinct().Count()>1||
                issues.Select(i=>i.Sub).Where(s=>s!="").Distinct().Count()>1||
                issues.Select(i=>i.Division).Where(s=>s!="").Distinct().Count()>1);
        }
        Headings=[..headings];Title=Headings.FirstOrDefault()??book.Info.Title;
        var names=book.Labels.Where(t=>t.Type=="artist"&&IsCredit(t.Name)).ToArray();
        if(edit is {AutomaticAuthor:false}&&IsCredit(edit.Author))
        {
            Authors.Add(rules.Credit(edit.Author));Artist=edit.Author;
        }
        else
        {
            foreach(var tag in names)
            {
                if(tag.Id>0)ArtistIds.Add(tag.Id);
                var normal=rules.Credit(tag.Name);
                Authors.Add(normal);
                if(normal!=Fold(tag.Name))Aliased.Add(normal);
            }
            Artist=names.FirstOrDefault()?.Name??credits.FirstOrDefault()??book.Labels.FirstOrDefault(t=>t.Type is "group" or "circle")?.Name??"";
        }
        foreach(string credit in credits.Where(IsCredit))Byline.Add(rules.Credit(credit));
        foreach(var tag in book.Labels.Where(t=>t.Type is "group" or "circle"&&IsCredit(t.Name)))Groups.Add(rules.Credit(tag.Name));
    }

    int Credit(SeriesTitle other)
    {
        if(ArtistIds.Overlaps(other.ArtistIds))return 2;
        if(ArtistIds.Count>0&&other.ArtistIds.Count>0&&
            !Aliased.Overlaps(other.Authors)&&!other.Aliased.Overlaps(Authors))return -1;
        if(Authors.Overlaps(other.Authors))return 2;
        if(Authors.Count>0&&other.Authors.Count>0)return -1;
        if(Byline.Overlaps(other.Byline)||Byline.Overlaps(other.Authors)||Authors.Overlaps(other.Byline))return 1;
        if(Byline.Count>0&&other.Byline.Count>0)return -1;
        if(Groups.Count>0&&other.Groups.Count>0&&!Groups.Overlaps(other.Groups))return -1;
        return 0;
    }
    // Allow one edit or transposition on a long name, strictly for review.
    static bool Near(string a,string b)
    {
        if(Math.Min(a.Length,b.Length)<9||Math.Abs(a.Length-b.Length)>1)return false;
        if(a.Length>b.Length)(a,b)=(b,a);
        int i=0;while(i<a.Length&&a[i]==b[i])i++;
        if(i==a.Length)return true;
        if(a.Length!=b.Length)return a.AsSpan(i).SequenceEqual(b.AsSpan(i+1));
        if(a.AsSpan(i+1).SequenceEqual(b.AsSpan(i+1)))return true;
        return i+1<a.Length&&a[i]==b[i+1]&&a[i+1]==b[i]&&a.AsSpan(i+2).SequenceEqual(b.AsSpan(i+2));
    }
    internal bool CloseName(SeriesTitle other)=>Keys.Any(a=>other.Keys.Any(b=>Near(a,b)));
    bool NativeConflict(SeriesTitle other)=>originals.Count!=0&&other.originals.Count!=0&&
        !originals.Overlaps(other.Keys)&&!Keys.Overlaps(other.originals);
    internal bool SameCredits(SeriesTitle other)=>Credit(other)>0&&!Ambiguous&&!other.Ambiguous&&!NativeConflict(other);
    internal bool SameFamily(SeriesTitle other)=>Keys.Overlaps(other.Keys)&&SameCredits(other);
    internal bool Bridge=>Keys.Count>1&&Keys.Any(HasNativeText)&&!Compilation&&!Supplement&&!IsSample&&!Ambiguous;
    internal bool Verified(SeriesTitle other)=>Credit(other)==2&&!NativeConflict(other)&&!Ambiguous&&!other.Ambiguous;
    internal string ReviewReason(SeriesTitle other)
    {
        if(other.IsSample||IsSample)return "试阅或节选，可能不完整";
        if(Ambiguous||other.Ambiguous)return "多个标题中的卷话编号不一致";
        if(!Keys.Overlaps(other.Keys))return "标题近似，尚未确认同系列";
        if(Credit(other)==0)return "作者资料不足";
        if(Unit!=""&&other.Unit!=""&&Unit!=other.Unit)return "编号单位不同，需核对卷或话";
        if(!SameScale(other))return "整卷、分话或分篇范围不同";
        if(DifferentContents(other))return "相同编号的副标题或页数差异较大";
        return "缺少明确的分集信息";
    }
    internal bool SameScale(SeriesTitle other)=>(Unit==""||other.Unit==""||Unit==other.Unit)&&
        (Sub=="")== (other.Sub=="")&&(Division=="")==(other.Division=="");
    internal bool Covers(SeriesTitle other)=>RangeEnd is {} end&&Part!=null&&other.Part!=null&&SameScale(other)&&
        !other.IsSample&&!other.Ambiguous&&!other.Compilation&&!other.Supplement&&other.Sub.Length==0&&other.Division.Length==0&&
        other.Part.Label.All(char.IsAsciiDigit)&&other.Part.Number>=Part.Number&&other.Part.Number<=end;
    bool DifferentContents(SeriesTitle other)
    {
        int a=Book.Info.NumPages,b=other.Book.Info.NumPages;
        if(a>0&&b>0&&Math.Min(a,b)*2.2<Math.Max(a,b)&&Math.Abs(a-b)>16)return true;
        return subtitles.Count!=0&&other.subtitles.Count!=0&&!subtitles.Overlaps(other.subtitles)&&
            subtitles.Any(x=>other.subtitles.Any(y=>HasNativeText(x)==HasNativeText(y)));
    }
    internal Relation? Compare(SeriesTitle other,bool linked=false)
    {
        if(Id==other.Id)return Relation.Source;
        int match=Credit(other);
        if(match<0||NativeConflict(other))return null;
        if(!Keys.Overlaps(other.Keys)&&!(linked&&match==2))
            return match==2&&Numbered&&other.Numbered&&CloseName(other)?Relation.Possible:null;
        bool exact=Whole.Overlaps(other.Whole);
        if(Ambiguous||other.Ambiguous||match==0||IsSample||other.IsSample)
            return Numbered||other.Numbered||exact||other.Supplement||other.Compilation?Relation.Possible:null;
        if(other.Compilation)return Relation.Collection;
        if(other.Supplement)
        {
            if(!Supplement||EpisodeKey!=other.EpisodeKey)return Relation.Extra;
            return DifferentContents(other)?Relation.Possible:Relation.Edition;
        }
        if(Compilation)
        {
            if(!SameScale(other)||RangeEnd==null||!other.Numbered||!other.Part!.Label.All(char.IsAsciiDigit))return Relation.Possible;
            return Covers(other)?Relation.Collection:Relation.Episode;
        }
        if(Numbered&&other.Numbered&&!Supplement)
        {
            if(!SameScale(other))return Relation.Possible;
            if(EpisodeKey!=other.EpisodeKey)return Relation.Episode;
            return DifferentContents(other)?Relation.Possible:Relation.Edition;
        }
        if(!other.Numbered)
            return !Numbered&&!Supplement&&exact&&!DifferentContents(other)?Relation.Edition:Relation.Possible;
        if(other.Part!.Number==1&&!Numbered&&!Supplement)return Relation.Possible;
        return Relation.Episode;
    }
}
