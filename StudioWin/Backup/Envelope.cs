#nullable disable
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shelf.Backup;

// Adapted from App/Core/ShelfFiles.cs. Recovery codes are scoped to this call.
internal static class Envelope
{
    const string Dll = "nhshelf_core";
    [DllImport(Dll)] static extern nint nh_exchange(byte[] local, nuint n, byte[] incoming, nuint m,
        [MarshalAs(UnmanagedType.I1)] bool delta);
    [DllImport(Dll)] static extern void nh_text_free(nint text);

    internal static JsonNode Merge(JsonNode local, JsonNode incoming, bool delta)
    {
        var a = JsonSerializer.SerializeToUtf8Bytes(local);
        var b = JsonSerializer.SerializeToUtf8Bytes(incoming);
        var text = nh_exchange(a, (nuint)a.Length, b, (nuint)b.Length, delta);
        if (text == 0) throw new InvalidDataException("Invalid exchange record, version or profile");
        try { return JsonNode.Parse(Marshal.PtrToStringUTF8(text)); }
        finally { nh_text_free(text); }
    }

    internal static JsonObject Empty(string profile) => new() {
        ["version"] = 1, ["profile"] = profile, ["records"] = new JsonArray()
    };

    internal static string SiteEdition(string cover,int count)
    {
        if ((cover ?? "").TrimStart('/').Split('/') is ["galleries",var code,_])
            return code.Length is >0 and <=64 && code.All(char.IsAsciiDigit) ? $"media-{code}-pages-{count}" : null;
        return $"pages-{count}";
    }

    static byte[] RecoveryKey(string code)
    {
        var key = Convert.FromBase64String(code.Trim());
        if (key.Length == 32) return key;
        CryptographicOperations.ZeroMemory(key);
        throw new InvalidDataException("恢复码应为 32 字节的 Base64 编码");
    }

    internal static byte[] Seal(JsonNode packet, string code)
    {
        var clear = JsonSerializer.SerializeToUtf8Bytes(packet);
        if (clear.Length > 32 * 1024 * 1024 - 65) throw new InvalidDataException("Exchange too large");
        var key = RecoveryKey(code);
        try {
            var bytes = new byte[65 + clear.Length];
            "NHSF1"u8.CopyTo(bytes);
            SHA256.HashData(key, bytes.AsSpan(5,32));
            var nonce = bytes.AsSpan(37,12);
            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(key,16);
            aes.Encrypt(nonce,clear,bytes.AsSpan(49,clear.Length),bytes.AsSpan(bytes.Length-16));
            return bytes;
        } finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(clear); }
    }

    internal static JsonNode Open(string path, string code)
    {
        using var input = File.OpenRead(path);
        if (input.Length is < 65 or > 32 * 1024 * 1024) throw new InvalidDataException("备份长度不正确");
        var bytes = new byte[(int)input.Length].AsSpan();
        input.ReadExactly(bytes);
        var key = RecoveryKey(code);
        var clear = new byte[bytes.Length - 65];
        try {
            if (!bytes.StartsWith("NHSF1"u8) ||
                !CryptographicOperations.FixedTimeEquals(bytes.Slice(5,32),SHA256.HashData(key)))
                throw new InvalidDataException("备份格式或恢复码不正确");
            using var aes = new AesGcm(key,16);
            aes.Decrypt(bytes.Slice(37,12),bytes[49..^16],bytes[^16..],clear);
            var doc = JsonNode.Parse(clear) ?? throw new InvalidDataException();
            if (doc["library"] != null)
                return JsonNode.Parse(doc["exchange"]?.ToString() ?? throw new InvalidDataException());
            return doc;
        } finally {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(clear);
        }
    }
}
