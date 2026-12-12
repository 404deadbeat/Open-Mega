using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace OpenMega.App.Controls;

/// <summary>
/// Full O-Mega logo: pixel mark + slanted pixel wordmark "O-MEGA" with a drop shadow,
/// CRT scanlines and three sunset stripes underneath. Retro 16-bit look, fully vector.
/// </summary>
public sealed class OpenMegaLogo : Viewbox
{
    private const double Cell = 2.4;          // wordmark pixel size, in mark-grid units
    private const double Skew = -11;          // italic slant in degrees

    private static readonly Color Shadow = Color.Parse("#2A124F");
    private static readonly List<Color> OpenRamp = PixelArt.Ramp(7, Colors.White, Color.Parse("#7FF5EA"), OpenMegaMark.Cyan);
    private static readonly List<Color> MegaRamp = PixelArt.Ramp(7,
        Color.Parse("#FFE14D"), Color.Parse("#FF9E3D"), Color.Parse("#FF4F6E"), Color.Parse("#C04CFF"));
    private static readonly Color[] Stripes = [Color.Parse("#FFC53D"), Color.Parse("#FF6A4D"), Color.Parse("#D946EF")];

    public OpenMegaLogo()
    {
        Stretch = Stretch.Uniform;
        Build();
    }

    /// <summary>How big the round mark is next to the words (1 = normal).</summary>
    public double MarkScale
    {
        get => _markScale;
        set { _markScale = value; Build(); }
    }
    private double _markScale = 1;

    private void Build()
    {
        var markSize = OpenMegaMark.Grid * _markScale;
        var textX = markSize + 7;
        var textY = 2.0;
        // A bigger mark: the letters are centred on its M (rows 7 to 16 of the mark's grid).
        var lift = _markScale > 1 ? 2 + 11.5 * _markScale - (textY + 3.5 * Cell) - 0.7 : 0; // 0.7: the drop shadow
        var openW = PixelArt.MeasureWord("O-", Cell); // "O-" in the cyan of the old "OPEN"
        var megaX = textX + openW + 1 * Cell;
        var totalW = megaX + PixelArt.MeasureWord("MEGA", Cell) - textX;

        var root = new Canvas { Width = textX + totalW + 8, Height = Math.Max(28 + lift, 4 + markSize) };

        OpenMegaMark.Draw(root, 0, 2, _markScale, scanlines: true);

        var words = new Canvas
        {
            Width = totalW + 2, Height = 26,
            RenderTransform = new SkewTransform(Skew, 0),
            RenderTransformOrigin = new RelativePoint(0, 1, RelativeUnit.Relative),
        };
        Canvas.SetLeft(words, textX);
        Canvas.SetTop(words, lift);

        // Drop shadow first, then the colored letters on top.
        var shadow = Enumerable.Repeat(Shadow, 7).ToList();
        const double so = Cell * 0.5;
        PixelArt.DrawWord(words, "O-", so, textY + so, Cell, shadow, scanlines: true);
        PixelArt.DrawWord(words, "MEGA", megaX - textX + so, textY + so, Cell, shadow, scanlines: true);
        PixelArt.DrawWord(words, "O-", 0, textY, Cell, OpenRamp, scanlines: true);
        PixelArt.DrawWord(words, "MEGA", megaX - textX, textY, Cell, MegaRamp, scanlines: true);

        // Sunset stripes under the wordmark, getting shorter like speed lines.
        for (var i = 0; i < Stripes.Length; i++)
        {
            var w = totalW * (1 - i * 0.16);
            PixelArt.AddRect(words, totalW - w, textY + 7 * Cell + 2.2 + i * 1.6, w, 1.0,
                new SolidColorBrush(Stripes[i]), scanlines: false);
        }

        root.Children.Add(words);
        RenderOptions.SetEdgeMode(root, EdgeMode.Aliased); // crisp pixel edges, no seams
        Child = root;
    }
}
