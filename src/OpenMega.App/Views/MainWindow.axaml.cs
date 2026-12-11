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

        if (o.Play is { } play)
            Opened += (_, _) =>
            {
                if (DataContext is MainViewModel m)
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "om-play.txt"), m.Launcher.Play(play.Rom, play.System, Path.GetFileNameWithoutExtension(play.Rom), null, 1) ?? "started");
            };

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
            vm.GameMenuShown += show => ShowGameMenu(vm, show);
            vm.WindowRestoreRequested += () =>
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
            };
        }
    }

    private GameMenuWindow? _menu;

    /// <summary>The in-game menu floats over this window, on top of the emulator's picture.</summary>
    private void ShowGameMenu(MainViewModel vm, bool show)
    {
        if (show)
        {
            if (_menu == null)
            {
                _menu = new GameMenuWindow { DataContext = vm.GameMenu };
                _menu.AddHandler(KeyDownEvent, (_, e) =>
                {
                    if (vm.Keys.Lookup(e.Key) is { } a) { vm.HandleInput(a); e.Handled = true; }
                }, RoutingStrategies.Tunnel);
                _menu.Closed += (_, _) => _menu = null;
            }
            _menu.Cover(this);
            _menu.Topmost = Topmost;
            if (!_menu.IsVisible) _menu.Show(this);
            _menu.Activate();
        }
        else if (_menu != null)
        {
            _menu.Hide();
            Activate();
            if (OperatingSystem.IsWindows() && vm.Game is GameViewModel { Session.Window: var w and not 0 })
                Services.NativeWindows.Focus(w);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_menu is { IsVisible: true } && (change.Property == ClientSizeProperty || change.Property == WindowStateProperty))
            _menu.Cover(this);
    }

    protected override void OnClosed(EventArgs e)
    {
        _menu?.Close(); // a hidden menu window would otherwise keep OpenMega running
        base.OnClosed(e);
    }

    private async Task TakeScreenshotAndExit(string path)
    {
        Topmost = true;
        Activate();
        if (Program.Options.OpenScreen is { } screen && DataContext is MainViewModel m) m.Open(screen);
        await Task.Delay(1200 + Program.Options.Wait);

        // Replay scripted input, e.g. --input Right,Right,NextSection
        if (DataContext is MainViewModel vm)
            foreach (var a in Program.Options.Input)
            {
                vm.HandleInput(a);
                await Task.Delay(250);
            }
        if (Program.Options.FakeCart is { } fake && DataContext is MainViewModel fm)
        {
            var parts = fake.Split('|');
            fm.Dashboard.FakeCartridge(parts[0], parts.Length > 1 ? parts[1] : null);
        }
        await Task.Delay(1500);

        var scaling = RenderScaling;
        var origin = this.PointToScreen(new Point(0, 0));
        var size = new PixelSize((int)Math.Round(Bounds.Width * scaling), (int)Math.Round(Bounds.Height * scaling));
        Tools.ScreenCapture.SaveRegion(origin, size, path);
        Close();
    }
}
