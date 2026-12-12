using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using OpenMega.App.Services;

namespace OpenMega.App.Controls;

/// <summary>A spot in O-Mega's window where an emulator's own window is shown.</summary>
[SupportedOSPlatform("windows")]
public class EmulatorHost : NativeControlHost
{
    private nint _host;
    private nint _child;

    /// <summary>
    /// Where the game's picture goes inside this spot (width, height in pixels → x, y, w, h).
    /// Null fills the whole spot. Changing it and calling <see cref="Relayout"/> reshapes the game live.
    /// </summary>
    public Func<int, int, (int X, int Y, int W, int H)>? Layout { get; set; }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _host = NativeWindows.CreateHost(parent.Handle);
        if (_child != 0) Embed();
        return new PlatformHandle(_host, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        NativeWindows.Destroy(_host);
        _host = 0;
    }

    /// <summary>Takes the emulator's window in (now, or as soon as this spot exists) and fills the spot with it.</summary>
    public void Attach(nint child)
    {
        _child = child;
        if (_host != 0) Embed();
    }

    private void Embed()
    {
        var (w, h) = PixelSize();
        NativeWindows.Embed(_child, _host, Math.Max(w, 1), Math.Max(h, 1));
        Relayout();
        NativeWindows.Focus(_child);
    }

    /// <summary>Sizes and places the game's window for the current <see cref="Layout"/>.</summary>
    public void Relayout()
    {
        if (!NativeWindows.Exists(_child)) return;
        var (w, h) = PixelSize();
        var (x, y, cw, ch) = Layout?.Invoke(w, h) ?? (0, 0, w, h);
        NativeWindows.Place(_child, x, y, cw, ch);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Relayout();
    }

    private (int, int) PixelSize()
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        return ((int)Math.Round(Bounds.Width * scale), (int)Math.Round(Bounds.Height * scale));
    }
}
