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

    /// <summary>Sharp pixels (nearest) or smoothed.</summary>
    public bool Smooth { get; set; }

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
        using (context.PushRenderOptions(new RenderOptions
               {
                   BitmapInterpolationMode = Smooth ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None,
               }))
            context.DrawImage(_bitmap, new Rect(_bitmap.Size), target);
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
