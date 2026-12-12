using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace OpenMega.App.Controls;

/// <summary>Helpers for OpenMega's retro pixel-art branding. Everything is drawn as vector
/// rectangles, so it stays crisp at any size; the small vertical gap per pixel row gives a CRT scanline look.</summary>
internal static class PixelArt
{
    public const double ScanlineFill = 0.86;

    /// <summary>Bold 7-row pixel glyphs (original OpenMega lettering).</summary>
    public static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['-'] = ["....", "....", "....", "####", "....", "....", "...."],
        ['O'] = [".####.", "##..##", "##..##", "##..##", "##..##", "##..##", ".####."],
        ['P'] = ["#####.", "##..##", "##..##", "#####.", "##....", "##....", "##...."],
        ['E'] = ["######", "##....", "##....", "#####.", "##....", "##....", "######"],
        ['N'] = ["##..##", "###.##", "###.##", "######", "##.###", "##.###", "##..##"],
        ['M'] = ["##...##", "###.###", "#######", "##.#.##", "##...##", "##...##", "##...##"],
        ['G'] = [".####.", "##..##", "##....", "##.###", "##..##", "##..##", ".#####"],
        ['A'] = [".####.", "##..##", "##..##", "######", "##..##", "##..##", "##..##"],
    };

    public static double MeasureWord(string word, double cell) =>
        word.Sum(ch => Glyphs[ch][0].Length + 1) * cell - cell;

    /// <summary>Adds a word's pixels to the canvas. rowColors gives one color per glyph row.</summary>
    public static double DrawWord(Canvas canvas, string word, double x, double y, double cell,
                                  IReadOnlyList<Color> rowColors, bool scanlines)
    {
        foreach (var ch in word)
        {
            var g = Glyphs[ch];
            for (var r = 0; r < g.Length; r++)
            {
                var brush = new SolidColorBrush(rowColors[Math.Min(r, rowColors.Count - 1)]);
                // Merge horizontal runs into one rectangle per run.
                var c = 0;
                while (c < g[r].Length)
                {
                    if (g[r][c] != '#') { c++; continue; }
                    var start = c;
                    while (c < g[r].Length && g[r][c] == '#') c++;
                    AddRect(canvas, x + start * cell, y + r * cell, (c - start) * cell, cell, brush, scanlines);
                }
            }
            x += (g[0].Length + 1) * cell;
        }
        return x - cell;
    }

    public static void AddRect(Canvas canvas, double x, double y, double w, double h, IBrush fill, bool scanlines)
    {
        var rect = new Rectangle { Width = w, Height = scanlines ? h * ScanlineFill : h, Fill = fill };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        canvas.Children.Add(rect);
    }

    public static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static List<Color> Ramp(int count, params Color[] stops)
    {
        var list = new List<Color>(count);
        for (var i = 0; i < count; i++)
        {
            var t = count == 1 ? 0 : i / (double)(count - 1) * (stops.Length - 1);
            var s = Math.Min((int)t, stops.Length - 2);
            list.Add(Lerp(stops[s], stops[s + 1], t - s));
        }
        return list;
    }
}
