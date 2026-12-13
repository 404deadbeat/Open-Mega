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
    private OpenMega.App.Controls.IntroOverlay? _intro;

    /// <summary>
    /// Right stick: scrolls the screen that's showing (its biggest scrollable area), smoothly,
    /// faster the further the stick is pushed. Not while a game is running.
    /// </summary>
    private async Task TestScroll(int frames)
    {
        for (var k = 0; k < Math.Abs(frames); k++) { ScrollPage(frames > 0 ? -1 : 1); await Task.Delay(16); }
    }

    public void ScrollPage(double amount)
    {
        if (_intro != null || DataContext is not MainViewModel { Launcher.IsPlaying: false }) return;
        var viewer = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(this)
            .OfType<ScrollViewer>()
            .Where(v => v.IsEffectivelyVisible && v.Extent.Height > v.Viewport.Height + 1)
            .OrderByDescending(v => v.Viewport.Height * v.Viewport.Width)
            .FirstOrDefault();
        if (viewer is null) return;
        var step = amount * Math.Abs(amount) * 28; // gentle near the centre, quick when pushed all the way
        var y = Math.Clamp(viewer.Offset.Y - step, 0, viewer.Extent.Height - viewer.Viewport.Height);
        viewer.Offset = viewer.Offset.WithY(y);
    }

    /// <summary>
    /// D-pad and left stick: after a move, the highlighted line (an item whose IsFocused is true) is scrolled into
    /// view in every scrollable list showing, with a little room around it, so the highlight never goes off screen.
    /// </summary>
    private void FollowFocus()
    {
        // The dashboard moves its own tiles (smoothly, sideways); everything else follows the highlight here.
        if (_intro != null || DataContext is not MainViewModel { Launcher.IsPlaying: false } vm || vm.CurrentPage is DashboardViewModel) return;
        foreach (var viewer in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(this).OfType<ScrollViewer>()
                     .Where(v => v.IsEffectivelyVisible && v.Extent.Height > v.Viewport.Height + 1).ToList())
        {
            var item = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(viewer).OfType<Avalonia.Controls.Presenters.ContentPresenter>()
                .FirstOrDefault(c => c.IsEffectivelyVisible && IsHighlighted(c.Content));
            if (item is null) continue;
            const double room = 40; // keeps a section heading above, or the next line's edge below, in sight
            item.BringIntoView(new Rect(0, -room, item.Bounds.Width, item.Bounds.Height + room * 2));
        }
    }

    private static readonly Dictionary<Type, System.Reflection.PropertyInfo?> FocusProperty = [];

    private static bool IsHighlighted(object? item)
    {
        if (item is null) return false;
        var type = item.GetType();
        if (!FocusProperty.TryGetValue(type, out var p))
            FocusProperty[type] = p = type.GetProperty("IsFocused") is { PropertyType: var t } q && t == typeof(bool) ? q : null;
        return p?.GetValue(item) is true;
    }

    /// <summary>While the intro plays, any button or key skips it.</summary>
    public bool SkipIntro()
    {
        if (_intro == null) return false;
        _intro.Skip();
        return true;
    }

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

        // Test runs that mustn't disturb anyone: the window opens off-screen and doesn't take focus.
        if (Offscreen)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(-6000, -6000);
            ShowActivated = false;
        }

        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);

        if (o.Play is { } play)
            Opened += (_, _) =>
            {
                if (DataContext is MainViewModel m)
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "om-play.txt"), m.Launcher.Play(play.Rom, play.System, Path.GetFileNameWithoutExtension(play.Rom), null, 1) ?? "started");
            };

        if (o.Width is null) Opened += (_, _) => ApplyDisplay();

        // The intro, only when the app opens (not for test runs, and not if turned off in Settings).
        if ((o.ScreenshotPath is null && o.Play is null || Environment.GetEnvironmentVariable("OPENMEGA_INTRO") == "1") && settings.Get(ISettingsStore.GlobalScope, SettingsViewModel.IntroKey) != "false")
        {
            _intro = new OpenMega.App.Controls.IntroOverlay();
            Root.Children.Add(_intro);
            _intro.Finished += () => { Root.Children.Remove(_intro); _intro = null; };
            Opened += async (_, _) => { if (_intro != null) await _intro.Play(); };
        }

        if (o.ScreenshotPath is { } shot)
            Opened += async (_, _) => await TakeScreenshotAndExit(shot);
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (SkipIntro()) { e.Handled = true; return; }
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

        // The on-screen keyboard is open: a real keyboard types into it too.
        if (vm.CurrentPage is ProfilesViewModel { Keyboard.IsOpen: true } players && players.Keyboard.TypeKey(e.Key, e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
        {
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
        ApplyDisplay();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel vm)
        {
            vm.FullscreenChanged += SetFullscreen;
            vm.Navigated += () => Dispatcher.UIThread.Post(FollowFocus, DispatcherPriority.Background);
            vm.Settings.DisplayChanged = ApplyDisplay;
            vm.GameMenuShown += show => ShowGameMenu(vm, show);
            vm.WindowRestoreRequested += () =>
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
            };
        }
    }

    /// <summary>
    /// Puts OpenMega on the chosen screen. In full screen the screen switches to the chosen resolution;
    /// in a window the window takes that size. Null when it worked, else why not.
    /// </summary>
    private string? ApplyDisplay()
    {
        if (!OperatingSystem.IsWindows() || _settings is null) return null;
        var screen = Services.DisplayModes.Find(_settings.Get(ISettingsStore.GlobalScope, SettingsViewModel.ScreenKey));
        if (screen is null) return null;
        var mode = Services.DisplayModes.Mode.Parse(_settings.Get(ISettingsStore.GlobalScope, SettingsViewModel.ResolutionKey));
        var full = WindowState == WindowState.FullScreen;

        // Only the screen OpenMega fills in full screen keeps a changed resolution.
        foreach (var d in Services.DisplayModes.All())
            if (d.Device != screen.Device || !full || mode is null) Services.DisplayModes.Restore(d.Device);
        string? error = null;
        if (full && mode is { } m && (screen.Width != m.Width || screen.Height != m.Height || screen.Hz != m.Hz))
            error = Services.DisplayModes.Set(screen.Device, m);
        screen = Services.DisplayModes.Find(screen.Device)!;

        if (full)
        {
            // Leave full screen, move, and fill again: that also picks up a new resolution.
            WindowState = WindowState.Normal;
            Position = new PixelPoint(screen.X + 40, screen.Y + 40);
            WindowState = WindowState.FullScreen;
        }
        else
        {
            var scale = Screens.ScreenFromPoint(new PixelPoint(screen.X + 1, screen.Y + 1))?.Scaling ?? RenderScaling;
            var onScreen = OnScreen(screen);
            if (mode is { } wm)
            {
                Width = Math.Min(wm.Width, screen.Width) / scale;
                Height = Math.Min(wm.Height, screen.Height) / scale;
            }
            if (mode is not null || !onScreen)
            {
                var w = (int)Math.Min(Width * scale, screen.Width);
                var h = (int)Math.Min(Height * scale, screen.Height);
                Position = new PixelPoint(screen.X + (screen.Width - w) / 2, screen.Y + (screen.Height - h) / 2);
            }
        }
        return error;
    }

    private bool OnScreen(Services.DisplayModes.Display s)
    {
        var cx = Position.X + (int)(Bounds.Width * RenderScaling / 2);
        var cy = Position.Y + (int)(Bounds.Height * RenderScaling / 2);
        return cx >= s.X && cx < s.X + s.Width && cy >= s.Y && cy < s.Y + s.Height;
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
        _menu?.Close(); // a hidden menu window would otherwise keep O-Mega running
        base.OnClosed(e);
    }

    private static bool Offscreen => Environment.GetEnvironmentVariable("OPENMEGA_OFFSCREEN") == "1";

    private async Task TakeScreenshotAndExit(string path)
    {
        if (!Offscreen)
        {
            Topmost = true;
            Activate();
        }
        if (Program.Options.OpenScreen is { } screen && DataContext is MainViewModel m) m.Open(screen);
        await Task.Delay(1200 + Program.Options.Wait);

        // Replay scripted input, e.g. --input Right,Right,NextSection
        if (DataContext is MainViewModel vm)
            for (var i = 0; i < Program.Options.Input.Count; i++)
            {
                if (Program.Options.Pauses.TryGetValue(i, out var pause)) await Task.Delay(pause);
                if (Program.Options.Scrolls.TryGetValue(i, out var frames)) await TestScroll(frames);
                vm.HandleInput(Program.Options.Input[i]);
                await Task.Delay(250);
            }
            if (Program.Options.Scrolls.TryGetValue(Program.Options.Input.Count, out var lastScroll)) await TestScroll(lastScroll);
            if (Program.Options.Pauses.TryGetValue(Program.Options.Input.Count, out var last)) await Task.Delay(last);
        if (Program.Options.FakeCart is { } fake && DataContext is MainViewModel fm)
        {
            var parts = fake.Split('|');
            fm.Dashboard.FakeCartridge(parts[0], parts.Length > 1 ? parts[1] : null);
        }
        await Task.Delay(1500);

        var scaling = RenderScaling;
        var size = new PixelSize((int)Math.Round(Bounds.Width * scaling), (int)Math.Round(Bounds.Height * scaling));
        if (Offscreen)
        {
            // Off-screen there's nothing on the screen to copy: Windows draws the window, child windows and all,
            // into the file instead (so an embedded window covering the game shows up, as it would on screen).
            if (TryGetPlatformHandle() is { } handle) Tools.ScreenCapture.SaveWindow(handle.Handle, size, path);
        }
        else Tools.ScreenCapture.SaveRegion(this.PointToScreen(new Point(0, 0)), size, path);
        Close();
    }
}
