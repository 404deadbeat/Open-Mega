using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.Core.Models;
using OpenMega.Core.Services;

namespace OpenMega.App.ViewModels;

public partial class SettingRowViewModel(string section, string title, string description, Action activate) : ObservableObject
{
    public string Section { get; } = section;
    public string Title { get; } = title;
    public string Description { get; } = description;
    public Action Activate { get; } = activate;
    public bool HasSection => Section.Length > 0;
    [ObservableProperty] public partial string Value { get; set; } = "";
    [ObservableProperty] public partial bool IsFocused { get; set; }
}

public partial class SettingsViewModel : ViewModelBase, IInputHandler
{
    public const string FullscreenKey = "video.fullscreen";
    public const string IntroKey = "app.intro";
    public const string Clock24Key = "ui.clock24";
    public const string RemixLinkKey = "remix.link";
    public const string ArtKey = "art.download";
    public const string ScreenKey = "video.screen";
    public const string ResolutionKey = "video.resolution";

    private readonly ISettingsStore _settings;
    private readonly ILibraryRepository _library;
    private readonly string _dataRoot;
    private readonly SettingRowViewModel _controls, _emulators, _remix, _padMethod, _fullscreen, _screen, _resolution, _intro, _clock, _art, _folders, _bios, _rescanArt, _demo, _data;

    public ObservableCollection<SettingRowViewModel> Rows { get; } = [];
    [ObservableProperty] public partial int FocusIndex { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    public string AboutText { get; }

    public event Action? BackRequested;
    public event Action<bool>? FullscreenChanged;
    /// <summary>The screen or resolution setting changed: the window applies it. Returns null, or why it couldn't.</summary>
    public Func<string?>? DisplayChanged;
    public event Action<bool>? ClockFormatChanged;
    public event Action<bool>? RemixLinkChanged;
    public event Action? LibraryChanged;
    public event Action<string>? OpenScreenRequested;

    public SettingsViewModel(ISettingsStore settings, ILibraryRepository library, string dataRoot)
    {
        _settings = settings;
        _library = library;
        _dataRoot = dataRoot;

        _controls = new("CONTROLS", "Controller & keyboard", "Controllers, Swap A/B and keyboard keys.", () => OpenScreenRequested?.Invoke("controls"));
        _emulators = new("", "Emulators", "Add any emulator and choose which systems it plays.", () => OpenScreenRequested?.Invoke("emulators"));
        _remix = new("USB HARDWARE", "Module loader", "Use a cart module & its controller ports. Pauses while any other controlled app is open.", ToggleRemix);
        _padMethod = new("", "Module Loader controllers in games",
            "Virtual (needs ViGEmBus) lets your PC controllers take over when Module Loader pads unplug.",
            TogglePadMethod);
        _fullscreen = new("DISPLAY", "Full screen", "Fill the whole screen. F11 also switches this.", ToggleFullscreen);
        _screen = new("", "Screen", "Which monitor O-Mega shows on.", () => OpenPicker(PickScreen));
        _resolution = new("", "Resolution", "In full screen, the resolution the screen switches to. In a window, the window's size.", () => OpenPicker(PickResolution));
        _intro = new("", "Intro", "Play the O-Mega intro when the app opens. Any button skips it.", ToggleIntro);
        _clock = new("", "24-hour clock", "Show the time as 14:30 instead of 2:30 PM.", ToggleClock);
        _art = new("", "Game pictures", "Show a picture of the game in the Module Loader. Downloads it once from the free libretro-thumbnails collection.", ToggleArt);
        _folders = new("LIBRARY", "Game folders", "Add or rescan folders of games.", () => OpenScreenRequested?.Invoke("addgames"));
        _bios = new("", "BIOS folder", "Drop your own BIOS files into each system's folder. Opens in File Explorer.", OpenBiosFolder);
        _rescanArt = new("", "Rescan box art", "Look again online for games that have no picture. Add one by hand with Y on a game.", RescanArt);
        _demo = new("", "Remove demo games", "Clear the sample titles that ship with the beta.", RemoveDemo);
        _data = new("STORAGE", "Data folder", "Your library, settings, saves and profiles. Opens in File Explorer.", OpenDataFolder);
        foreach (var r in new[] { _controls, _emulators, _remix, _padMethod, _fullscreen, _screen, _resolution, _intro, _clock, _art, _folders, _bios, _rescanArt, _demo, _data }) Rows.Add(r);

        AboutText = $"{Services.AppVersion.Display}  ·  Works offline (game pictures download when on)  ·  Module Loader: modules, controller ports and discs";
        Refresh();
    }

    public bool Clock24 => _settings.Get(ISettingsStore.GlobalScope, Clock24Key) == "true";
    private bool RemixLink => _settings.Get(ISettingsStore.GlobalScope, RemixLinkKey) != "false";
    public bool ArtOn => _settings.Get(ISettingsStore.GlobalScope, ArtKey) != "false";
    private bool IntroOn => _settings.Get(ISettingsStore.GlobalScope, IntroKey) != "false";
    private bool Fullscreen => _settings.Get(ISettingsStore.GlobalScope, FullscreenKey) == "true";

    /// <summary>Supplies the "N controllers connected" text for the Controls row.</summary>
    public Func<string>? ControlsSummary { get; set; }
    /// <summary>Supplies the "N emulators" text for the Emulators row.</summary>
    public Func<string>? EmulatorsSummary { get; set; }

    public void Refresh()
    {
        _controls.Value = ControlsSummary?.Invoke() ?? "";
        _emulators.Value = EmulatorsSummary?.Invoke() ?? "";
        _remix.Value = RemixLink ? "On" : "Off";
        RefreshPadMethod();
        _fullscreen.Value = Fullscreen ? "On" : "Off";
        RefreshDisplay();
        _intro.Value = IntroOn ? "On" : "Off";
        _clock.Value = Clock24 ? "On" : "Off";
        _art.Value = ArtOn ? "On" : "Off";
        _folders.Value = _library.GetLibraryFolders().Count is var n and > 0 ? $"{n} folder{(n == 1 ? "" : "s")}" : "None yet";
        var demos = _library.GetLibrary(0).Count(e => e.Game.IsDemo);
        _demo.Value = demos > 0 ? $"{demos} demo games" : "None left";
        _data.Value = _dataRoot;
        _bios.Value = BiosSummary();
        Message = null;
        UpdateFocus();
    }

    partial void OnFocusIndexChanged(int value) => UpdateFocus();

    private void UpdateFocus()
    {
        for (var i = 0; i < Rows.Count; i++) Rows[i].IsFocused = i == FocusIndex;
    }

    [RelayCommand]
    private void ActivateRow(SettingRowViewModel row)
    {
        FocusIndex = Rows.IndexOf(row);
        row.Activate();
    }

    private bool VirtualWanted => _settings.Get(ISettingsStore.GlobalScope, Services.GameLauncher.PadMethodKey) != "network";

    private static bool ViGEmInstalled() => OperatingSystem.IsWindows() && Input.VirtualPads.DriverInstalled();

    private void RefreshPadMethod()
    {
        _padMethod.Value = !VirtualWanted ? "Built-in (no driver)"
            : ViGEmInstalled() ? "Virtual controllers"
            : "Built-in (ViGEmBus not installed)";
    }

    /// <summary>Installs the controller driver that ships with O-Mega: null when done, otherwise why not (set by the main view model).</summary>
    public Func<Task<string?>>? InstallDriver { get; set; }
    private bool _installing;

    private async void TogglePadMethod()
    {
        if (_installing) return;
        var installed = ViGEmInstalled();
        // Virtual wanted but no driver: A installs it (rather than switching away).
        var virtualOn = VirtualWanted && !installed || !VirtualWanted;
        _settings.Set(ISettingsStore.GlobalScope, Services.GameLauncher.PadMethodKey, virtualOn ? "virtual" : "network");
        RefreshPadMethod();
        if (!virtualOn) { Message = "Module Loader controllers will use the built-in way (no driver) from the next game."; return; }
        if (installed) { Message = "Module Loader controllers will be virtual Xbox 360 controllers from the next game."; return; }
        if (InstallDriver is null)
        {
            Message = "Virtual controllers need the ViGEmBus driver. Until it's installed, games use the built-in way.";
            return;
        }
        _installing = true;
        Message = "Installing the controller driver… Approve Windows' permission prompt (it may be blinking on the taskbar).";
        try
        {
            var error = await InstallDriver();
            RefreshPadMethod();
            Message = error ?? "Controller driver installed. Module Loader controllers are virtual Xbox 360 controllers from the next game.";
        }
        finally { _installing = false; }
    }

    private void ToggleRemix()
    {
        var on = !RemixLink;
        _settings.Set(ISettingsStore.GlobalScope, RemixLinkKey, on ? "true" : "false");
        _remix.Value = on ? "On" : "Off";
        Message = on ? "O-Mega will connect to the Module Loader in a few seconds." : "O-Mega has let go of the Module Loader.";
        RemixLinkChanged?.Invoke(on);
    }

    private void ToggleFullscreen()
    {
        var on = !Fullscreen;
        _settings.Set(ISettingsStore.GlobalScope, FullscreenKey, on ? "true" : "false");
        _fullscreen.Value = on ? "On" : "Off";
        FullscreenChanged?.Invoke(on);
    }

    private void ToggleArt()
    {
        var on = !ArtOn;
        _settings.Set(ISettingsStore.GlobalScope, ArtKey, on ? "true" : "false");
        _art.Value = on ? "On" : "Off";
        Message = on ? "Pictures of games in the Module Loader will be downloaded when needed." : "O-Mega won't download pictures. Ones already downloaded still show.";
    }

    private void ToggleIntro()
    {
        var on = !IntroOn;
        _settings.Set(ISettingsStore.GlobalScope, IntroKey, on ? "true" : "false");
        _intro.Value = on ? "On" : "Off";
    }

    private void ToggleClock()
    {
        var on = !Clock24;
        _settings.Set(ISettingsStore.GlobalScope, Clock24Key, on ? "true" : "false");
        _clock.Value = on ? "On" : "Off";
        ClockFormatChanged?.Invoke(on);
    }

    /// <summary>Clears the missed box-art lookups; returns how many will be retried (set by the main view model).</summary>
    public Func<int>? RescanArtRequested { get; set; }

    private void RescanArt()
    {
        if (!ArtOn) { Message = "Turn on Game pictures first: box art is looked up online."; return; }
        var n = RescanArtRequested?.Invoke() ?? 0;
        Message = n > 0 ? $"Looking again for {n} games without box art. They fill in as they come on screen." : "Box art will be looked up again as games come on screen.";
    }

    private void RemoveDemo()
    {
        var n = _library.RemoveDemoGames();
        _demo.Value = "None left";
        Message = n > 0 ? $"Removed {n} demo games." : "There are no demo games to remove.";
        if (n > 0) LibraryChanged?.Invoke();
    }

    private void OpenDataFolder() => OpenFolder(_dataRoot);

    private string BiosSummary()
    {
        try { var (ready, needed) = Services.BiosFiles.Status(_dataRoot); return $"{ready} of {needed} systems ready"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Opens the BIOS folder, after picking up anything dropped in since O-Mega started.</summary>
    private void OpenBiosFolder()
    {
        try
        {
            var done = Services.BiosFiles.Sync(_dataRoot);
            _bios.Value = BiosSummary();
            if (done.Length > 0) Message = "BIOS: " + done + ".";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message = "Couldn't set up the BIOS folder: " + ex.Message; return; }
        OpenFolder(Services.BiosFiles.Root(_dataRoot));
    }

    private void OpenFolder(string folder)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Message = "Couldn't open the folder: " + ex.Message; }
    }

    public void HandleInput(InputAction action)
    {
        if (IsPicking) { PickerInput(action); return; }
        switch (action)
        {
            case InputAction.Up when FocusIndex > 0: FocusIndex--; break;
            case InputAction.Down when FocusIndex < Rows.Count - 1: FocusIndex++; break;
            case InputAction.Confirm: Rows[FocusIndex].Activate(); break;
            case InputAction.Back: BackRequested?.Invoke(); break;
        }
    }
}
