using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using NativeShelf.Bookshelf;

namespace NativeChecks;

internal static partial class Program
{
    // Fixed seed and time. The digest covers all selected IDs and explanations.
    // Capture the median to reduce cold-start and GC noise.
    static void Benchmarks()
    {
        var clock = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
        var library = new Library { AutoCache = false, Covers = false };
        const int saved = 5000, candidates = 420;
        var tags = Enumerable.Range(1, 403).Select(i => $"Tag-{i:D3}").ToArray();
        var random = new Random(7202);
        for (int i = 1; i <= saved + candidates; i++)
        {
            var m = library.Item(i);
            m.Title = $"Demo Art Book {i}"; m.Pages = 26 + i % 21; m.Likes = random.Next(50000);
            m.Tags["artist"] = ["Studio " + (i % 95)];
            m.Tags["language"] = ["english"];
            m.Tags["group"] = ["Group " + (i % 16)];
            m.Tags["character"] = ["Character " + (i % 71)];
            m.Tags["tag"] = Enumerable.Range(0, i % 20 == 0 ? 76 : 13).Select(_ => tags[random.Next(tags.Length)]).ToArray();
            m.Thumbs = Enumerable.Range(1, m.Pages).Select(p => $"galleries/{i}/{p}t.webp").ToArray();
            if (i > saved) continue;
            library.Favorites.Add(i);
            if (i <= 80) library.Explore.Votes[i] = new(i % 4 == 0 ? -1 : 1, clock.AddDays(-i * 0.45));
            if (i <= 1800) library.Visits.Add(new(i, 18, m.Pages, clock.LocalDateTime.AddDays(-i)));
        }
        Console.WriteLine($"Fixed sample: {saved} favorites, {candidates} candidates, 80 explicit votes, 1800 visits");
        Proposal[] pool = Enumerable.Range(saved + 1, candidates).Select(i => new Proposal(library.Item(i), new(i % 71, i % 31, i % 131))).ToArray();
        void Measure(string name, Action test)
        {
            test(); test();
            List<double> times = [], bytes = [];
            for (int i = 0; i < 7; i++)
            {
                long count = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
                test();
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                bytes.Add((GC.GetAllocatedBytesForCurrentThread() - count) / 1048576.0);
            }
            Console.WriteLine($"{name} median {times.Order().ElementAt(3):F2} ms, {bytes.Order().ElementAt(3):F2} MiB allocated");
        }
        List<Offer>? result = null;
        Measure("Rank 20", () =>
        {
            var rank = new DiscoveryRanker(library, Feed.Favorites, 0, pool.Select(p => p.Book), clock, 0, adaptive:false);
            result = rank.Rank(pool, 20);
        });
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(result)));
        Console.WriteLine("Rank digest " + digest);
        Check(digest == "17B9994CFC06B58120DFFDFE670987FD09B41E88936C9C6FAB9F0E29CF9F2CBE", "same top twenty and same explanations as 4.5");
        Check(result?.Count == 20 && result.Select(o => o.Id).Distinct().Count() == 20, "fixture produces twenty unique offers");
        Measure("Adaptive rank 20", () =>
        {
            var rank = new DiscoveryRanker(library, Feed.Favorites, 0, pool.Select(p => p.Book), clock, 0);
            result = rank.Rank(pool, 20);
        });
        var folder = Fresh();
        try
        {
            library.Folder = folder;
            library.Save(folder);
            int page = 0;
            Measure("Persist one reading change", () =>
            {
                library.Visits[0] = library.Visits[0] with { Page = ++page };
                library.SaveChanges(folder, [1]);
            });
            var reopened = Library.Load(folder);
            Check(reopened.Items.Count == saved + candidates && reopened.Visits[0].Page == page && reopened.Favorites.SequenceEqual(library.Favorites), "round trip of large library");
        }
        finally { Directory.Delete(folder, true); }
    }
}
