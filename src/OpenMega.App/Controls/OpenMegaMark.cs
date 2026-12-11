using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace OpenMega.App.Controls;

/// <summary>
/// OpenMega logo mark: an open ring (the "Open"), a bold M, and a cyan pixel in the ring's gap.
/// Pure vector built in code, so it renders crisply at any size (including 4K) and can be
/// exported to PNG/ICO without a window.
/// </summary>
public sealed class OpenMegaMark : Viewbox
{
    public static readonly Color Cyan = Color.Parse("#22D3C5");
    public static readonly Color Violet = Color.Parse("#7C5CFF");
    public static readonly Color White = Color.Parse("#F2F4F8");

    public OpenMegaMark()
    {
        Stretch = Stretch.Uniform;
        var canvas = new Canvas { Width = 256, Height = 256 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 79.2,219.8 A 104,104 0 1 1 176.8,219.8"),
            StrokeThickness = 22,
            StrokeLineCap = PenLineCap.Round,
            Stroke = new LinearGradientBrush
            {
                StartPoint = new Avalonia.RelativePoint(0, 1, Avalonia.RelativeUnit.Relative),
                EndPoint = new Avalonia.RelativePoint(1, 0, Avalonia.RelativeUnit.Relative),
                GradientStops = { new GradientStop(Cyan, 0), new GradientStop(Violet, 1) },
            },
        });

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 84,170 L 84,92 L 128,140 L 172,92 L 172,170"),
            Stroke = new SolidColorBrush(White),
            StrokeThickness = 22,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        });

        var pixel = new Rectangle { Width = 22, Height = 22, RadiusX = 5, RadiusY = 5, Fill = new SolidColorBrush(Cyan) };
        Canvas.SetLeft(pixel, 117);
        Canvas.SetTop(pixel, 203);
        canvas.Children.Add(pixel);

        Child = canvas;
    }
}
