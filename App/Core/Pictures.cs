using System.Security.Cryptography;
using System.Text;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Img = SixLabors.ImageSharp.Image;

namespace NativeShelf.Core;

// Original compressed bytes live on disk. Only frozen, size-limited bitmaps are held in memory.
internal sealed partial class Pictures
{
    readonly Catalog api;
    readonly string folder, root;
    readonly SemaphoreSlim[] locks = Enumerable.Range(0, 67).Select(_ => new SemaphoreSlim(1)).ToArray();
    readonly SemaphoreSlim hostsLock = new(1);
    readonly SemaphoreSlim decoded = new(3);
    // Two local jobs still leave one decode slot for a visible page. The
    // existing network queue remains serial, even when a disk cache misses.
    readonly SemaphoreSlim background = new(2);
    readonly SemaphoreSlim onlineBackground = new(1);
    readonly Dictionary<(string, int), (BitmapSource Bitmap, long Bytes, long LastUse)> memory = new();
    long use, held;
    public long HeldBytes { get { lock (memory) return held; } }
    public int DiskMB { get; set; } = 1024;
    public long MemoryLimit { get; set; } = 180L * 1024 * 1024;
    long checkedBytes;
    int pruning;
    int epoch;
    string[]? images, thumbs;
    DateTimeOffset expires;
    readonly ILibrary? library;
    internal Packages.ArchiveReader Archives { get; } = new();
    public Pictures(Catalog api, string root, ILibrary? library = null)
    {
        this.api = api; this.library = library; this.root = root;
        folder = Path.Combine(root, "pictures");
        Directory.CreateDirectory(folder);
    }
    public static BitmapSource Decode(byte[] bytes, int target) => Decode(bytes,target,CancellationToken.None);
    static BitmapSource Decode(byte[] bytes, int target,CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            if (bytes.Length < 16) throw new InvalidDataException();
            if (bytes.AsSpan(4, 7).SequenceEqual("ftypavi"u8))
            {
                using var source = new MemoryStream(bytes);
                var wic = new BitmapImage();
                wic.BeginInit();
                wic.CacheOption = BitmapCacheOption.OnLoad;
                wic.DecodePixelWidth = target;
                wic.StreamSource = source;
                wic.EndInit();
                wic.Freeze();
                return wic;
            }
            var info = Img.Identify(bytes);
            if (info.Width < 1 || info.Height < 1 || (long)info.Width * info.Height > 75_000_000)
                throw new UserError("图片像素超出范围。", ErrorKind.Format);
            var width = Math.Min(target, info.Width);
            var height = Math.Min(6400, Math.Max(1, (int)Math.Round((double)info.Height * width / info.Width)));
            width = Math.Min(width, Math.Max(1, (int)Math.Round((double)info.Width * height / info.Height)));
            ct.ThrowIfCancellationRequested();
            var route=PageDecoder.Select(bytes,info.Width,info.Height,width,height);
            if(PageDecoder.TryDecode(route,bytes,width,height) is { } fast)return fast;
            ct.ThrowIfCancellationRequested();
            var options = new DecoderOptions { MaxFrames = 1, TargetSize = new(width, height) };
            using var picture = Img.Load<Bgra32>(options, bytes);
            if (picture.Width > width || picture.Height > height)
                picture.Mutate(x => x.Resize(width, height, KnownResamplers.Bicubic));
            int stride = checked(picture.Width * 4);
            var data = new byte[checked(stride * picture.Height)];
            picture.CopyPixelDataTo(data);
            var bitmap = BitmapSource.Create(picture.Width, picture.Height, 96, 96, PixelFormats.Bgra32, null, data, stride);
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception e) when (e is not (UserError or OutOfMemoryException or OperationCanceledException))
        {
            throw new UserError("图片无法解码，点击重试。", ErrorKind.Format);
        }
    }

    internal static string DiskPath(string root,string path) =>
        Path.Combine(root, "pictures", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.TrimStart('/')))) + ".img");
    public string FileFor(string path) => DiskPath(root, path);
    internal static string LegacyThumb(string root,string path) =>
        Path.Combine(root,"thumbs",Path.GetFileName(Path.GetDirectoryName(path))+"-"+Path.GetFileName(path));
    SemaphoreSlim LockFor(string key)=>locks[(key.GetHashCode() & int.MaxValue) % locks.Length];

    // The legacy worker and the native viewer can request the same key while
    // syncing. One fetch suffices. Preserve the worker's dispatcher context.
    internal async Task<T> SerializePreview<T>(string path, CancellationToken ct, Func<Task<T>> load)
    {
        var mutex = LockFor(path.TrimStart('/'));
        await mutex.WaitAsync(ct);
        try { return await load(); }
        finally { mutex.Release(); }
    }
    public bool Cached(string path) => MediaAddress.ValidPath(path) && File.Exists(FileFor(path));
    async Task<string[]> Hosts(bool thumb, CancellationToken ct)
    {
        await hostsLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (images == null || expires <= DateTimeOffset.UtcNow)
            {
                Servers? servers = null;
                try { servers = await api.Cdn(ct).ConfigureAwait(false); }
                catch (UserError ex) when (ex.Kind is ErrorKind.Network or ErrorKind.Format or ErrorKind.Missing) { }
                images = MediaAddress.Hosts(servers?.ImageServers, false);
                thumbs = MediaAddress.Hosts(servers?.ThumbServers, true);
                expires = DateTimeOffset.UtcNow.AddMinutes(servers == null ? 5 : 120);
            }
            return thumb ? thumbs! : images;
        }
        finally { hostsLock.Release(); }
    }

    // Detail thumbnails and floating previews share one network budget,
    // including requests completing as the user changes tabs.
    readonly SemaphoreSlim thumbnailSlots=new(2);
    async Task<byte[]> GetRemote(string path,bool thumb,CancellationToken ct,bool transient=false)
    {
        bool inner=thumb&&(transient||Regex.IsMatch(path,@"(?:^|/)\d+t\.",RegexOptions.IgnoreCase));
        if(inner)await thumbnailSlots.WaitAsync(ct).ConfigureAwait(false);
        try{return await FetchImage(path,thumb,ct,transient).ConfigureAwait(false);}
        finally{if(inner)thumbnailSlots.Release();}
    }
    async Task<byte[]> FetchImage(string path, bool thumb, CancellationToken ct,bool transient)
    {
        var purpose=transient
            ? NetworkScope.Purpose(Feature.Hover)==Feature.Warmup ? Feature.Warmup : Feature.Hover
            : thumb ? Feature.Pictures : Feature.Reader;
        using var use=NetworkScope.Enter(purpose,NetworkScope.Purpose(Feature.None)==Feature.Preload?Urgency.Prefetch:null);
        api.Http.Rates.Network.Require(purpose);
        if (api.Http.Offline) throw new UserError("本机尚未缓存该图。", ErrorKind.Offline);
        var list = await Hosts(thumb, ct).ConfigureAwait(false);
        Task<byte[]> Read(string host,bool primary=false)
        {
            var address=new Uri(host + "/" + path.TrimStart('/'));
            return transient ? api.Http.PreviewMedia(address,ct) : api.Http.Media(address,ct,primary&&!thumb&&list.Length>1);
        }
        try { return await Read(list[0],true).ConfigureAwait(false); }
        catch (UserError error) when (!transient && ((!thumb && error.Interrupted) ||
            (list.Length>1 && error.Kind is ErrorKind.Network or ErrorKind.Missing)))
        {
            // Transient previews never retry across CDNs. For ordinary media,
            // allow two attempts in total, including the alternate CDN.
            // A failed thumbnail should not trigger a grid-wide retry storm.
            if (error.Interrupted) await Task.Delay(450, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var data=await Read(list.Length>1 ? list[1] : list[0]).ConfigureAwait(false);
            if(!thumb&&list.Length>1&&error.Kind==ErrorKind.Network)
            {
                // Prefer the working server until the next host refresh.
                // A missing file alone says nothing about other pages.
                await hostsLock.WaitAsync(ct).ConfigureAwait(false);
                try{if(ReferenceEquals(images,list))images=[list[1],list[0],..list.Skip(2)];}
                finally{hostsLock.Release();}
            }
            return data;
        }
    }
    public void ReleaseDecoded()
    {
        lock (memory) { memory.Clear(); held = 0; }
    }
    public BitmapSource? Thumbnail(string path)
    {
        lock (memory) return memory.FirstOrDefault(kv => kv.Key.Item1 == path).Value.Bitmap;
    }
    BitmapSource? Lookup(string path, int width)
    {
        lock (memory)
        {
            if (!memory.TryGetValue((path, width), out var entry)) return null;
            memory[(path, width)] = entry with { LastUse = ++use };
            return entry.Bitmap;
        }
    }
    void Keep(string path, int width, BitmapSource bmp)
    {
        lock (memory)
        {
            long bytes = 4L * bmp.PixelWidth * bmp.PixelHeight;
            if (memory.Remove((path, width), out var old)) held -= old.Bytes;
            memory[(path, width)] = (bmp, bytes, ++use);
            held += bytes;
            while (memory.Count > 180 || held > MemoryLimit)
            {
                var oldest = memory.MinBy(p => p.Value.LastUse);
                held -= oldest.Value.Bytes; memory.Remove(oldest.Key);
            }
        }
    }
    static void Discard(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    async Task SaveFile(string path, byte[] bytes, int version, CancellationToken ct)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            lock (memory)
            {
                if (version != epoch) return;
                File.Move(temp, path, true);
            }
            if (Interlocked.Add(ref checkedBytes, bytes.Length) >= 16 * 1024 * 1024)
            {
                Interlocked.Exchange(ref checkedBytes, 0);
                _ = Task.Run(Prune);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { Discard(temp); }
    }
    public Task<BitmapSource> Get(string path, bool thumb, int width, CancellationToken ct) =>
        Load(path,thumb,width,ct,false);

    // Hover frames can reuse existing cover and page caches, but are owned by
    // the viewport. Do not keep a second copy or alter normal cache recency.
    internal Task<BitmapSource> PreviewFrame(string path,CancellationToken ct)
    {
        if(!MediaAddress.ValidPath(path))throw new UserError("没有可用的缩略图。",ErrorKind.Format);
        return Load(path,true,260,ct,true);
    }
    static BitmapSource DecodeSmall(byte[] data)
    {
        if(data.Length>3*1024*1024)throw new UserError("缩略图过大。",ErrorKind.Format);
        if(data.Length>=16&&!data.AsSpan(4,7).SequenceEqual("ftypavi"u8))
        {
            var info=Img.Identify(data);
            if(info.Width<1||info.Height<1||(long)info.Width*info.Height>6_000_000)
                throw new UserError("缩略图尺寸异常。",ErrorKind.Format);
            return Decode(data,Math.Clamp((int)(520L*info.Width/info.Height),1,260));
        }
        var result=Decode(data,260);
        if(result.PixelHeight>720)throw new UserError("缩略图尺寸异常。",ErrorKind.Format);
        return result;
    }
    async Task<BitmapSource> Load(string path, bool thumb, int width, CancellationToken ct,bool transient)
    {
        bool archive = Packages.IsPackage(path) && library != null;
        if (!archive && !MediaAddress.ValidPath(path)) throw new UserError("图片路径无效。", ErrorKind.Format);
        ct.ThrowIfCancellationRequested();
        width = Math.Clamp(width, 40, 3600);
        path = path.TrimStart('/');
        var page = archive ? await Task.Run(() => Packages.Locate(library!,path),ct).ConfigureAwait(false) : default;
        string key = archive ? page.CacheKey : path;
        BitmapSource? Available()
        {
            if(!transient)return Lookup(key,width);
            var thumb=Thumbnail(key);
            return thumb is {PixelWidth:<=400, PixelHeight:<=720}?thumb:null;
        }
        if (Available() is { } existing) return existing;
        var gate = LockFor(key);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Available() is { } hit) return hit;
            int version = Volatile.Read(ref epoch);
            if (archive)
            {
                await decoded.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var bmp = await Task.Run(() => Decode(Archives.Read(page, ct), width,ct), ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    lock (memory) if (version == epoch) Keep(key, width, bmp);
                    return bmp;
                }
                finally { decoded.Release(); }
            }
            var file = FileFor(path);
            string? previous = thumb && library is Bookshelf.Shelf ? LegacyThumb(root,path) : null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                string? input = attempt == 0 ? file : attempt == 1 ? previous : null;
                bool local = input != null;
                if (attempt != 2 && !File.Exists(input)) continue;
                try
                {
                    if (local && new FileInfo(input!).Length > (transient?3:64) * 1024 * 1024)
                        throw new UserError("缓存图片过大，已跳过。",ErrorKind.Format);
                    byte[] bytes = local ? await File.ReadAllBytesAsync(input!, ct).ConfigureAwait(false)
                        : await GetRemote(path, thumb, ct, transient).ConfigureAwait(false);
                    await decoded.WaitAsync(ct).ConfigureAwait(false);
                    BitmapSource bmp;
                    try { bmp = await Task.Run(() => transient?DecodeSmall(bytes):Decode(bytes, width,ct), ct).ConfigureAwait(false); }
                    finally { decoded.Release(); }
                    ct.ThrowIfCancellationRequested();
                    if (transient) return bmp;
                    if (!local) await SaveFile(file, bytes, version, ct).ConfigureAwait(false);
                    else if (input==file && File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-4))
                    {
                        try { File.SetLastWriteTimeUtc(file, DateTime.UtcNow); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    }
                    lock (memory) if (version == epoch) Keep(path, width, bmp);
                    return bmp;
                }
                catch (Exception e) when (local && e is UserError or IOException or UnauthorizedAccessException)
                { if (!transient && input==file) Discard(file); }
            }
            throw new UserError("图片读取失败。");
        }
        finally { gate.Release(); }
    }
    public async Task Prefetch(string path, int width, CancellationToken ct, bool thumb=false)
    {
        try
        {
            using var use=NetworkScope.Enter(Feature.Preload);
            bool local = Packages.IsPackage(path) && library != null;
            if (!local) await onlineBackground.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await background.WaitAsync(ct).ConfigureAwait(false);
                try { await Get(path, thumb, width, ct).ConfigureAwait(false); }
                finally { background.Release(); }
            }
            finally { if (!local) onlineBackground.Release(); }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }
    public long Size() => new DirectoryInfo(folder).EnumerateFiles("*.img").Sum(f => f.Length);
    public void Clear()
    {
        lock (memory) { epoch++; memory.Clear(); held = 0; }
        foreach (var file in Directory.EnumerateFiles(folder, "*.img")) Discard(file);
    }
    public void Prune()
    {
        if (Interlocked.Exchange(ref pruning, 1) != 0) return;
        try
        {
            long sum = 0;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.img").OrderByDescending(x => x.LastWriteTimeUtc))
                if ((sum += file.Length) > (long)DiskMB * 1024 * 1024) Discard(file.FullName);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        finally { Volatile.Write(ref pruning, 0); }
    }
}
