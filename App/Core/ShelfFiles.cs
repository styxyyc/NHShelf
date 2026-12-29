#nullable disable
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NativeShelf.Core;

internal static class ShelfFiles
{
    const string Dll = "nhshelf_core";
    [DllImport(Dll)] static extern nint nh_exchange(byte[] local, nuint n, byte[] incoming, nuint m,
        [MarshalAs(UnmanagedType.I1)] bool delta);
    [DllImport(Dll)] static extern void nh_text_free(nint text);

    static JsonNode Merge(JsonNode local, JsonNode incoming, bool delta)
    {
        var a = JsonSerializer.SerializeToUtf8Bytes(local);
        var b = JsonSerializer.SerializeToUtf8Bytes(incoming);
        var text = nh_exchange(a, (nuint)a.Length, b, (nuint)b.Length, delta);
        if (text == 0) throw new InvalidDataException("Invalid exchange record, version or profile");
        try { return JsonNode.Parse(Marshal.PtrToStringUTF8(text)); }
        finally { nh_text_free(text); }
    }

    static JsonObject Empty(string profile) => new() {
        ["version"] = 1, ["profile"] = profile, ["records"] = new JsonArray()
    };

    // Read a full Windows snapshot, never the live database. Only project public identities
    // and explicit shelf fields. Use the previous export from THIS device for removals.
    static JsonNode Capture(JsonNode snapshot, string profile, string device, JsonNode prior)
    {
        var items = snapshot["Items"].AsObject();
        var visits = snapshot["Visits"].AsArray().Where(v => (int)v["Page"] > 0)
            .ToDictionary(v => (int)v["Id"]);
        var favorites = snapshot["Favorites"].AsArray().Select(v => (int)v).ToHashSet();
        var reader = snapshot["ReaderState"];
        var result = Empty(profile);
        var changes = result["records"].AsArray();
        var old = Merge(Empty(profile), prior, false)["records"].AsArray()
            .ToDictionary(r => ((string)r["work"], (string)r["edition"], (string)r["field"]));
        foreach (var (key, item) in items) {
            int id = (int)item["Id"];
            if (Identity(item,reader,key) is not {} identity) continue;
            var (work,edition)=identity;
            int count = (int?)item["Pages"] ?? 0;
            void Set(string field, string version, JsonNode value) {
                old.TryGetValue((work,version,field), out var previous);
                if (JsonNode.DeepEquals(previous?["value"], value)) return;
                changes.Add(new JsonObject {
                    ["work"]=work, ["edition"]=version, ["field"]=field, ["device"]=device,
                    ["revision"]=((long?)previous?["revision"] ?? 0)+1, ["value"]=value,
                    ["extensions"]=previous?["extensions"]?.DeepClone() ?? new JsonObject()
                });
            }
            Set("favorite","work",favorites.Contains(id) ? JsonValue.Create(true) : null);
            if (reader?["Later"] is JsonObject later) Set("later","work",later[key] != null ? JsonValue.Create(true) : null);
            if (count <= 0 || edition==null) continue;
            JsonNode position = null;
            if (visits.TryGetValue(id, out var visit)) {
                if ((int)visit["Total"] != count) continue;
                var page = (int)visit["Page"];
                position = new JsonObject { ["page"]=page, ["total"]=count,
                    ["furthest"]=Math.Max(page,(int?)visit["Furthest"] ?? page) };
            }
            Set("reading",edition,position);
        }
        return Merge(prior,result,false);
    }

    static (string Work,string Edition)? Identity(JsonNode item, JsonNode reader, string key)
    {
        int id = (int)item["Id"];
        if (id.ToString() != key || id <= 0) throw new InvalidDataException("Invalid item ID");
        string signature = (string)reader?["Opened"]?[key]?["Signature"];
        if (signature?.Length != 64 || !signature.All(char.IsAsciiHexDigit)) signature = null;
        if (id > 999999999 && signature == null) return null;
        var work = id <= 999999999 ? $"site-{id}" : $"copy-{signature}";
        int count = (int?)item["Pages"] ?? 0;
        return (work,signature ?? SiteEdition((string)item["Cover"],count));
    }

    internal static string SiteEdition(string cover,int count)
    {
        if ((cover ?? "").TrimStart('/').Split('/') is ["galleries",var code,_])
            return code.Length is >0 and <=64 && code.All(char.IsAsciiDigit) ? $"media-{code}-pages-{count}" : null;
        return $"pages-{count}";
    }

    // Apply only known identities to a new local snapshot. A portable file never
    // creates a book, grants access to a path, or initiates an online favorite.
    static JsonNode Apply(JsonNode snapshot, JsonNode packet, string profile)
    {
        var changes = Merge(Empty(profile),packet,false)["records"].AsArray()
            .ToDictionary(r => ((string)r["work"],(string)r["edition"],(string)r["field"]));
        var reader = snapshot["ReaderState"];
        var visits = snapshot["Visits"].AsArray();
        var favorites = snapshot["Favorites"].AsArray();
        var byId = visits.ToDictionary(v => (int)v["Id"]);
        var saved = favorites.ToDictionary(id => (int)id);
        foreach (var (key,item) in snapshot["Items"].AsObject()) {
            if (Identity(item,reader,key) is not {} identity) continue;
            int id = (int)item["Id"];
            if (changes.TryGetValue((identity.Work,"work","favorite"),out var fav)) {
                if (fav["value"] == null) {
                    if (saved.TryGetValue(id,out var node)) favorites.Remove(node);
                } else if (!saved.ContainsKey(id)) favorites.Add(id);
            }
            if (reader?["Later"] is JsonObject later && changes.TryGetValue((identity.Work,"work","later"),out var mark)) {
                if (mark["value"] == null) later.Remove(key);
                else if (!later.ContainsKey(key)) later[key] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
            if (!changes.TryGetValue((identity.Work,identity.Edition,"reading"),out var row)) continue;
            byId.TryGetValue(id,out var visit);
            if (row["value"] is not {} position) {
                if (visit != null) visits.Remove(visit);
                continue;
            }
            if ((int)position["total"] != (int)item["Pages"]) throw new InvalidDataException("Edition mismatch");
            if (visit == null) {
                visit = new JsonObject { ["Id"]=id, ["At"]=DateTime.Now };
                visits.Add(visit);
            }
            visit["Page"]=(int)position["page"];
            visit["Furthest"]=(int)position["furthest"];
            visit["Total"]=(int)position["total"];
        }
        return snapshot;
    }

    // Use the same combined nonce/ciphertext/tag layout as HarmonyOS Envelope.ets.
    static byte[] RecoveryKey(bool android)
    {
        var code = Environment.GetEnvironmentVariable("NHSHELF_RECOVERY_CODE")?.Trim()
            ?? throw new InvalidDataException("Missing NHSHELF_RECOVERY_CODE");
        if (android) code = code.Replace('-', '+').Replace('_', '/');
        var key = Convert.FromBase64String(code);
        if (key.Length != 32) throw new InvalidDataException("Expected a 256-bit recovery code");
        return key;
    }

    static byte[] Seal(JsonNode packet)
    {
        var clear = JsonSerializer.SerializeToUtf8Bytes(packet);
        if (clear.Length > 32 * 1024 * 1024 - 65) throw new InvalidDataException("Exchange too large");
        var key = RecoveryKey(false);
        try {
            var bytes = new byte[65 + clear.Length];
            "NHSF1"u8.CopyTo(bytes);
            SHA256.HashData(key, bytes.AsSpan(5,32));
            var nonce = bytes.AsSpan(37,12);
            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(key,16);
            aes.Encrypt(nonce,clear,bytes.AsSpan(49,clear.Length),bytes.AsSpan(bytes.Length-16));
            return bytes;
        } finally { CryptographicOperations.ZeroMemory(key); }
    }

    static JsonNode OpenPacket(Stream input, bool android)
    {
        using var data = new MemoryStream();
        input.CopyTo(data);
        var bytes = data.GetBuffer().AsSpan(0,(int)data.Length);
        var key = RecoveryKey(android);
        try {
            if (!android) {
                if (bytes.Length < 65 || !bytes.StartsWith("NHSF1"u8) ||
                    !CryptographicOperations.FixedTimeEquals(bytes.Slice(5,32),SHA256.HashData(key)))
                    throw new InvalidDataException("Invalid backup or recovery code");
                bytes = bytes[37..];
            }
            using var aes = new AesGcm(key,16);
            var clear = new byte[bytes.Length-28];
            aes.Decrypt(bytes[..12],bytes[12..^16],bytes[^16..],clear);
            var doc = JsonNode.Parse(clear);
            if (android || doc["library"] != null)
                return JsonNode.Parse(doc["exchange"]?.ToString() ?? throw new InvalidDataException("Missing exchange"));
            return doc;
        } finally { CryptographicOperations.ZeroMemory(key); }
    }

    internal static int Exchange(string[] args)
    {
        static JsonNode Read(string path)
        {
            using var input = File.OpenRead(path);
            if (input.ReadByte() == 'P') {
                using var zip = new System.IO.Compression.ZipArchive(input);
                var entry = zip.GetEntry("shelf.dat") ?? throw new InvalidDataException();
                if (entry.Length > 12 * 1024 * 1024) throw new InvalidDataException("Android manifest too large");
                using var manifest = entry.Open();
                int format = manifest.ReadByte();
                if (format == 1) return OpenPacket(manifest,true);
                if (format != 0) throw new InvalidDataException("Unknown Android manifest");
                return JsonNode.Parse(manifest)["exchange"] ?? throw new InvalidDataException("Missing exchange");
            }
            input.Position = 0;
            if (path.EndsWith(".nhrecords",StringComparison.OrdinalIgnoreCase)) {
                if (input.Length > 12 * 1024 * 1024) throw new InvalidDataException("Android manifest too large");
                var digest = Convert.ToHexString(SHA256.HashData(input));
                input.Position = 0;
                if (!Path.GetFileName(path).Equals($"NHShelf-{digest}.nhrecords",StringComparison.OrdinalIgnoreCase)
                    || input.ReadByte()!=0) throw new InvalidDataException("Invalid Android snapshot");
                return JsonNode.Parse(input)["exchange"] ?? throw new InvalidDataException("Missing exchange");
            }
            if (path.EndsWith(".nhbackup",StringComparison.OrdinalIgnoreCase)) {
                if (input.Length > 32 * 1024 * 1024) throw new InvalidDataException("Backup too large");
                return OpenPacket(input,false);
            }
            return JsonNode.Parse(input);
        }
        JsonNode output = args switch {
            ["--export-shelf",var profile,var device,var source,var previous,_] =>
                Capture(Read(source),profile,device,previous=="-" ? Empty(profile) : Read(previous)),
            ["--apply-shelf",var profile,var source,var packet,_] =>
                Apply(Read(source),Read(packet),profile),
            ["--merge-shelf" or "--delta-shelf",var local,var incoming,_] =>
                Merge(Read(local),Read(incoming),args[0]=="--delta-shelf"),
            _ => throw new ArgumentException("See docs/CORE_HANDOFF.md for shelf file commands")
        };
        if (args[^1].EndsWith(".nhbackup",StringComparison.OrdinalIgnoreCase)) {
            if (args[0]=="--apply-shelf") throw new ArgumentException("Use a JSON snapshot destination");
            var encrypted = Seal(output);
            using var file = File.Open(args[^1],FileMode.CreateNew,FileAccess.Write);
            file.Write(encrypted);
            return 0;
        }
        using var stream = File.Open(args[^1],FileMode.CreateNew,FileAccess.Write);
        JsonSerializer.Serialize(stream,output);
        return 0;
    }
}
