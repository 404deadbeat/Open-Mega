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
        return Open(path, 360);
    }));

    /// <summary>The game's box art (title screen if there's no box art), or null.</summary>
    public Task<Bitmap?> BoxArt(string systemId, string libraryTitle) => _cache.GetOrAdd($"box|{systemId}|{libraryTitle}", _ => Task.Run(async () =>
    {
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
        var bmp = new WriteableBitmap(decoded.PixelSize, decoded.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var target = bmp.Lock())
        {
            decoded.CopyPixels(new PixelRect(decoded.PixelSize), target.Address, target.RowBytes * target.Size.Height, target.RowBytes);
            var rgba = decoded.Format == PixelFormat.Rgba8888;
            var all = new byte[target.RowBytes * target.Size.Height];
            Marshal.Copy(target.Address, all, 0, all.Length);
            for (var i = 0; i + 3 < all.Length; i += 4)
            {
                if (rgba) (all[i], all[i + 2]) = (all[i + 2], all[i]);
                all[i + 3] = 255; // the photo starts fully solid
            }
            Marshal.Copy(all, 0, target.Address, all.Length);
        }
        using var fb = bmp.Lock();
        int w = fb.Size.Width, h = fb.Size.Height, stride = fb.RowBytes;
        var px = new byte[stride * h];
        Marshal.Copy(fb.Address, px, 0, px.Length);

        // Brightness of the darkest channel, and how coloured the pixel is (B,G,R or R,G,B: alpha is byte 3 either way).
        int Min(int i) => Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
        int Spread(int i) => Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) - Min(i);
        bool Background(int i) => Min(i) >= 200 && Spread(i) < 28;

        var seen = new bool[w * h];
        var queue = new Queue<(int X, int Y)>();
        void Seed(int x, int y)
        {
            if (seen[y * w + x] || !Background(y * stride + x * 4)) return;
            seen[y * w + x] = true;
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
            if (x > 0) Seed(x - 1, y);
            if (x < w - 1) Seed(x + 1, y);
            if (y > 0) Seed(x, y - 1);
            if (y < h - 1) Seed(x, y + 1);
        }
        Marshal.Copy(px, 0, fb.Address, px.Length);
        return bmp;
    }
}
