using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using NativeShelf.Core;

namespace NativeChecks;

internal static partial class Program
{
    static async Task FileChecks()
    {
        var ct = CancellationToken.None;
        string root = Fresh();
        byte[] image = ReviewArt.Draw(820001, 3, true);
        static byte[] Pack(params (string name, byte[] bytes)[] files)
        {
            using var mem = new MemoryStream();
            using (var zip = new ZipArchive(mem, ZipArchiveMode.Create, true))
                foreach (var item in files)
                {
                    using var file = zip.CreateEntry(item.name, CompressionLevel.NoCompression).Open();
                    file.Write(item.bytes);
                }
            return mem.ToArray();
        }
        try
        {
            var card = new Card(123, "Names ? : with | separators / < > .", NumPages: 2);
            var bytes = Pack(("10.png", image), ("2.png", image), ("ComicInfo.xml", "<ComicInfo/>"u8.ToArray()));
            var test = Path.Combine(root, "test.cbz");
            File.WriteAllBytes(test, bytes);
            var inspected = Packages.Inspect(card, test, ct);
            Check(inspected.NumPages == 2 && inspected.Pages[0].Width == 310, "CBZ page metadata and ancillary XML");
            await Expect(() => Task.FromResult(Packages.Inspect(card with { NumPages = 3 }, test, ct)), ErrorKind.Format, "incomplete CBZ rejected");
            var bad = (byte[])bytes.Clone(); bad[92] ^= 0x88;
            File.WriteAllBytes(test, bad);
            await Expect(() => Task.FromResult(Packages.Inspect(card, test, ct)), ErrorKind.Format, "bad ZIP member CRC rejected");
            var directory = new Packages.ArchiveReader();
            var lazy = directory.Describe(card, test, ct);
            var laterPage = new Packages.PageSource(Packages.ArchiveStamp.Check(test), 2, 2);
            Check(lazy.Pages.Length==2 && directory.Read(laterPage with { Page=1 },ct).SequenceEqual(image),
                "a bad later page does not prevent reading a good first page");
            await Expect(() => Task.FromResult(directory.Read(laterPage,ct)), ErrorKind.Format, "on-demand read still rejects bad page CRC");
            try
            {
                NativeShelf.Bookshelf.Engine.VerifyArchive(test,2,ct);
                throw new Exception("bad ZIP passed explicit integrity check");
            }
            catch(InvalidDataException) { Check(true, "explicit library verification rejects bad CRC outside visible range"); }
            File.WriteAllBytes(test, Pack(("../escape.png", image), ("2.png", image)));
            await Expect(() => Task.FromResult(Packages.Inspect(card, test, ct)), ErrorKind.Format, "invalid member name rejected without extraction");
            await Expect(() => Task.FromResult(directory.Describe(card, test, ct)), ErrorKind.Format, "invalid path blocked before loading the first page");
            int grants = 0, downloads = 0;
            byte[] transfer = bytes;
            var response = new Wire((request, token) =>
            {
                if (request.RequestUri!.Host == "nhentai.net")
                {
                    if (request.Headers.Authorization?.Scheme != "Key" || request.Method != HttpMethod.Post || !request.RequestUri.Query.Contains("format=cbz")) throw new Exception("grant headers or verb");
                    grants++; return Task.FromResult(ReviewSource.Json(new Delivery("https://i1.nhentai.net/package.cbz", DateTimeOffset.UtcNow.AddSeconds(80).ToUnixTimeSeconds())));
                }
                if (request.Headers.Authorization != null) throw new Exception("authorization on package CDN");
                downloads++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(transfer) });
            });
            using var http = new Transport(response);
            var api = new Catalog(http, new Memory()); api.UseKey("sample");
            var first = await Packages.Fetch(api, card, root, _ => { }, ct);
            var second = await Packages.Fetch(api, card, root, _ => { }, ct);
            Check(File.Exists(first) && File.Exists(second) && first != second && File.ReadAllBytes(first).SequenceEqual(bytes), "distinct safe filenames, never overwrite files");
            Check(grants == 2 && downloads == 2, "signed download handoff with no credential forwarding");
            transfer = bad;
            await Expect(() => Packages.Fetch(api, card, root, _ => { }, ct), ErrorKind.Format, "bad transfer cannot become final CBZ");
            Check(Directory.GetFiles(root, "*.part").Length == 0, "temporary download removed on failure");
            using var cancel = new CancellationTokenSource();
            try { await Packages.Fetch(api, card, root, status => { if (status.Contains("校验")) cancel.Cancel(); }, cancel.Token); throw new Exception("canceled download succeeded"); }
            catch (OperationCanceledException) { Check(Directory.GetFiles(root, "*.part").Length == 0, "canceled download cleaned up"); }
            var mock = new ReviewSource { DelayMs = 20 };
            using var client = new Transport(mock);
            var catalog = new Catalog(client, new Memory());
            var pics = new Pictures(catalog, root) { MemoryLimit = 180_000 };
            const string path = "galleries/820001/thumb.png";
            var group = await Task.WhenAll(Enumerable.Range(0, 7).Select(_ => pics.Get(path, true, 160, ct)));
            Check(mock.Requests == 2 && group.All(p => p == group[0]), "concurrent decoding coalesced per path");
            await pics.Get("galleries/820002/thumb.png", true, 160, ct);
            Check(pics.HeldBytes <= pics.MemoryLimit, "LRU bitmap memory limit");
            File.WriteAllText(pics.FileFor(path), "invalid image");
            int prior = mock.Requests;
            var fixedImage = await new Pictures(catalog, root).Get(path, true, 160, ct);
            Check(mock.Requests == prior + 1 && fixedImage.IsFrozen, "corrupt image cache recovered exactly once");
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            try { await pics.Get(path, true, 160, canceled.Token); throw new Exception("unexpected canceled result"); }
            catch (OperationCanceledException) { Check(true, "canceled image skipped"); }
            pics.DiskMB = 0; pics.Prune();
            Check(pics.Size() == 0 && File.Exists(first), "image eviction leaves CBZ unchanged");
        }
        finally { Directory.Delete(root, true); }
    }
}
