using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using OpenMega.App.ViewModels;
using OpenMega.Core.Models;
using OpenMega.Core.Services;

namespace OpenMega.App.Views;

public partial class MainWindow : Window
{
    private readonly ISettingsStore? _settings;

    public MainWindow() => InitializeComponent();

    public MainWindow(ISettingsStore settings) : this()
    {
        _settings = settings;

        var iconUri = new Uri("avares://OpenMega/Assets/openmega.ico");
        if (AssetLoader.Exists(iconUri)) Icon = new WindowIcon(AssetLoader.Open(iconUri));

        var o = Program.Options;
        if (o.Width is { } w && o.Height is { } h) { Width = w; Height = h; }
        else if (!o.Windowed && settings.Get(ISettingsStore.GlobalScope, "video.fullscreen") == "true")
            WindowState = WindowState.FullScreen;

        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);

        if (o.ScreenshotPath is { } shot)
            Opened += async (_, _) => await TakeScreenshotAndExit(shot);
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            var full = WindowState != WindowState.FullScreen;
            WindowState = full ? WindowState.FullScreen : WindowState.Normal;
            _settings?.Set(ISettingsStore.GlobalScope, "video.fullscreen", full ? "true" : "false");
            e.Handled = true;
            return;
        }

        InputAction? action = e.Key switch
        {
            Key.Left or Key.A => InputAction.Left,
            Key.Right or Key.D => InputAction.Right,
            Key.Up or Key.W => InputAction.Up,
            Key.Down or Key.S => InputAction.Down,
            Key.Enter or Key.Space => InputAction.Confirm,
            Key.Escape or Key.Back or Key.B => InputAction.Back,
            Key.F or Key.Y => InputAction.Favorite,
            Key.Q or Key.PageUp => InputAction.PreviousSection,
            Key.E or Key.PageDown or Key.Tab => InputAction.NextSection,
            Key.M or Key.F1 => InputAction.Menu,
            Key.G or Key.F2 => InputAction.AddGames,
            _ => null,
        };

        if (action is { } a && DataContext is MainViewModel vm)
        {
            vm.HandleInput(a);
            e.Handled = true;
        }
    }

    private async Task TakeScreenshotAndExit(string path)
    {
        Topmost = true;
        Activate();
        await Task.Delay(1200);

        // Replay scripted input, e.g. --input Right,Right,NextSection
        if (DataContext is MainViewModel vm)
            foreach (var a in Program.Options.Input)
            {
                vm.HandleInput(a);
                await Task.Delay(250);
            }
        await Task.Delay(700);

        var scaling = RenderScaling;
        var origin = this.PointToScreen(new Point(0, 0));
        var size = new PixelSize((int)Math.Round(Bounds.Width * scaling), (int)Math.Round(Bounds.Height * scaling));
        Tools.ScreenCapture.SaveRegion(origin, size, path);
        Close();
    }
}
