#nullable enable
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace NativeShelf.Core;

internal static class RustCore
{
    const string Dll = "nhshelf_core";
    internal static readonly bool Available = Bind();

    static bool Bind()
    {
        var app = typeof(RustCore).Assembly;
        var expected = app.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "NHShelfCoreSha256")?.Value;
        if (expected == null || Environment.GetEnvironmentVariable("NHSHELF_DISABLE_NATIVE") == "1") return false;
        var path = Path.Combine(AppContext.BaseDirectory, Dll + ".dll");
        try {
            using var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(locked)), expected, StringComparison.OrdinalIgnoreCase)
                || !NativeLibrary.TryLoad(path, app, DllImportSearchPath.System32, out var module)) return false;
            NativeLibrary.SetDllImportResolver(app, (name, _, _) => name == Dll ? module : 0);
            return true;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException) {
            return false;
        }
    }

    [DllImport(Dll)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool nh_search([MarshalAs(UnmanagedType.LPUTF8Str)] string fields,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string query, [MarshalAs(UnmanagedType.I1)] bool language);

    [DllImport(Dll)] internal static extern uint nh_crc32(uint previous, byte[] data, nuint len);
    [DllImport(Dll)] static extern void nh_text_free(nint text);
    [DllImport(Dll)] static extern nint nh_route([MarshalAs(UnmanagedType.LPUTF8Str)] string kind,
        int id, int page, [MarshalAs(UnmanagedType.LPUTF8Str)] string sort, byte[] query, nuint length);
    [DllImport(Dll)] static extern nint nh_listing(byte[] data, nuint length, [MarshalAs(UnmanagedType.I1)] bool hot);
    [DllImport(Dll)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool nh_range_matches(long offset, long total, long from, long to, long length, long body);

    [DllImport(Dll)] static extern uint nh_progress(uint current, uint furthest, uint from, uint page, uint total);
    internal static int Progress(int current, int furthest, int from, int page, int total)
    {
        if (Available) return (int)nh_progress((uint)current, (uint)furthest, (uint)from, (uint)page, (uint)total);
        if (page <= 0 || page > total || (from != current && page != current)) return 0;
        return Math.Max(page, Math.Min(total, Math.Max(current, furthest)));
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int Cancelled();
    [DllImport(Dll)]
    internal static extern int nh_read_member([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint crc, [Out] byte[] dest, nuint size, Cancelled cancelled);

    [DllImport(Dll)] static extern nint nh_comic_info(byte[] xml, nuint len);
    internal static Dictionary<string,string>? ComicInfo(byte[] xml)
    {
        if (!Available) return null;
        var fields=nh_comic_info(xml,(nuint)xml.Length);
        return fields==0 ? null : JsonSerializer.Deserialize<Dictionary<string,string>>(Take(fields));
    }

    static string Take(nint text)
    {
        try { return Marshal.PtrToStringUTF8(text)!; }
        finally { nh_text_free(text); }
    }

    internal static string Endpoint(Route route)
    {
        var query = Encoding.UTF8.GetBytes(route.Query);
        var result = nh_route(route.Area.ToString().ToLowerInvariant(), route.Id, route.Page,
            route.Sort, query, (nuint)query.Length);
        return result == 0 ? throw new ArgumentException("不支持的目录") : Take(result);
    }

    [DllImport(Dll)] static extern nint nh_discovery(byte[] data, nuint length);
    internal static T Discovery<T>(object batch)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(batch);
        var result = nh_discovery(data, (nuint)data.Length);
        if (result == 0) throw new JsonException("Invalid discovery batch");
        return JsonSerializer.Deserialize<T>(Take(result)) ?? throw new JsonException();
    }
    internal sealed record Window(int[] indices, bool more);
    internal static Window Ahead(int first, int last, int total, bool reverse=false, bool explore=false) =>
        Discovery<Window>(new { op="prefetch", first, last, total, reverse, explore });

    internal static Listing ListingFrom(byte[] bytes, bool hot)
    {
        var text = nh_listing(bytes, (nuint)bytes.Length, hot);
        if (text == 0) throw new JsonException();
        return JsonSerializer.Deserialize<Listing>(Take(text), Codec.Json) ?? throw new JsonException();
    }
}
