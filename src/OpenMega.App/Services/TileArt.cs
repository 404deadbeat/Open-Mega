using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpenMega.Core.Artwork;

namespace OpenMega.App.Services;

/// <summary>Pictures for the library's tiles: console photos and box art, loaded in the background.</summary>
public sealed class TileArt(GameArt art)
{
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _cache = new();
    private readonly SemaphoreSlim _downloads = new(3, 3);

    /// <summary>The console's photo with a see-through background, or null.</summary>
    public Task<Bitmap?> Console(string systemId) => _cache.GetOrAdd("console|" + systemId, _ => Task.Run(async () =>
    {
        // The player's own photo first.
        var custom = art.CustomConsolePhotoPath(systemId);
        if (File.Exists(custom))
        {
            try { return new Bitmap(custom); }
            catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { }
        }
        var path = art.ConsolePhotoPath(systemId);
        if (!File.Exists(path))
        {
            await _downloads.WaitAsync();
            try
            {
                if (!File.Exists(path) && await art.DownloadConsolePhotoAsync(systemId) is { } jpg)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var cut = RemoveWhiteBackground(jpg);
                    cut.Save(path);
                }
            }
            catch (Exception e)
            {
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "openmega-art-errors.log"), $"{DateTime.Now:s} {systemId}: {e}\n"); } catch (IOException) { }
                return null;
            }
            finally { _downloads.Release(); }
        }
        if (File.Exists(path)) FixOldPhoto(path);
        return Open(path, 360);
    }));

    /// <summary>
    /// Photos cut out before O-Mega cleared white inside cable loops get it cleared now, once;
    /// the photo as it was is kept next to it (console.before-omega.png), which also marks it done.
    /// </summary>
    private static void FixOldPhoto(string path)
    {
        var backup = Path.ChangeExtension(path, ".before-omega.png");
        if (File.Exists(backup)) return;
        try
        {
            WriteableBitmap fixedBmp;
            using (var decoded = new Bitmap(path)) fixedBmp = Copy(decoded, keepAlpha: true);
            using (fixedBmp)
            {
                using (var fb = fixedBmp.Lock())
                {
                    var px = new byte[fb.RowBytes * fb.Size.Height];
                    Marshal.Copy(fb.Address, px, 0, px.Length);
                    if (ClearEnclosedWhite(px, fb.Size.Width, fb.Size.Height, fb.RowBytes) == 0) { File.Copy(path, backup); return; }
                    Marshal.Copy(px, 0, fb.Address, px.Length);
                }
                File.Copy(path, backup);
                fixedBmp.Save(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The game's box art (title screen if there's no box art), or null.</summary>
    public Task<Bitmap?> BoxArt(string systemId, string libraryTitle) => _cache.GetOrAdd($"box|{systemId}|{libraryTitle}", _ => Task.Run(async () =>
    {
        var custom = art.CustomBoxArtPath(systemId, libraryTitle);
        if (File.Exists(custom)) return Open(custom, 400);
        var (title, region) = GameArt.FromFileTitle(libraryTitle);
        await _downloads.WaitAsync();
        string? path;
        try
        {
            path = await art.FindAsync(systemId, title, region, ArtKind.Boxarts)
                   ?? await art.FindAsync(systemId, title, region, ArtKind.Titles);
        }
        finally { _downloads.Release(); }
        return path is null ? null : Open(path, 400);
    }));

    public bool HasCustom(string systemId, string libraryTitle) => File.Exists(art.CustomBoxArtPath(systemId, libraryTitle));

    /// <summary>Looks the game's box art up again online, with a fresh list of pictures.</summary>
    public Task<Bitmap?> SearchAgain(string systemId, string libraryTitle)
    {
        art.ForgetLists(systemId);
        _cache.TryRemove($"box|{systemId}|{libraryTitle}", out _);
        return BoxArt(systemId, libraryTitle);
    }

    public bool HasConsolePhoto(string systemId) => File.Exists(art.CustomConsolePhotoPath(systemId));

    /// <summary>Uses a picture from a file on a system's tile (kept as PNG).</summary>
    public Task<Bitmap?> UseConsolePhoto(string systemId, string file)
    {
        var path = art.CustomConsolePhotoPath(systemId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var bmp = new Bitmap(file)) bmp.Save(path);
        _cache.TryRemove("console|" + systemId, out _);
        return Console(systemId);
    }

    public Task<Bitmap?> RemoveConsolePhoto(string systemId)
    {
        try { File.Delete(art.CustomConsolePhotoPath(systemId)); } catch (IOException) { }
        _cache.TryRemove("console|" + systemId, out _);
        return Console(systemId);
    }

    /// <summary>Uses a picture from a file as the game's box art (any common image type; kept as PNG).</summary>
    public Task<Bitmap?> UseCustom(string systemId, string libraryTitle, string file)
    {
        var path = art.CustomBoxArtPath(systemId, libraryTitle);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var bmp = new Bitmap(file)) bmp.Save(path);
        _cache.TryRemove($"box|{systemId}|{libraryTitle}", out _);
        return BoxArt(systemId, libraryTitle);
    }

    /// <summary>The logo the player chose for a company tile, or null (the tile then shows the name).</summary>
    public Task<Bitmap?> CompanyLogo(string company) => _cache.GetOrAdd("company|" + company, _ => Task.Run(() =>
    {
        var path = art.CompanyLogoPath(company);
        try { return File.Exists(path) ? new Bitmap(path) : null; }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { return (Bitmap?)null; }
    }));

    public bool HasCompanyLogo(string company) => File.Exists(art.CompanyLogoPath(company));

    /// <summary>Uses a picture from a file as a company's logo (any common image type; kept as PNG).</summary>
    public Task<Bitmap?> UseCompanyLogo(string company, string file)
    {
        var path = art.CompanyLogoPath(company);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bmp = new Bitmap(file);
        KeepOldLogo(path);
        bmp.Save(path);
        _cache.TryRemove("company|" + company, out _);
        return CompanyLogo(company);
    }

    public Task<Bitmap?> RemoveCompanyLogo(string company)
    {
        KeepOldLogo(art.CompanyLogoPath(company));
        _cache.TryRemove("company|" + company, out _);
        return CompanyLogo(company);
    }

    /// <summary>Moves a logo that's being replaced or deleted to Companies\Old (one copy each), so it can be put back by hand.</summary>
    private static void KeepOldLogo(string path)
    {
        if (!File.Exists(path)) return;
        var old = Path.Combine(Path.GetDirectoryName(path)!, "Old", Path.GetFileName(path));
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.Move(path, old, overwrite: true);
    }

    /// <summary>Goes back to the box art found online.</summary>
    public Task<Bitmap?> RemoveCustom(string systemId, string libraryTitle)
    {
        try { File.Delete(art.CustomBoxArtPath(systemId, libraryTitle)); } catch (IOException) { }
        _cache.TryRemove($"box|{systemId}|{libraryTitle}", out _);
        return BoxArt(systemId, libraryTitle);
    }

    /// <summary>
    /// Settings → Rescan box art: fresh lists of online pictures, and every game that had none
    /// is looked up again when it next comes on screen. Returns how many are retried.
    /// </summary>
    public int RescanMissing()
    {
        art.ForgetLists();
        var retry = _cache.Where(p => p.Key.StartsWith("box|") && (!p.Value.IsCompletedSuccessfully || p.Value.Result is null)).Select(p => p.Key).ToList();
        foreach (var k in retry) _cache.TryRemove(k, out _);
        return retry.Count;
    }

    private static Bitmap? Open(string path, int width)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var f = File.OpenRead(path);
            return Bitmap.DecodeToWidth(f, width, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Makes the white studio background of a console photo see-through: everything near-white
    /// that touches the edge of the picture, with a soft edge so the console isn't jagged.
    /// </summary>
    private static WriteableBitmap RemoveWhiteBackground(byte[] image)
    {
        using var input = new MemoryStream(image);
        // A JPEG decodes without a see-through layer, so copy it into a picture that has one.
        using var decoded = new Bitmap(input);
        var bmp = Copy(decoded, keepAlpha: false);
        using var fb = bmp.Lock();
        int w = fb.Size.Width, h = fb.Size.Height, stride = fb.RowBytes;
        var px = new byte[stride * h];
        Marshal.Copy(fb.Address, px, 0, px.Length);

        // Brightness of the darkest channel, and how coloured the pixel is (B,G,R or R,G,B: alpha is byte 3 either way).
        int Min(int i) => Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
        int Spread(int i) => Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) - Min(i);
        // Only near pure white spreads: a white or light grey console (a Dreamcast's lid is 242) is often joined
        // to the background by a soft edge, and a looser rule ate most of it. Light grey next to the background
        // (that soft edge, a shadow's rim) fades out, but only up to EdgeDepth pixels in.
        const int EdgeDepth = 3;
        bool Background(int i) => Min(i) >= 248 && Spread(i) < 12;
        bool Edge(int i) => Min(i) >= 200 && Spread(i) < 28;

        var depth = new int[w * h]; // -1: the console; 0: background; 1..EdgeDepth: pixels into the edge
        Array.Fill(depth, -1);
        var queue = new Queue<(int X, int Y)>();
        void Seed(int x, int y)
        {
            if (depth[y * w + x] >= 0 || !Background(y * stride + x * 4)) return;
            depth[y * w + x] = 0;
            queue.Enqueue((x, y));
        }
        void Reach(int x, int y, int from)
        {
            var n = y * w + x;
            if (depth[n] >= 0) return;
            var i = y * stride + x * 4;
            if (from == 0 && Background(i)) depth[n] = 0;
            else if (from < EdgeDepth && Edge(i)) depth[n] = from + 1;
            else return;
            queue.Enqueue((x, y));
        }
        for (var x = 0; x < w; x++) { Seed(x, 0); Seed(x, h - 1); }
        for (var y = 0; y < h; y++) { Seed(0, y); Seed(w - 1, y); }
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            var i = y * stride + x * 4;
            // Pure white disappears; light grey near the console fades out (keeps soft shadows smooth).
            var a = Math.Clamp((245 - Min(i)) * 255 / 45, 0, 255);
            var scale = a / 255.0; // the pixels are premultiplied
            px[i] = (byte)(px[i] * scale);
            px[i + 1] = (byte)(px[i + 1] * scale);
            px[i + 2] = (byte)(px[i + 2] * scale);
            px[i + 3] = (byte)a;
            var d = depth[y * w + x];
            if (x > 0) Reach(x - 1, y, d);
            if (x < w - 1) Reach(x + 1, y, d);
            if (y > 0) Reach(x, y - 1, d);
            if (y < h - 1) Reach(x, y + 1, d);
        }
        ClearEnclosedWhite(px, w, h, stride);
        Marshal.Copy(px, 0, fb.Address, px.Length);
        return bmp;
    }

    /// <summary>A copy that can be edited (BGRA, premultiplied). keepAlpha: false makes it fully solid (a JPEG has no see-through layer).</summary>
    private static WriteableBitmap Copy(Bitmap decoded, bool keepAlpha)
    {
        var bmp = new WriteableBitmap(decoded.PixelSize, decoded.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var target = bmp.Lock();
        decoded.CopyPixels(new PixelRect(decoded.PixelSize), target.Address, target.RowBytes * target.Size.Height, target.RowBytes);
        var rgba = decoded.Format == PixelFormat.Rgba8888;
        var all = new byte[target.RowBytes * target.Size.Height];
        Marshal.Copy(target.Address, all, 0, all.Length);
        for (var i = 0; i + 3 < all.Length; i += 4)
        {
            if (rgba) (all[i], all[i + 2]) = (all[i + 2], all[i]);
            if (!keepAlpha) all[i + 3] = 255;
        }
        Marshal.Copy(all, 0, target.Address, all.Length);
        return bmp;
    }

    /// <summary>
    /// White left inside the console's outline (between a controller's cable and the console, say):
    /// any patch of near pure white big enough not to be a shine is made see-through, with the same
    /// soft edge as the background. Returns how many patches were cleared.
    /// </summary>
    internal static int ClearEnclosedWhite(byte[] px, int w, int h, int stride)
    {
        int Min(int i) => Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
        int Spread(int i) => Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) - Min(i);
        bool White(int i) => px[i + 3] == 255 && Min(i) >= 248 && Spread(i) < 12; // not white plastic (about 240)
        bool Fringe(int i) => px[i + 3] == 255 && Min(i) >= 200 && Spread(i) < 28;

        var seen = new bool[w * h];
        var minSize = Math.Max(60, w * h / 4000);
        var cleared = 0;
        var patch = new List<int>();
        var queue = new Queue<int>();
        for (var start = 0; start < w * h; start++)
        {
            if (seen[start] || !White((start / w) * stride + (start % w) * 4)) continue;
            // Gather one patch of white.
            patch.Clear();
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                patch.Add(p);
                int x = p % w, y = p / w;
                foreach (var (nx, ny) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
                {
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    var n = ny * w + nx;
                    if (!seen[n] && White(ny * stride + nx * 4)) { seen[n] = true; queue.Enqueue(n); }
                }
            }
            if (patch.Count < minSize) continue; // a shine on the plastic
            cleared++;
            // Clear it and its light-grey edge, fading like the background cut.
            var fade = new Queue<int>(patch);
            var done = new HashSet<int>(patch);
            while (fade.Count > 0)
            {
                var p = fade.Dequeue();
                int x = p % w, y = p / w, i = y * stride + x * 4;
                var a = Math.Clamp((245 - Min(i)) * 255 / 45, 0, 255);
                var scale = a / 255.0;
                px[i] = (byte)(px[i] * scale);
                px[i + 1] = (byte)(px[i + 1] * scale);
                px[i + 2] = (byte)(px[i + 2] * scale);
                px[i + 3] = (byte)a;
                foreach (var (nx, ny) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
                {
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    var n = ny * w + nx;
                    if (!done.Contains(n) && Fringe(ny * stride + nx * 4)) { done.Add(n); seen[n] = true; fade.Enqueue(n); }
                }
            }
        }
        return cleared;
    }
}
