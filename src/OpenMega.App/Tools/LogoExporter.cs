using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenMega.App.Controls;

namespace OpenMega.App.Tools;

/// <summary>Renders the vector logo mark to PNG files and a multi-size Windows .ico.</summary>
public static class LogoExporter
{
    private static readonly int[] Sizes = [16, 24, 32, 48, 64, 128, 256];

    public static void Export(string dir)
    {
        Directory.CreateDirectory(dir);
        var pngs = new List<(int Size, byte[] Data)>();
        foreach (var size in Sizes.Append(1024))
        {
            var bytes = Render(size);
            File.WriteAllBytes(Path.Combine(dir, $"openmega-{size}.png"), bytes);
            if (size <= 256) pngs.Add((size, bytes));
        }
        File.WriteAllBytes(Path.Combine(dir, "openmega.ico"), BuildIco(pngs));

        // Full logo with the name, for README / GitHub / splash use.
        foreach (var width in new[] { 800, 2400 })
        {
            var logo = new OpenMegaLogo();
            logo.Measure(Size.Infinity);
            var aspect = logo.DesiredSize.Height / logo.DesiredSize.Width;
            var h = (int)Math.Ceiling(width * aspect);
            File.WriteAllBytes(Path.Combine(dir, $"openmega-logo-{width}.png"), RenderControl(logo, width, h));

            // Same logo on the app's dark background (preview / dark README banner).
            var pad = width / 16;
            var banner = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#0B0C10")),
                Padding = new Thickness(pad),
                Child = new OpenMegaLogo(),
            };
            File.WriteAllBytes(Path.Combine(dir, $"openmega-logo-dark-{width}.png"),
                RenderControl(banner, width + 2 * pad, h + 2 * pad));
        }
    }

    private static byte[] Render(int size)
    {
        // Pixel art must land on whole pixels: use the largest whole cell size that fits
        // and center it; only 16px has to scale down.
        // Dark rounded tile behind the mark so the white M reads on light and dark taskbars.
        var inner = size * 0.84;
        var cell = Math.Max(1, (int)(inner / OpenMegaMark.Grid));
        var markPx = size < 32 ? inner : cell * OpenMegaMark.Grid;
        var mark = new OpenMegaMark(scanlines: cell >= 5)
        {
            Width = markPx, Height = markPx,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var tile = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#14161C")),
            CornerRadius = new CornerRadius(size * 0.2),
            Child = mark,
        };
        if (size >= 32) RenderOptions.SetEdgeMode(mark, EdgeMode.Aliased);
        return RenderControl(tile, size, size);
    }

    private static byte[] RenderControl(Control control, int w, int h)
    {
        control.Width = w;
        control.Height = h;
        control.Measure(new Size(w, h));
        control.Arrange(new Rect(0, 0, w, h));
        using var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        rtb.Render(control);
        using var ms = new MemoryStream();
        rtb.Save(ms);
        return ms.ToArray();
    }

    private static byte[] BuildIco(List<(int Size, byte[] Data)> images)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)images.Count);
        var offset = 6 + 16 * images.Count;
        foreach (var (size, data) in images)
        {
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write((uint)data.Length); w.Write((uint)offset);
            offset += data.Length;
        }
        foreach (var (_, data) in images) w.Write(data);
        return ms.ToArray();
    }
}
