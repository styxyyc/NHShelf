using NativeShelf.Core;

namespace Shelf.Library;

internal readonly record struct EditionReading(int Current, int Furthest, int Total)
{
    internal bool Finished => Total > 0 && Math.Max(Current, Furthest) >= Total;
}

internal sealed record SmartItem(string Id, string Title, string Author, string Language, int Pages,
    int Current, int Furthest, bool Finished, bool Multi);

internal sealed record SmartRule(string State = "all", string Query = "", string Language = "",
    int MinPages = 0, bool MultiOnly = false);

internal static class SmartRules
{
    internal static string[] Filter(SmartItem[] items, SmartRule rule)
    {
        if (!RustCore.Available) throw new InvalidOperationException("智能书架需要已验证的 Rust 核心。");
        return RustCore.Discovery<string[]>(new {
            op = "smart",
            items = items.Select(i => new {
                id = i.Id, title = i.Title ?? "", author = i.Author ?? "", language = i.Language ?? "",
                pages = i.Pages, current = i.Current, furthest = i.Furthest, finished = i.Finished, multi = i.Multi
            }),
            rule = new {
                state = rule.State, query = rule.Query ?? "", language = rule.Language ?? "",
                minPages = rule.MinPages, multiOnly = rule.MultiOnly
            }
        });
    }
}
