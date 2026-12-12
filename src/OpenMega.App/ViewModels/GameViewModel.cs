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
        Session is { IsRetroArch: true } s && DisplayFor?.Invoke(s.SystemId) is { } d
            ? d.Viewport(width, height, s.SystemId)
            : (0, 0, width, height);

    /// <summary>The screen shape or pixel-perfect changed: the view reshapes the game.</summary>
    public event Action? LayoutChanged;
    public void NotifyLayout() => LayoutChanged?.Invoke();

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
        _ = Task.Run(async () =>
        {
            // Wait for the emulator's window, then hand it to the view.
            var pid = session.Process.Id;
            for (var i = 0; i < 400 && generation == _generation && !session.Process.HasExited; i++)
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
            while (generation == _generation && !session.Process.HasExited)
            {
                NativeWindows.HideFromTaskbar(pid);
                await Task.Delay(1000);
            }
        });
    }

    public void End()
    {
        _generation++;
        Session = null;
    }
}
