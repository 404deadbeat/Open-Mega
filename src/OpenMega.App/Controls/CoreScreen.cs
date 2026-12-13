using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpenMega.Libretro;

namespace OpenMega.App.Controls;

/// <summary>
/// Draws O-Mega's own player's picture: each screen refresh it takes the newest frame from the
/// game thread and draws it in the system's shape (or pixel-perfect), as RetroArch games are placed.
/// </summary>
public sealed class CoreScreen : Control
{
    private CorePlayer? _player;
    private WriteableBitmap? _bitmap;
    private int[] _pixels = [];
    private int _frameNumber = -1;
    private bool _running;

    /// <summary>Where the picture goes in an area of the given size in screen pixels (x, y, width, height).</summary>
    public Func<int, int, (int X, int Y, int W, int H)>? Layout { get; set; }

    /// <summary>The filters O-Mega draws itself (the rest need RetroArch's shaders).</summary>
    public static readonly string[] Filters = ["none", "smooth", "crisp", "scanlines", "crt", "lcd"];

    /// <summary>The filter to draw with, asked each frame so a change shows at once.</summary>
    public Func<string>? Filter { get; set; }

    private RenderTargetBitmap? _crisp;
    private static readonly IBrush Scanline = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0));
    private static readonly IBrush LcdGap = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));

    public void Show(CorePlayer? player)
    {
        _player = player;
        _frameNumber = -1;
        if (player != null && !_running) { _running = true; NextFrame(); }
        InvalidateVisual();
    }

    private void NextFrame()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) { _running = false; return; }
        top.RequestAnimationFrame(_ =>
        {
            if (_player is not { } p || p.HasExited) { _running = false; return; }
            var n = p.CopyFrame(ref _pixels, out var w, out var h, _frameNumber);
            if (n != _frameNumber && w > 0 && h > 0 && _pixels.Length >= w * h)
            {
                _frameNumber = n;
                if (_bitmap is null || _bitmap.PixelSize.Width != w || _bitmap.PixelSize.Height != h)
                {
                    _bitmap?.Dispose();
                    _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, AlphaFormat.Opaque);
                }
                using (var fb = _bitmap.Lock())
                {
                    for (var y = 0; y < h; y++)
                        Marshal.Copy(_pixels, y * w, fb.Address + y * fb.RowBytes, w);
                }
                InvalidateVisual();
            }
            NextFrame();
        });
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_player != null && !_running) { _running = true; NextFrame(); }
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        if (_bitmap is null) return;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var pw = (int)Math.Round(Bounds.Width * scale);
        var ph = (int)Math.Round(Bounds.Height * scale);
        var (x, y, w, h) = Layout?.Invoke(pw, ph) ?? FitAspect(pw, ph);
        var target = new Rect(x / scale, y / scale, w / scale, h / scale);
        var filter = Filter?.Invoke() ?? "";
        var source = (IImage)_bitmap;
        var sourceRect = new Rect(_bitmap.Size);
        var smooth = filter is "smooth" or "crt";
        if (filter == "crisp")
        {
            // Sharp-bilinear: blown up to a whole number of times with sharp pixels, then smoothed the rest of
            // the way, so pixels stay even without blurring.
            var k = Math.Max(1, Math.Min(w / _bitmap.PixelSize.Width, h / _bitmap.PixelSize.Height));
            var size = new PixelSize(_bitmap.PixelSize.Width * k, _bitmap.PixelSize.Height * k);
            if (_crisp is null || _crisp.PixelSize != size) { _crisp?.Dispose(); _crisp = new RenderTargetBitmap(size); }
            using (var c = _crisp.CreateDrawingContext())
            using (c.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                c.DrawImage(_bitmap, sourceRect, new Rect(0, 0, size.Width, size.Height));
            source = _crisp;
            sourceRect = new Rect(0, 0, size.Width, size.Height);
            smooth = true;
        }
        using (context.PushRenderOptions(new RenderOptions
               {
                   BitmapInterpolationMode = smooth ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None,
               }))
            context.DrawImage(source, sourceRect, target);

        // Lines drawn over the picture: one per row of the game's pixels (and per column for LCD).
        var rows = _bitmap.PixelSize.Height;
        var cols = _bitmap.PixelSize.Width;
        var rowH = target.Height / rows;
        if (filter is "scanlines" or "crt" && rowH >= 2 / scale)
            for (var r = 0; r < rows; r++)
                context.FillRectangle(Scanline, new Rect(target.X, target.Y + (r + 0.6) * rowH, target.Width, rowH * 0.4));
        if (filter == "lcd" && rowH >= 3 / scale)
        {
            var colW = target.Width / cols;
            var line = Math.Max(1 / scale, rowH * 0.15);
            for (var r = 1; r < rows; r++)
                context.FillRectangle(LcdGap, new Rect(target.X, target.Y + r * rowH - line / 2, target.Width, line));
            for (var c = 1; c < cols; c++)
                context.FillRectangle(LcdGap, new Rect(target.X + c * colW - line / 2, target.Y, line, target.Height));
        }
        if (filter == "crt")
        {
            // The darker edges of a curved tube.
            var glow = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.65), new GradientStop(Color.FromArgb(120, 0, 0, 0), 1) },
            };
            context.FillRectangle(glow, target);
        }
    }

    private (int, int, int, int) FitAspect(int width, int height)
    {
        var aspect = _player?.AspectRatio is > 0 and var a ? a : 4f / 3;
        var h = height;
        var w = (int)Math.Round(h * aspect);
        if (w > width) { w = width; h = (int)Math.Round(w / aspect); }
        return ((width - w) / 2, (height - h) / 2, w, h);
    }
}
