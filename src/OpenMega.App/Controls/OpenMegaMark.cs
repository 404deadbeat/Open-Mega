using Avalonia.Controls;
using Avalonia.Media;

namespace OpenMega.App.Controls;

/// <summary>
/// OpenMega pixel mark: a 24×24 pixel-art open ring (cyan→violet) around a chunky M,
/// with a cyan "pixel" sitting in the ring's gap. Used for the app icon and as a watermark.
/// </summary>
public sealed class OpenMegaMark : Viewbox
{
    public const int Grid = 24;

    public static readonly Color Cyan = Color.Parse("#22D3C5");
    public static readonly Color Violet = Color.Parse("#7C5CFF");
    public static readonly Color White = Color.Parse("#F2F4F8");

    private static readonly string[] M =
    [
        "##......##",
        "###....###",
        "####..####",
        "##.####.##",
        "##..##..##",
        "##......##",
        "##......##",
        "##......##",
        "##......##",
    ];

    public OpenMegaMark() : this(scanlines: false) { }

    private static Avalonia.Media.Imaging.Bitmap? _bitmap;

    /// <summary>The mark pre-rendered at 240px (10px per pixel-art cell). Use for small or
    /// translucent placements, where drawing hundreds of tiny squares shows seams.</summary>
    public static Avalonia.Media.Imaging.Bitmap Bitmap => _bitmap ??= RenderBitmap();

    private static Avalonia.Media.Imaging.Bitmap RenderBitmap()
    {
        const int size = Grid * 10;
        var mark = new OpenMegaMark { Width = size, Height = size };
        mark.Measure(new Avalonia.Size(size, size));
        mark.Arrange(new Avalonia.Rect(0, 0, size, size));
        var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(size, size));
        rtb.Render(mark);
        return rtb;
    }

    public OpenMegaMark(bool scanlines)
    {
        Stretch = Stretch.Uniform;
        var canvas = new Canvas { Width = Grid, Height = Grid };
        Draw(canvas, 0, 0, 1, scanlines);
        RenderOptions.SetEdgeMode(canvas, EdgeMode.Aliased); // no seams between pixels
        Child = canvas;
    }

    /// <summary>Draws the mark onto any canvas at (x,y) with the given cell size.</summary>
    public static void Draw(Canvas canvas, double x, double y, double cell, bool scanlines)
    {
        const double center = (Grid - 1) / 2.0, rOut = 11.3, rIn = 8.6, gapDeg = 30;
        for (var py = 0; py < Grid; py++)
        {
            for (var px = 0; px < Grid; px++)
            {
                double dx = px - center, dy = py - center;
                var d = Math.Sqrt(dx * dx + dy * dy);
                if (d > rOut || d < rIn) continue;
                var fromDown = Math.Abs(Math.Atan2(dx, dy) * 180 / Math.PI); // 0° = straight down
                if (fromDown < gapDeg) continue;
                // Diagonal gradient bottom-left (cyan) → top-right (violet)
                var t = Math.Clamp((px - py + Grid) / (2.0 * Grid), 0, 1);
                PixelArt.AddRect(canvas, x + px * cell, y + py * cell, cell, cell,
                    new SolidColorBrush(PixelArt.Lerp(Cyan, Violet, t)), scanlines);
            }
        }

        var white = new SolidColorBrush(White);
        for (var r = 0; r < M.Length; r++)
            for (var c = 0; c < M[r].Length; c++)
                if (M[r][c] == '#')
                    PixelArt.AddRect(canvas, x + (7 + c) * cell, y + (7 + r) * cell, cell, cell, white, scanlines);

        // The "pixel" in the gap.
        var cyan = new SolidColorBrush(Cyan);
        for (var r = 0; r < 2; r++)
            for (var c = 0; c < 2; c++)
                PixelArt.AddRect(canvas, x + (11 + c) * cell, y + (20 + r) * cell, cell, cell, cyan, scanlines);
    }
}
