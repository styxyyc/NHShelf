using System.Text;
using Api = NativeShelf.Core;

namespace Shelf.Library;

internal sealed record EditionCandidate(LibraryEntry Entry, string Language);
internal sealed record EditionSuggestion(string OriginalTitle, EditionCandidate[] Candidates);

// Pure snapshot comparison. An existing manual group is never split or extended.
internal static class EditionSuggestions
{
    // Compare complete aliases, including punctuation, issue numbers, subtitles and extras.
    // Only remove a terminal language label when corroborated by the actual language tag.
    static string Title(string text, string language)
    {
        string value = (text ?? "").Normalize(NormalizationForm.FormKC).Trim();
        int start = value.LastIndexOf('[');
        if (start >= 0 && value.EndsWith(']') &&
            Api.PublicationLanguage.Canonical(value[(start+1)..^1]) == language)
            value = value[..start].TrimEnd();
        return value;
    }

    static string Language(Api.Tag[] tags)
    {
        var names = Api.PublicationLanguage.Names(tags).ToArray();
        var codes = Api.PublicationLanguage.Codes(names);
        if (codes.Length != 1 || names.Any(n => string.IsNullOrWhiteSpace(n) ||
            (Api.PublicationLanguage.Canonical(n) == "" &&
             !n.Trim().Equals("translated", StringComparison.OrdinalIgnoreCase)))) return null;
        // Unknown, multi-language and textless labels cannot establish a translation.
        return codes[0] switch {
            "japanese" or "chinese" or "english" or "korean" or "french" or "spanish" or
            "portuguese" or "russian" or "italian" or "german" or "thai" or "vietnamese" or
            "indonesian" or "polish" or "dutch" or "ukrainian" or "hebrew" or "arabic" or
            "sanskrit" or "khmer" or "romanian" or "greek" or "turkish" or "czech" => codes[0],
            _ => null
        };
    }

    sealed record Evidence(string Original, string English, string Pretty, string Artists, int Pages);

    static Evidence Identify(LibraryEntry entry, Api.Book book, out string language)
    {
        language = null;
        if (book?.Title == null || book.Tags == null || book.Tags.Any(t => t == null) ||
            !Api.LocalBooks.ValidSiteId(entry.SiteId) || entry.SiteId != book.Id ||
            entry.Pages <= 0 || entry.Pages != book.NumPages) return null;
        language = Language(book.Tags);
        if (language == null) return null;
        var artists = book.Tags.Where(t => t.Type == "artist").ToArray();
        if (artists.Length == 0 || artists.Any(t => t.Id <= 0)) return null;
        var credits = string.Join(",", artists.Select(t => t.Id).Distinct().Order());
        string original = Title(book.Title.Japanese, language);
        string english = Title(book.Title.English, language);
        string pretty = Title(book.Title.Pretty, language);
        string work = Regex.Replace(original, @"\[[^\[\]]*\]|【[^【】]*】", "").Trim();
        if (work.Count(char.IsLetter) < 4 || work.ToLowerInvariant() is
            "unknown" or "untitled" or "collection" or "anthology" or "illustrations" or "タイトルなし")
            return null;
        // The index may have changed since the download. Reject a conflicting local title too.
        if (Title(entry.Title, language) != Title(book.Summary.EnglishTitle, language)) return null;
        return new(original, english, pretty, credits, entry.Pages);
    }

    internal static EditionSuggestion[] Find(IEnumerable<LibraryEntry[]> editions,
        IEnumerable<(string Path, Api.Book Metadata)> completed)
    {
        var byPath = completed.Where(x => !string.IsNullOrWhiteSpace(x.Path))
            .ToLookup(x => x.Path, x => x.Metadata, StringComparer.OrdinalIgnoreCase);
        var buckets = new Dictionary<Evidence,List<EditionCandidate>>();
        foreach (var group in editions)
        {
            if (group.Length != 1) continue;
            var entry = group[0];
            var sources = byPath[entry.Path];
            if (sources.Count() != 1) continue;
            var key = Identify(entry, sources.Single(), out var language);
            if (key == null) continue;
            if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = [];
            list.Add(new(entry, language));
        }
        // No arbitrary choice between rival translations or two copies of one site record.
        return buckets.Where(pair => pair.Value.Count > 1 &&
                pair.Value.DistinctBy(c => c.Language).Count() == pair.Value.Count &&
                pair.Value.DistinctBy(c => c.Entry.SiteId).Count() == pair.Value.Count &&
                pair.Value.DistinctBy(c => c.Entry.LocalKey).Count() == pair.Value.Count)
            .Select(pair => new EditionSuggestion(pair.Key.Original, pair.Value.ToArray())).ToArray();
    }
}
