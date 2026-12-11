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
            SetFullscreen(WindowState != WindowState.FullScreen);
            e.Handled = true;
            return;
        }
        if (DataContext is not MainViewModel vm) return;

        // Rebinding a key on the Controls screen: hand it the raw key.
        if (vm.CurrentPage is ControlsViewModel { IsCapturing: true } controls)
        {
            controls.CaptureKey(e.Key);
            e.Handled = true;
            return;
        }

        // Typing in a text box (Emulators screen): keys belong to the box, except Esc to leave it.
        if (e.Source is TextBox && e.Key != Key.Escape) return;

        if (vm.Keys.Lookup(e.Key) is { } a)
        {
            vm.HandleInput(a);
            e.Handled = true;
        }
    }

    private void SetFullscreen(bool full)
    {
        WindowState = full ? WindowState.FullScreen : WindowState.Normal;
        _settings?.Set(ISettingsStore.GlobalScope, SettingsViewModel.FullscreenKey, full ? "true" : "false");
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel vm)
        {
            vm.FullscreenChanged += SetFullscreen;
            vm.WindowRestoreRequested += () =>
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
            };
        }
    }

    private async Task TakeScreenshotAndExit(string path)
    {
        Topmost = true;
        Activate();
        if (Program.Options.OpenScreen is { } screen && DataContext is MainViewModel m) m.Open(screen);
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
