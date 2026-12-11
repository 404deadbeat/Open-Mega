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
            for (var i = 0; i < 400 && generation == _generation && !session.Process.HasExited; i++)
            {
                var hwnd = NativeWindows.FindProcessWindow(session.Process.Id);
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
                    return;
                }
                await Task.Delay(50);
            }
        });
    }

    public void End()
    {
        _generation++;
        Session = null;
    }
}
