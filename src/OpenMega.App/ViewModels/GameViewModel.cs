using System.Runtime.Versioning;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenMega.App.Services;
using OpenMega.Core.Systems;

namespace OpenMega.App.ViewModels;

/// <summary>The game screen: the emulator's picture, inside OpenMega.</summary>
[SupportedOSPlatform("windows")]
public partial class GameViewModel : ViewModelBase
{
    private int _generation;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string SystemName { get; set; } = "";
    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial string LoadingText { get; set; } = "Starting…";

    public GameSession? Session { get; private set; }

    /// <summary>The display choices for this system (set by the main view model).</summary>
    public Func<string, OpenMega.Core.Emulation.DisplayOptions>? DisplayFor { get; set; }

    /// <summary>Where the picture goes in the game spot: RetroArch games get the system's shape; others fill it.</summary>
    public (int X, int Y, int W, int H) Layout(int width, int height) =>
        Session is { IsRetroArch: true } or { IsBuiltIn: true } && Session is { } s && DisplayFor?.Invoke(s.SystemId) is { } d
            ? d.Viewport(width, height, s.SystemId, s.Player?.Turned == true)
            : (0, 0, width, height);

    /// <summary>The screen shape or pixel-perfect changed: the view reshapes the game.</summary>
    public event Action? LayoutChanged;
    public void NotifyLayout() => LayoutChanged?.Invoke();

    /// <summary>True while O-Mega's own player runs the game (its picture is drawn by O-Mega, not a window).</summary>
    [ObservableProperty] public partial bool IsBuiltIn { get; set; }

    /// <summary>
    /// The slot for an emulator's own window: only once it's loaded, and never for O-Mega's player. The slot is a real
    /// window, so it would cover the player's picture (a grey screen).
    /// </summary>
    public bool ShowsWindowHost => !IsLoading && !IsBuiltIn;
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowsWindowHost));
    partial void OnIsBuiltInChanged(bool value) => OnPropertyChanged(nameof(ShowsWindowHost));

    /// <summary>O-Mega's own player is running: the view starts drawing its picture (UI thread).</summary>
    public event Action<OpenMega.Libretro.CorePlayer>? PlayerReady;

    /// <summary>The emulator's window is ready to be shown (UI thread).</summary>
    public event Action<nint>? WindowFound;

    public void Begin(GameSession session)
    {
        Session = session;
        Title = session.Title;
        SystemName = KnownSystems.Get(session.SystemId).Name;
        IsLoading = true;
        LoadingText = $"Starting {session.Emulator.Name}…";
        var generation = ++_generation;
        IsBuiltIn = session.Player != null;
        if (session.Player is { } player)
        {
            // O-Mega's own player: no window to wait for, just the first picture.
            _ = Task.Run(() =>
            {
                var ok = player.WaitUntilReady(30000);
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _generation) return;
                    if (!ok) { LoadingText = player.Error ?? "The game didn't start."; return; }
                    IsLoading = false;
                    PlayerReady?.Invoke(player);
                });
            });
            return;
        }
        if (session.Process is not { } process) return;
        _ = Task.Run(async () =>
        {
            // Wait for the emulator's window, then hand it to the view.
            var pid = process.Id;
            for (var i = 0; i < 400 && generation == _generation && !process.HasExited; i++)
            {
                NativeWindows.HideFromTaskbar(pid); // only O-Mega's button on the taskbar
                var hwnd = NativeWindows.FindProcessWindow(pid);
                if (hwnd != 0)
                {
                    session.Window = hwnd;
                    await Task.Delay(150); // let it finish creating its picture
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (generation != _generation) return;
                        IsLoading = false; // shows the game spot first, so it exists to take the window
                        WindowFound?.Invoke(hwnd);
                    });
                    break;
                }
                await Task.Delay(50);
            }
            // Emulators sometimes open more windows later; keep them off the taskbar too.
            while (generation == _generation && !process.HasExited)
            {
                NativeWindows.HideFromTaskbar(pid);
                await Task.Delay(1000);
            }
        });
    }

    public void End()
    {
        _generation++;
        IsBuiltIn = false;
        Session = null;
    }
}
