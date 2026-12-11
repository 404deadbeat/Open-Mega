using Avalonia;
using Avalonia.Controls;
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
    }

    private static byte[] Render(int size)
    {
        // Small sizes get a little padding so the ring isn't clipped.
        var mark = new OpenMegaMark { Width = size, Height = size };
        mark.Measure(new Size(size, size));
        mark.Arrange(new Rect(0, 0, size, size));
        using var rtb = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        rtb.Render(mark);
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
