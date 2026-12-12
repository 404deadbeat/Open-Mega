using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;

namespace OpenMega.App.Controls;

/// <summary>
/// The intro played when OpenMega opens: the ring mark spins in, the wordmark wipes across,
/// the sunset stripes sweep out, a flash, then it fades to the dashboard. Any button skips it.
/// </summary>
public sealed partial class IntroOverlay : Grid
{
    private static readonly Color Back = Color.Parse("#06070C");
    private readonly OpenMegaMark _mark;
    private readonly Panel _logoBox;
    private readonly Border _cover;
    private readonly Border _flash;
    private readonly Rectangle[] _stripes;
    private readonly TaskCompletionSource _done = new();
    private bool _ending;

    /// <summary>The intro has finished (or was skipped) and is gone.</summary>
    public event Action? Finished;

    public IntroOverlay()
    {
        Background = new SolidColorBrush(Back);
        ClipToBounds = true;

        var center = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        // The mark alone, spinning in at the centre.
        _mark = new OpenMegaMark
        {
            Width = 220, Height = 220,
            Opacity = 0,
            RenderTransform = TransformOperations.Parse("scale(0.2) rotate(-270deg)"),
            Transitions =
            [
                new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(500) },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(900), Easing = new BackEaseOut() },
            ],
        };

        // The full logo, revealed left to right by sliding a cover off it.
        _logoBox = new Panel { Width = 900, Height = 190, ClipToBounds = true, Opacity = 0 };
        _logoBox.Children.Add(new OpenMegaLogo());
        _cover = new Border
        {
            Background = new SolidColorBrush(Back),
            RenderTransform = TransformOperations.Parse("translateX(0px)"),
            Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(650), Easing = new CubicEaseInOut() }],
        };
        _logoBox.Children.Add(_cover);

        center.Children.Add(_logoBox);
        center.Children.Add(_mark);

        // Sunset stripes that sweep across the screen under the logo.
        var stripes = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 300, 0, 0) };
        _stripes = new[] { "#FFC53D", "#FF6A4D", "#D946EF" }.Select((c, i) => new Rectangle
        {
            Height = 8,
            Fill = new SolidColorBrush(Color.Parse(c)),
            Margin = new Thickness(i * 120, 0, 0, 0),
            RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            RenderTransform = TransformOperations.Parse("scaleX(0)"),
            Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(550), Easing = new QuarticEaseOut() }],
        }).ToArray();
        foreach (var s in _stripes) stripes.Children.Add(s);

        _flash = new Border
        {
            Background = Brushes.White, Opacity = 0, IsHitTestVisible = false,
            Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }],
        };

        Children.Add(stripes);
        Children.Add(center);
        Children.Add(_flash);

        Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(600) }];
    }

    /// <summary>Plays the intro; returns once it is gone.</summary>
    public async Task Play()
    {
        _ = Run();
        await _done.Task;
    }

    private async Task Run()
    {
        try
        {
            IntroSound.Play();
            await Step(250);
            // 1. The ring spins in.
            _mark.Opacity = 1;
            _mark.RenderTransform = TransformOperations.Parse("scale(1) rotate(0deg)");
            await Step(1000);
            // 2. The ring hands over to the full logo, which wipes in.
            _mark.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(250) },
                                 new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(300) }];
            _mark.Opacity = 0;
            _mark.RenderTransform = TransformOperations.Parse("scale(0.4) rotate(0deg)");
            _logoBox.Opacity = 1;
            _cover.RenderTransform = TransformOperations.Parse("translateX(920px)");
            await Step(450);
            // 3. Stripes sweep across, one after another.
            foreach (var s in _stripes)
            {
                s.RenderTransform = TransformOperations.Parse("scaleX(1)");
                await Step(90);
            }
            await Step(200);
            // 4. A quick flash as it all lands.
            _flash.Opacity = 0.35;
            await Step(130);
            _flash.Opacity = 0;
            await Step(1500);
        }
        catch (OperationCanceledException) { }
        await End();
    }

    private async Task Step(int ms)
    {
        if (_ending) throw new OperationCanceledException();
        await Task.Delay(ms);
        if (_ending) throw new OperationCanceledException();
    }

    /// <summary>Skips to the end: fades straight to the dashboard.</summary>
    public void Skip() => _ = End();

    private async Task End()
    {
        if (_done.Task.IsCompleted || (_ending && Opacity == 0)) return;
        _ending = true;
        Opacity = 0;
        IntroSound.FadeOut();
        await Task.Delay(620);
        if (_done.TrySetResult())
        {
            IsVisible = false;
            Finished?.Invoke();
        }
    }
}

/// <summary>The intro's chime: a rising pixel arpeggio into a shimmering chord, made on the fly.</summary>
internal static partial class IntroSound
{
    private const int Rate = 44100;
    private static byte[]? _wav;
    private static GCHandle _pin;

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(nint sound, nint module, uint flags);

    private const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;

    public static void Play()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            _wav ??= Build();
            if (!_pin.IsAllocated) _pin = GCHandle.Alloc(_wav, GCHandleType.Pinned);
            PlaySound(_pin.AddrOfPinnedObject(), 0, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch (Exception) { /* no sound is fine */ }
    }

    /// <summary>Skipping stops the chime.</summary>
    public static void FadeOut()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { PlaySound(0, 0, 0); } catch (Exception) { }
    }

    private static byte[] Build()
    {
        var length = (int)(Rate * 3.4);
        var mix = new float[length];

        // Rising arpeggio (G4 C5 E5 G5 C6) as the ring spins in: soft square-ish blips.
        double[] arp = [392.00, 523.25, 659.25, 783.99, 1046.50];
        for (var i = 0; i < arp.Length; i++)
            AddTone(mix, 0.25 + i * 0.11, 0.22, arp[i], 0.22, square: true);

        // As the logo lands: a C-major chord with a slow, shimmering fade.
        double[] chord = [261.63, 523.25, 659.25, 783.99, 1046.50, 1567.98];
        foreach (var f in chord) AddTone(mix, 1.30, 2.0, f, 0.13, square: false);
        AddTone(mix, 1.30, 0.6, 2093.0, 0.05, square: true); // sparkle on top

        var peak = mix.Max(Math.Abs);
        var scale = peak > 0 ? 0.8f / peak : 1f;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + length * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(length * 2);
        foreach (var s in mix) w.Write((short)Math.Clamp(s * scale * short.MaxValue, short.MinValue, short.MaxValue));
        return ms.ToArray();
    }

    private static void AddTone(float[] mix, double start, double seconds, double freq, double volume, bool square)
    {
        var from = (int)(start * Rate);
        var count = (int)(seconds * Rate);
        for (var n = 0; n < count && from + n < mix.Length; n++)
        {
            var t = n / (double)Rate;
            var phase = 2 * Math.PI * freq * t;
            // A few odd harmonics for a chiptune edge, or a pure tone with gentle vibrato.
            var v = square
                ? Math.Sin(phase) + Math.Sin(3 * phase) / 3 + Math.Sin(5 * phase) / 5
                : Math.Sin(phase + 0.003 * freq * Math.Sin(2 * Math.PI * 5 * t) / 5);
            var attack = Math.Min(1, t / 0.006);
            var decay = Math.Exp(-t * (square ? 9 : 1.9));
            mix[from + n] += (float)(v * volume * attack * decay);
        }
    }
}
