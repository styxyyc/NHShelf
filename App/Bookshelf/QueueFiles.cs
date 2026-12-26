using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace NativeShelf.Bookshelf;

// File identity is independent of the current naming preferences. The suffix
// travels with the CBZ if the library is moved or restored from a backup.
internal static class QueueFiles
{
    static readonly Regex Archive = new(@"^(?:(?<id>[0-9]{1,10}) - (?<name>.+)|(?<name>\[[^\[\]]+\] .+) \[NH-(?<id>[1-9][0-9]{0,9})\])$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    internal static bool Identify(string file, out int id, out string title)
    {
        id = 0; title = "";
        if (!Path.GetExtension(file).Equals(".cbz", StringComparison.OrdinalIgnoreCase)) return false;
        var match = Archive.Match(Path.GetFileNameWithoutExtension(file));
        if (!match.Success || !int.TryParse(match.Groups["id"].Value, out id) || id < 1) return false;
        title = match.Groups["name"].Value;
        return true;
    }

    internal static string? Find(string folder, int id)
    {
        if (!Directory.Exists(folder)) return null;
        return Directory.EnumerateFiles(folder, id + " - *.cbz")
            .Concat(Directory.EnumerateFiles(folder, $"* [NH-{id}].cbz"))
            .FirstOrDefault(f => Identify(f, out int found, out _) && found == id && new FileInfo(f).Length > 22);
    }

    internal static string SavedAuthor(string? file, int id)
    {
        if (string.IsNullOrEmpty(file) || !Path.GetFileName(file).StartsWith('[') ||
            !Identify(file, out int found, out string label) || found != id) return "";
        string name = label[1..label.IndexOf(']')];
        return name.EndsWith('…') || !QueueTitle.IsCredit(name) ? "" : name;
    }

    static string Sanitize(string value, bool byline = false)
    {
        string text = QueueTitle.Clean(value);
        const string invalid = @"<>:""/\|?*";
        const string replacements = "＜＞：＂／＼｜？＊";
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            int n = invalid.IndexOf(c);
            builder.Append(n >= 0 ? replacements[n] : byline && c == '[' ? '（' : byline && c == ']' ? '）' : c);
        }
        return builder.ToString().TrimEnd(' ', '.');
    }
    static string Limit(string text, int budget)
    {
        if (text.Length <= budget) return text;
        var starts = StringInfo.ParseCombiningCharacters(text);
        int n = Array.FindLastIndex(starts, i => i < budget);
        return text[..starts[Math.Max(0, n)]].TrimEnd(' ', '.') + "…";
    }

    internal static string Smart(string folder, int id, QueueName book)
    {
        string tail = $" [NH-{id}].cbz";
        int budget = Math.Clamp(255 - folder.Length - tail.Length - 1, 64, 180);
        string author = Limit(Sanitize(book.Author, true), budget / 3);
        if (author.Length == 0) author = QueueNames.Unknown;
        string prefix = $"[{author}] ";
        string series = Sanitize(book.Series), part = Sanitize(book.Part?.Label ?? ""), work = Sanitize(book.Work);
        if (part.Length > 0)
        {
            int room = budget - prefix.Length - part.Length - 2;
            prefix += Limit(series, work.Length == 0 ? room : Math.Max(8, room * 2 / 3)) + " " + part;
            if (work.Length > 0) prefix += " ";
        }
        else if (work.Length == 0) work = "作品";
        return Path.Combine(folder, prefix + Limit(work, Math.Max(1, budget - prefix.Length)) + tail);
    }

    // An incomplete file or a directory at the target must never be replaced.
    // The ID stays at the same end of either naming scheme even in this case.
    internal static string Available(string path, int id)
    {
        string tail = $" [NH-{id}].cbz";
        if (!path.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) tail = ".cbz";
        string candidate = path;
        for (int n = 2; Path.Exists(candidate); n++) candidate = path[..^tail.Length] + $" ({n})" + tail;
        return candidate;
    }
}

partial class Library
{
    internal NamingOptions Naming => ReaderState.Naming ??= new();
    internal bool SmartNames => Naming.Smart ?? (string.IsNullOrWhiteSpace(FilenamePattern) || FilenamePattern == "{id} - {title}");
    internal bool AutoOrder => (Naming.Sort ?? SmartNames) && !Naming.ManualOrder;
    // Only 5.x writes row 3. When 4.5 writes row 1, a changed sequence means
    // the user may have prioritized an item. Do not sort these tasks silently.
    string? QueueStamp() => Queue.Count == 0 ? null :
        Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Queue))));

    void PreserveExistingQueue()
    {
        ReaderState ??= new();
        if (Queue.Count > 0 && ReaderState.QueueStamp != QueueStamp()) Naming.ManualOrder = true;
        if (Queue.Count == 0 && ReaderState.Naming != null) Naming.ManualOrder = false;
    }

    internal bool FreezeNames
    {
        get;
        set { field = value; if (!value) frozenNames = null; }
    }
    QueueNames.Cache? nameCache;
    Dictionary<int, QueueName>? frozenNames;

    internal bool PlanQueue(bool sort = true)
    {
        if (FreezeNames) return false;
        frozenNames = null;
        if (Queue.Count == 0 || !SmartNames && !AutoOrder) { nameCache = null; return false; }
        (nameCache ??= new()).Update(this, Queue);
        if (!sort || !AutoOrder || Queue.Count < 2) return false;
        var order = nameCache.Order;
        if (Queue.SequenceEqual(order)) return false;
        Queue = [.. order];
        return true;
    }

    internal QueueName NameFor(int id, string fallback = "")
    {
        nameCache ??= new();
        if (!(frozenNames ?? nameCache.Names).TryGetValue(id, out var name))
        {
            if (FreezeNames) frozenNames ??= new(nameCache.Names);
            nameCache.Update(this, Queue.Append(id));
            if (FreezeNames)
                foreach (var pair in nameCache.Names) frozenNames!.TryAdd(pair.Key, pair.Value);
            name = nameCache.Names[id];
        }
        if (name.Work == "作品" && name.Part == null && !string.IsNullOrWhiteSpace(fallback) && fallback != "作品 #" + id)
            return name with { Work = fallback };
        return name;
    }

    internal void MoveInQueue(int id, int index)
    {
        Queue.Remove(id);
        Queue.Insert(Math.Clamp(index, 0, Queue.Count), id);
        Naming.ManualOrder = true;
    }

    internal void LateTitle(int id)
    {
        if (!SmartNames || nameCache == null || !(frozenNames ?? nameCache.Names).TryGetValue(id, out var before)) return;
        if (!FreezeNames || before.Author == QueueNames.Unknown || before.Work == "作品")
        {
            if (FreezeNames) frozenNames ??= new(nameCache.Names);
            nameCache.Update(this, Queue.Append(id));
            if (FreezeNames) frozenNames![id] = nameCache.Names[id];
        }
    }
}
