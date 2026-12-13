namespace OpenMega.App.ViewModels;

public partial class DashboardViewModel
{
    /// <summary>Closes O-Mega the normal way (games, controllers and the Remix link are shut down first).</summary>
    public Action? PowerDown { get; set; }

    /// <summary>Power Down in the side menu: asks first, so a stray press doesn't close O-Mega.</summary>
    public void OfferPowerDown()
    {
        if (IsGameOptionsOpen || PowerDown is null) return;
        _optionsBack = null;
        _confirmDelete = false;
        _askingEject = false;
        GameOptionsTitle = "Power down O-Mega?";
        _stickyNote = "O-Mega closes safely: a running game saves and closes first, and controllers and USB hardware are let go.";
        GameOptionsNote = _stickyNote;
        GameOptionsHint = "A choose · ↑↓ move · B cancel";
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel("Power down", null, () =>
        {
            _setupCts?.Cancel(); // an emulator download in progress stops cleanly
            CloseGameOptions();
            PowerDown?.Invoke();
        }));
        GameOptions.Add(new ChoiceViewModel("Cancel", null, CloseGameOptions));
        GameOptionIndex = -1;
        GameOptionIndex = 1; // Cancel is picked to start with
        IsGameOptionsOpen = true;
    }
}
