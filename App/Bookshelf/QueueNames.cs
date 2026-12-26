using System.Globalization;
using static NativeShelf.Bookshelf.QueueTitle;

namespace NativeShelf.Bookshelf;

internal sealed record QueueName(string Author, string Series, Issue? Part, string Work, bool Inferred = false)
{
    internal string Display => $"[{Author}] " + string.Join(" ", new[] { Series, Part?.Label, Work }.Where(s => !string.IsNullOrWhiteSpace(s)));
    internal string SortBy => Series.Length > 0 ? Series : Work;
}

// A correction to one field must not discard the other languages or credits.
// Old, fully specified overrides are still read as complete corrections.
internal sealed record QueueEdit(string Author, string Series, string Part, string Work,
    bool AutomaticAuthor = false, bool AutomaticSeries = false, bool AutomaticWork = false);

internal sealed class NamingOptions
{
    // An existing custom template is a deliberate choice in 4.x. Null means
    // automatic for the stock template and compatible for a custom template.
    public bool? Smart { get; set; }
    public bool? Sort { get; set; }
    public bool ManualOrder { get; set; }
    public bool ChineseFirst { get; set; }
    public bool HistoryByName { get; set; }
    public Dictionary<string, string> Aliases { get; set; } = [];
    public Dictionary<int, QueueEdit> Edits { get; set; } = [];
}

internal static class QueueNames
{
    internal const string Unknown = "佚名";
    internal static readonly StringComparer Natural = StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"),
        CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    internal static int[] Order(IEnumerable<int> ids, IReadOnlyDictionary<int, QueueName> plan) =>
        ids.OrderBy(id => plan[id].Author == Unknown)
           .ThenBy(id => plan[id].Author, Natural)
           .ThenBy(id => plan[id].SortBy, Natural)
           .ThenBy(id => plan[id].Part?.Number ?? -1)
           .ThenBy(id => plan[id].Part?.Label, Natural)
           .ThenBy(id => plan[id].Work, Natural)
           .ThenBy(id => id).ToArray();

    // Repaints, status changes and scrolling do not change a title. Only keep
    // parsed inputs for the pending queue and download history, never the entire
    // browsing catalog. Compare just the metadata that can influence a name.
    internal sealed class Cache
    {
        static readonly string[] types = ["artist", "group", "circle", "parody"];
        sealed class Entry(Library db, Manga item, Dictionary<string,string> aliases, string? savedAs)
        {
            readonly string title = item.Title, jp = item.JP, pretty = item.Pretty;
            readonly string[][] tags = types.Select(k => item.Tags.GetValueOrDefault(k, []).ToArray()).ToArray();
            readonly (int Id, LabelData? Tag)[] labels = item.TagIds.Select(n => (n, (LabelData?)db.Labels.GetValueOrDefault(n))).ToArray();
            readonly QueueEdit? edit = db.Naming.Edits.GetValueOrDefault(item.Id);
            internal readonly Source Source = new(db, item, db.Naming, aliases, savedAs);
            internal bool Same(Library library, Manga book, string? file)
            {
                if (file != savedAs || book.Title != title || book.JP != jp || book.Pretty != pretty || labels.Length != book.TagIds.Length ||
                    edit != library.Naming.Edits.GetValueOrDefault(book.Id)) return false;
                for (int i=0; i<types.Length; i++)
                    if (!tags[i].AsSpan().SequenceEqual(book.Tags.GetValueOrDefault(types[i], []))) return false;
                for (int i=0; i<labels.Length; i++)
                    if (labels[i].Id != book.TagIds[i] || labels[i].Tag != library.Labels.GetValueOrDefault(book.TagIds[i])) return false;
                return true;
            }
        }
        readonly Dictionary<int,Entry> entries = [];
        Dictionary<string,string> spellings = [], aliases = [];
        bool chinese;
        internal Dictionary<int,QueueName> Names { get; private set; } = [];
        internal int[] Order { get; private set; } = [];
        internal void Update(Library db, IEnumerable<int> ids)
        {
            var options = db.Naming;
            var wanted = ids.ToHashSet();
            bool changed = !wanted.SetEquals(Names.Keys);
            if (chinese != options.ChineseFirst || !spellings.SequenceEqual(options.Aliases))
            {
                chinese = options.ChineseFirst;
                spellings = new(options.Aliases);
                aliases = spellings.GroupBy(p => Fold(p.Key)).ToDictionary(g => g.Key, g => g.First().Value);
                entries.Clear(); changed = true;
            }
            var all = new Dictionary<int,string?>(wanted.Count + db.History.Count);
            foreach (int id in wanted) all.Add(id, null);
            if (wanted.Count != 0)
                foreach (var h in db.History) if (db.Items.ContainsKey(h.Id)) all.TryAdd(h.Id, h.Filename);
            foreach (var (id, file) in all)
            {
                var item = db.Items.GetValueOrDefault(id) ?? new Manga { Id = id };
                if (entries.TryGetValue(id, out var prior) && prior.Same(db, item, file)) continue;
                entries[id] = new(db, item, aliases, file); changed = true;
            }
            if (entries.Count > all.Count)
            {
                foreach (int id in entries.Keys.Where(id => !all.ContainsKey(id)).ToArray()) entries.Remove(id);
                changed = true;
            }
            if (!changed) return;
            Names = Resolve(wanted, entries.Values.Select(e => e.Source).ToArray(), options);
            Order = QueueNames.Order(wanted, Names);
        }
    }

    static Dictionary<int, QueueName> Resolve(HashSet<int> wanted, Source[] books, NamingOptions options)
    {
        var result = new Dictionary<int, QueueName>();
        var shared = IdentifyAuthors(books);
        MatchSpellingVariants(books);
        if (options.Aliases.Count > 0) ApplyAliases(books);

        foreach (var author in books.GroupBy(b => b.Identity))
        {
            if (!author.Any(b => wanted.Contains(b.Id))) continue;
            string name = PreferredAuthor(author, shared);
            ResolveSeries(author.ToArray(), name, options, result);
            foreach (var b in author)
            {
                if (!options.Edits.TryGetValue(b.Id, out var edit)) continue;
                var item = result[b.Id];
                string byline = edit.AutomaticAuthor ? item.Author : Clean(edit.Author);
                if (!edit.AutomaticSeries)
                    result[b.Id] = new(byline, b.Primary.Heading, b.Part, b.Primary.Subtitle);
                else
                {
                    string work = edit.AutomaticWork ? item.Work : Clean(edit.Work);
                    result[b.Id] = item with { Author = byline, Work = work.Length == 0 && item.Part == null ? item.Work : work };
                }
            }
        }
        foreach (int id in result.Keys.Where(id => !wanted.Contains(id)).ToArray()) result.Remove(id);
        return result;
    }

    sealed class Source
    {
        internal readonly int Id;
        internal readonly List<TitleForm> Forms = [];
        internal readonly string Artist, TagIdentity, SingleArtist, SavedAuthor;
        internal readonly string[] Names;
        internal readonly bool UserAuthor, Edited;
        internal string Identity = "";
        internal readonly Issue? Part;
        internal TitleForm Primary => Forms[0];

        internal Source(Library db, Manga m, NamingOptions prefs, Dictionary<string, string> aliases, string? savedAs)
        {
            Id = m.Id;
            var labels = m.TagIds.Where(db.Labels.ContainsKey).Select(n => (Id: n, Tag: db.Labels[n])).ToArray();
            string[] Tags(string type)
            {
                var direct = m.Tags.GetValueOrDefault(type, []);
                return (direct.Length > 0 ? direct : labels.Where(x => x.Tag.Type == type).Select(x => x.Tag.Name))
                    .Select(Clean).Where(x => x.Length > 0).DistinctBy(Fold).OrderBy(Fold, StringComparer.Ordinal).ToArray();
            }
            var artists = Tags("artist").Where(IsCredit).ToArray();
            var group = Tags("group").Concat(Tags("circle")).FirstOrDefault(IsCredit) ?? "";
            var artistIds = labels.Where(x => x.Tag.Type == "artist" && IsCredit(x.Tag.Name)).Select(x => x.Id).Distinct().Order().ToArray();
            TagIdentity = artistIds.Length == artists.Length && artistIds.Length > 0 ? "tag:" + string.Join(",", artistIds) : "";
            var credits = new List<string>();
            try
            {
                var parodies = Tags("parody");
                // A romanized original alone should not outrank an English title.
                Extract(m.JP, true, parodies, credits, Forms);
                int originals = Forms.Count;
                Extract(m.Title, false, parodies, credits, Forms);
                Extract(m.Pretty, false, parodies, credits, Forms);
                if (originals > 0 && Forms.Count > originals && Forms.Take(originals).All(f => !HasNativeText(f.Text)))
                    Forms = [.. Forms.Skip(originals), .. Forms.Take(originals)];
            }
            catch (RegexMatchTimeoutException) { /* Keep the best intact form, or fall back below. */ }
            if (Forms.Count == 0)
            {
                string fallback = new[] { m.JP, m.Title, m.Pretty }.Select(Clean).FirstOrDefault(t => t.Length > 0) ?? "作品";
                Forms.Add(new(fallback, TitleLanguage.Other, fallback, "", null));
            }
            Forms = Forms.OrderBy(f => Rank(f.Language, prefs)).ToList();
            Part = Forms.Select(f => f.Issue).Where(p => p != null).OrderBy(p => p!.Tentative).FirstOrDefault();
            if (Part == null)
                foreach (var f in Forms.Where(f => f.Subtitle.Length > 0).ToArray())
                    Forms.Add(new(f.Text, f.Language, f.Text, "", null));
            // Some original titles omit the marker present in the translated
            // title. Carry the number across fields of this same book only.
            if (Part != null && Forms.Count > 1)
            {
                var numbered = Forms.First(f => f.Issue == Part);
                for (int i = 0; i < Forms.Count; i++)
                {
                    var f = Forms[i];
                    if (f.Issue != null || !HasNativeText(f.Text) || f.Language == numbered.Language) continue;
                    if (f.Subtitle.Length > 0 || numbered.Subtitle.Length == 0 || f.Key == numbered.Key)
                        Forms[i] = f with { Issue = Part };
                }
            }
            // A circle is a fallback, never a bridge between its individual members.
            if (group.Length > 0) credits.RemoveAll(c => Fold(c) == Fold(group));
            var tag = string.Join("、", artists);
            SingleArtist = artists.Length == 1 ? tag : "";
            Artist = tag.Length > 0 ? tag : credits.FirstOrDefault() ?? group;
            if (artists.Length == 1 && !HasNativeText(tag) && credits.FirstOrDefault(HasNativeText) is { } native)
                Artist = native;
            Names = artists.Length > 1 ? ["team:" + string.Join("/", artists.Select(Fold))] :
                new[] { tag }.Concat(credits).Append(Artist).Select(Fold).Where(k => k.Length > 0).Distinct().ToArray();

            if (prefs.Edits.TryGetValue(Id, out var edit))
            {
                Edited = !edit.AutomaticSeries;
                if (Edited)
                {
                    string series = Clean(edit.Series), subtitle = Clean(edit.Work);
                    Part = series.Length > 0 ? ManualIssue(edit.Part) : null;
                    Forms = [new(subtitle, TitleLanguage.Other, series, subtitle, Part)];
                }
                // Changing only a subtitle must not remove this book's original
                // byline or artist ID from the group's canonical spelling vote.
                if (!edit.AutomaticAuthor && !string.IsNullOrWhiteSpace(edit.Author) && !Names.Contains(Fold(edit.Author)))
                {
                    Artist = Clean(edit.Author); UserAuthor = true;
                    Names = IsCredit(Artist) ? [Fold(Artist)] : []; TagIdentity = "";
                }
            }
            if (!UserAuthor)
            {
                foreach (var key in Names)
                    if (aliases.TryGetValue(key, out string? alias) && IsCredit(alias))
                    { Artist = Clean(alias); UserAuthor = true; Alias = Fold(Artist); break; }
            }
            // Prefer the existing spelling for later installments, provided
            // the archive matches both this ID and a known author spelling.
            string saved = QueueFiles.SavedAuthor(savedAs, Id);
            SavedAuthor = saved.Length > 0 && Names.Contains(Fold(saved)) ? saved : "";
        }
        internal readonly string Alias = "";
    }

    // A one-letter transcription error needs independent corroboration:
    // a matching series and different issues, no conflicting artist IDs and
    // one unambiguous candidate in both directions. Never join short names.
    static void MatchSpellingVariants(Source[] books)
    {
        if (books.Length < 2) return;
        var candidates = new Dictionary<string, HashSet<string>>();
        var titles = books.Where(b => !b.UserAuthor && b.Names.Length > 0 &&
                b.Names[0].Length is >= 7 and <= 48 && b.Names[0].All(char.IsAsciiLetter))
            .SelectMany(b => b.Forms.Where(f => f.Key.Length >= 4 && f.Issue?.Extra != true).Select(f => (f.Key, Book: b)))
            .GroupBy(p => p.Key);
        foreach (var title in titles)
        {
            var variants = title.GroupBy(p => p.Book.Identity).Take(13).ToArray();
            if (variants.Length is < 2 or > 12) continue;
            for (int i = 0; i < variants.Length - 1; i++)
                for (int j = i + 1; j < variants.Length; j++)
                {
                    var left = variants[i].First().Book;
                    var right = variants[j].First().Book;
                    if (left.Identity.StartsWith("tag:") && right.Identity.StartsWith("tag:")) continue;
                    if (!Near(left.Names[0], right.Names[0])) continue;
                    var parts = variants[i].Concat(variants[j]).Select(x => x.Book.Part?.Number).Distinct().Take(2).ToArray();
                    if (parts.Length < 2 || !parts.Any(x => x >= 2)) continue;
                    Add(left.Identity, right.Identity);
                    Add(right.Identity, left.Identity);
                }
        }
        foreach (var book in books)
            if (candidates.TryGetValue(book.Identity, out var hits) && hits.Count == 1)
            {
                var other = hits.First();
                if (candidates[other].Count == 1 && string.CompareOrdinal(other, book.Identity) < 0) book.Identity = other;
            }
        void Add(string key, string value)
        {
            if (!candidates.TryGetValue(key, out var hits)) candidates[key] = hits = [];
            hits.Add(value);
        }
        static bool Near(string a, string b)
        {
            if (a.Length > b.Length) (a, b) = (b, a);
            if (b.Length - a.Length > 1 || !a.AsSpan(0, 2).SequenceEqual(b.AsSpan(0, 2))) return false;
            int i = 2;
            while (i < a.Length && a[i] == b[i]) i++;
            if (a.Length != b.Length) return a.AsSpan(i).SequenceEqual(b.AsSpan(i + 1));
            return i < a.Length && (a.AsSpan(i + 1).SequenceEqual(b.AsSpan(i + 1)) ||
                i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && a.AsSpan(i + 2).SequenceEqual(b.AsSpan(i + 2)));
        }
    }

    // Only a unique credit can bridge two spellings. In particular, a common
    // byline must not collapse separate artist IDs or a collaboration.
    static HashSet<string> IdentifyAuthors(Source[] books)
    {
        var tagged = new Dictionary<string, string>();
        var owners = new Dictionary<string, string>();
        var shared = new HashSet<string>();
        foreach (var b in books.Where(b => b.TagIdentity != ""))
            foreach (string key in b.Names)
                tagged[key] = tagged.TryGetValue(key, out var prior) && prior != b.TagIdentity ? "" : b.TagIdentity;
        // A circle or publisher often appears in the same brackets as a
        // byline. Do not use it to join different known individual artists.
        foreach (var b in books.Where(b => b.SingleArtist.Length > 0 && b.Names.Length > 0))
        {
            string? known = tagged.GetValueOrDefault(b.Names[0]);
            string owner = b.TagIdentity.Length > 0 ? b.TagIdentity : string.IsNullOrEmpty(known) ? b.Names[0] : known;
            foreach (string key in b.Names)
            {
                if (!owners.TryAdd(key, owner) && owners[key] != owner)
                    shared.Add(key);
            }
        }
        var labels = new Equivalence();
        foreach (var b in books.Where(b => b.TagIdentity == "" && b.Names.Length > 1))
        {
            var links = b.Names.Where(k => !tagged.ContainsKey(k) && !shared.Contains(k)).ToArray();
            labels.Connect(links);
        }
        foreach (var b in books)
        {
            var matches = b.Names.Where(n => !shared.Contains(n)).Select(n => tagged.GetValueOrDefault(n)).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToArray();
            b.Identity = b.TagIdentity.Length > 0 ? b.TagIdentity :
                matches.Length == 1 ? matches[0]! :
                b.Names.Length > 0 ? "name:" + labels.Root(b.Names[0]) : "unknown:" + b.Id;
        }
        return shared;
    }

    // Resolve rules once per artist identity so that a one-off spelling in
    // the alias list also covers other books carrying the same artist ID.
    static void ApplyAliases(Source[] books)
    {
        var targets = books.Select(b => b.Alias).Where(s => s.Length > 0).ToHashSet();
        if (targets.Count == 0) return;
        var groups = books.GroupBy(b => b.Identity).ToArray();
        var destinations = groups.SelectMany(g => g.SelectMany(b => b.Names).Where(targets.Contains).Distinct()
                .Select(key => (Key: key, Artist: g.Key)))
            .GroupBy(p => p.Key).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Artist);
        foreach (var group in groups)
        {
            var rules = group.Select(b => b.Alias).Where(s => s.Length > 0).Distinct().ToArray();
            if (rules.Length > 1) continue;
            string? target = rules.FirstOrDefault() ?? group.SelectMany(b => b.Names)
                .FirstOrDefault(n => destinations.GetValueOrDefault(n) == group.Key);
            if (target != null)
                foreach (var book in group) book.Identity = "alias:" + target;
        }
    }

    static string PreferredAuthor(IEnumerable<Source> author, HashSet<string> shared)
    {
        var votes = author.Select(b =>
        {
            if (b.Alias.Length > 0) return (Priority: 2, Artist: b.Artist);
            if (b.SavedAuthor.Length > 0 && !shared.Contains(Fold(b.SavedAuthor))) return (Priority: 1, Artist: b.SavedAuthor);
            string artist = shared.Count > 0 && !b.UserAuthor && b.SingleArtist.Length > 0 && shared.Contains(Fold(b.Artist))
                ? b.SingleArtist : b.Artist;
            return (Priority: 0, Artist: artist);
        }).ToArray();
        var top = votes.OrderByDescending(b => b.Priority).ThenByDescending(b => HasNativeText(b.Artist)).First();
        if (top.Artist.Length == 0) return Unknown;
        return votes.Where(b => b.Priority == top.Priority && HasNativeText(b.Artist) == HasNativeText(top.Artist))
            .GroupBy(b => b.Artist).OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Key.Any(char.IsUpper) && g.Key.Any(char.IsLower))
            .ThenBy(g => g.Key.Length).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
    }

    // Bilingual listings supply the mapping between series titles. This
    // structure is scoped to a single author and never changes catalog tags.
    sealed class Equivalence
    {
        readonly Dictionary<string, string> parent = [];
        internal string Root(string key)
        {
            while (parent.TryGetValue(key, out var next) && next != key)
                key = parent[key] = parent[next];
            return key;
        }
        internal void Connect(IEnumerable<string> names)
        {
            string? root = null;
            foreach (string name in names.Where(n => n.Length > 0))
            {
                string key = Root(name);
                root ??= key;
                parent[key] = root;
            }
        }
        internal bool Contains(string key) => parent.ContainsKey(key);
    }

    static int Rank(TitleLanguage language, NamingOptions options) => language switch
    {
        TitleLanguage.Japanese => options.ChineseFirst ? 1 : 0,
        TitleLanguage.Chinese => options.ChineseFirst ? 0 : 1,
        TitleLanguage.English => 2,
        _ => 3
    };

    static void ResolveSeries(Source[] books, string author, NamingOptions options, Dictionary<int, QueueName> names)
    {
        var links = new Equivalence();
        foreach (var b in books)
        {
            names[b.Id] = new(author, "", null, b.Primary.Text);
            if (b.Part == null) continue;
            links.Connect(b.Forms.Where(f => f.Issue?.Number == b.Part.Number).Select(f => f.Key));
        }
        var collections = new Dictionary<string, List<Source>>();
        foreach (var b in books)
        {
            if (b.Edited && b.Part == null) continue;
            var roots = b.Forms.Where(f => f.Issue?.Number == b.Part?.Number && links.Contains(f.Key))
                .Select(f => links.Root(f.Key)).Distinct().ToArray();
            if (roots.Length != 1) continue;
            if (!collections.TryGetValue(roots[0], out var group)) collections[roots[0]] = group = [];
            group.Add(b);
        }
        foreach (var (key, group) in collections)
        {
            var numbered = group.Where(b => b.Part != null).ToArray();
            var unnumbered = group.Where(b => b.Part == null).ToArray();
            if (numbered.Length == 0) continue;
            bool first = unnumbered.Length == 1 && numbered.Any(b => b.Part is { Number: >= 2, Extra: false } &&
                    char.IsAsciiDigit(b.Part.Label[0])) && !numbered.Any(b => b.Part!.Number == 1);
            bool corroborated = first || numbered.Select(b => b.Part!.Number).Distinct().Count() > 1;
            // Bare digits may belong to a standalone title. Require another
            // matching entry, unlike explicit 第…話, Vol., Chapter, etc.
            var members = group.Where(b => b.Part == null ? first : !b.Part.Tentative || corroborated).ToArray();
            if (members.Length == 0) continue;
            bool Match(TitleForm f) => links.Contains(f.Key) && links.Root(f.Key) == key;
            bool Suitable(Source b, TitleForm f) =>
                f.Issue?.Number == b.Part?.Number && (Match(f) ||
                    b.Part == null && HasNativeText(f.Text) && !b.Forms.Any(other => Match(other) && HasNativeText(other.Text)));
            var canonical = members.SelectMany(b => b.Forms.Where(f => Suitable(b, f))
                    .DistinctBy(f => (f.Language, f.Heading)).Select(f => (Book: b, Form: f)))
                .GroupBy(x => (x.Form.Language, x.Form.Heading))
                .OrderByDescending(g => g.Any(x => !x.Book.Edited))
                .ThenByDescending(g => g.Key.Language is TitleLanguage.Japanese or TitleLanguage.Chinese)
                .ThenByDescending(g => g.Count()).ThenBy(g => Rank(g.Key.Language, options))
                .ThenByDescending(g => g.Count(x => x.Book.Primary == x.Form))
                .ThenBy(g => g.Key.Heading, StringComparer.Ordinal).First().Key;
            foreach (var b in members)
            {
                var form = b.Forms.Where(f => Suitable(b, f))
                    .OrderByDescending(f => f.Language == canonical.Language)
                    .ThenByDescending(f => f.Heading == canonical.Heading)
                    .ThenByDescending(f => f.Subtitle.Length > 0).First();
                string work = form.Subtitle;
                if (form.Language == TitleLanguage.English && work.Length > 0 && b.Primary.Issue == null && HasNativeText(b.Primary.Text))
                    work = b.Primary.Text;
                if (Fold(work) == Fold(canonical.Heading)) work = "";
                names[b.Id] = new(author, canonical.Heading, b.Part ?? Issue.First, work, b.Part == null);
            }
        }
    }
}
