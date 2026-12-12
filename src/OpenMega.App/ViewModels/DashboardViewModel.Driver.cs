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
        GameOptionsTitle = "Install the controller driver?";
        _stickyNote = "Remix controllers work best as virtual Xbox controllers: no lag, and your PC controller takes over "
                      + "when they're unplugged. This installs ViGEmBus, a free, open-source driver that comes with O-Mega. "
                      + "Windows asks for permission once.";
        GameOptionsNote = _stickyNote;
        GameOptionsHint = "A choose · ↑↓ move · B not now";
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel("Install now", null, () => _ = RunDriverInstall()));
        GameOptions.Add(new ChoiceViewModel("Not now", null, CloseGameOptions));
        GameOptions.Add(new ChoiceViewModel("Don't ask again", null, () =>
        {
            NeverOfferDriver?.Invoke();
            CloseGameOptions();
            ShowStatus("OK. Settings → Remix controllers in games can install it later.");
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
            ShowStatus(error ?? "Controller driver installed. Remix controllers are virtual Xbox controllers from the next game.");
        }
        finally { _installingDriver = false; }
    }
}
