namespace OpenMega.App.ViewModels;

/// <summary>The first-time offer to install the controller driver (ViGEmBus) that ships with O-Mega.</summary>
public partial class DashboardViewModel
{
    /// <summary>A note that stays while moving through the list (the normal one clears).</summary>
    private string? _stickyNote;

    /// <summary>Installs the driver: null when done, otherwise why not (set by the main view model).</summary>
    public Func<Task<string?>>? InstallControllerDriver { get; set; }

    /// <summary>"Don't ask again" was chosen (set by the main view model).</summary>
    public Action? NeverOfferDriver { get; set; }

    /// <summary>Whether the offer can be shown now: nothing else is open on the dashboard.</summary>
    public bool CanOfferDriver => !IsGameOptionsOpen;

    public void OfferControllerDriver()
    {
        if (IsGameOptionsOpen || InstallControllerDriver is null) return;
        _optionsBack = null;
        _confirmDelete = false;
        _askingEject = false;
        GameOptionsTitle = "Install the controller driver (ViGEmBus)?";
        _stickyNote = "ViGEmBus is a free, open-source Windows driver that comes with O-Mega. It lets O-Mega show the "
                      + "controllers plugged into your Module Loader to other programs as ordinary Xbox controllers.\n\n"
                      + "You only need it for games that run outside O-Mega's own player, in RetroArch or xemu: there it means "
                      + "less lag, and your PC controller takes over when a Module Loader controller is unplugged. Games in O-Mega's "
                      + "player don't need it, and without it RetroArch games still get Module Loader controllers another way.\n\n"
                      + "Installing asks Windows for permission once. You can install it later in Settings, and remove it "
                      + "from Windows' Installed apps list.";
        GameOptionsNote = _stickyNote;
        GameOptionsHint = "A choose · ↑↓ move · B ask me next time";
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel("Yes, install it", null, () => _ = RunDriverInstall()));
        GameOptions.Add(new ChoiceViewModel("No thanks", null, () =>
        {
            NeverOfferDriver?.Invoke();
            CloseGameOptions();
            ShowStatus("OK. Settings → Module Loader controllers in games can install it any time.");
        }));
        GameOptionIndex = -1;
        GameOptionIndex = 0;
        IsGameOptionsOpen = true;
    }

    private bool _installingDriver;

    private async Task RunDriverInstall()
    {
        if (_installingDriver || InstallControllerDriver is null) return;
        _installingDriver = true;
        _stickyNote = "Installing… Approve Windows' permission prompt (it may be blinking on the taskbar).";
        GameOptionsNote = _stickyNote;
        try
        {
            var error = await InstallControllerDriver();
            CloseGameOptions();
            ShowStatus(error ?? "Controller driver installed. Module Loader controllers are virtual Xbox controllers from the next game.");
        }
        finally { _installingDriver = false; }
    }
}
