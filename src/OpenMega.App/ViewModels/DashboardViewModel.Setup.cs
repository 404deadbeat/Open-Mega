namespace OpenMega.App.ViewModels;

/// <summary>The first-start offer to download and set up the player's emulators (nothing set up yet).</summary>
public partial class DashboardViewModel
{
    /// <summary>Runs the setup with progress text: null when done, otherwise why not (set by the main view model).</summary>
    public Func<IProgress<string>, CancellationToken, Task<string?>>? SetUpEmulators { get; set; }

    /// <summary>"Use my own RetroArch": opens the Emulators screen (set by the main view model).</summary>
    public Action? UseOwnEmulators { get; set; }

    /// <summary>"Don't ask again" (set by the main view model).</summary>
    public Action? NeverOfferEmulatorSetup { get; set; }

    /// <summary>Set while the setup runs: B stops it.</summary>
    private CancellationTokenSource? _setupCts;

    /// <summary>The download size for the question (set by the main view model).</summary>
    public string EmulatorDownloadSize { get; set; } = "about 43 MB";

    public void OfferEmulatorSetup()
    {
        if (IsGameOptionsOpen || SetUpEmulators is null) return;
        _optionsBack = null;
        _confirmDelete = false;
        _askingEject = false;
        GameOptionsTitle = "Set up the emulators?";
        _stickyNote = "O-Mega plays games with its own player. It can download the emulators it uses for each system now "
                      + $"({EmulatorDownloadSize}, from libretro's official site) and set them up. It takes a minute. "
                      + "Your games and BIOS files are still your own. Already have RetroArch? You can use it instead.";
        GameOptionsNote = _stickyNote;
        GameOptionsHint = "A choose · ↑↓ move · B not now";
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel("Download and set up", null, () => _ = RunEmulatorSetup()));
        GameOptions.Add(new ChoiceViewModel("Use my own RetroArch", null, () => { CloseGameOptions(); UseOwnEmulators?.Invoke(); }));
        GameOptions.Add(new ChoiceViewModel("Not now", null, CloseGameOptions));
        GameOptions.Add(new ChoiceViewModel("Don't ask again", null, () =>
        {
            NeverOfferEmulatorSetup?.Invoke();
            CloseGameOptions();
            ShowStatus("OK. Settings → Emulators can set them up later.");
        }));
        GameOptionIndex = -1;
        GameOptionIndex = 0;
        IsGameOptionsOpen = true;
    }

    private async Task RunEmulatorSetup()
    {
        if (_setupCts != null || SetUpEmulators is null) return;
        using var cts = new CancellationTokenSource();
        _setupCts = cts;
        GameOptionsTitle = "Setting up the emulators";
        GameOptionsHint = "B stop";
        GameOptions.Clear();
        _stickyNote = "Starting…";
        GameOptionsNote = _stickyNote;
        var progress = new Progress<string>(text => { _stickyNote = text; GameOptionsNote = text; });
        try
        {
            var error = await SetUpEmulators(progress, cts.Token);
            CloseGameOptions();
            ShowStatus(error ?? "Emulators set up. Add your games and press A to play.");
        }
        finally { _setupCts = null; }
    }

    /// <summary>B while the setup runs: stop it.</summary>
    private bool StopEmulatorSetup()
    {
        if (_setupCts is not { } cts) return false;
        cts.Cancel();
        _stickyNote = "Stopping…";
        GameOptionsNote = _stickyNote;
        return true;
    }
}
