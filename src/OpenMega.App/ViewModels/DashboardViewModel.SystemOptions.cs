using OpenMega.Core.Models;
using OpenMega.Core.Services;
using OpenMega.Core.Systems;

namespace OpenMega.App.ViewModels;

/// <summary>
/// Y on a system: show or hide the system's description above the grid, and add the BIOS files its
/// emulator needs (the player's own files, copied into RetroArch's system folder).
/// </summary>
public partial class DashboardViewModel
{
    private const string SystemInfoKey = "dashboard.systemInfo";
    /// <summary>The folder the emulators read BIOS files from (set by the main view model).</summary>
    public Func<string?>? BiosFolder { get; set; }
    /// <summary>The system's folder inside O-Mega's BIOS folder, where players can drop BIOS files (set by the main view model).</summary>
    public Func<string, string?>? BiosDropFolder { get; set; }
    /// <summary>Asks the player for a file (set by the view).</summary>
    public Func<string, Task<string?>>? PickFile { get; set; }

    private bool SystemInfoOn => _settings.Get(_scope, SystemInfoKey) != "false";

    private const string SystemSortKey = "dashboard.systemSort";

    /// <summary>The Games Library shows companies first (Nintendo, Sega…), each opening to its systems.</summary>
    private bool SortByCompany => _settings.Get(_scope, SystemSortKey) == "company";

    private void OpenSystemOptions()
    {
        _optionsBack = null;
        GameOptionsHint = "A choose · ↑↓ move · B back";
        GameOptionsNote = null;
        GameOptions.Clear();
        if (SelectedTile is CompanyTileViewModel c)
        {
            GameOptionsTitle = c.Company;
            GameOptions.Add(new ChoiceViewModel("Tile color", ColorName(c.CustomColor), () => OpenTileColors(c, "company:" + c.Company)));
            GameOptions.Add(new ChoiceViewModel("Sort systems", "Now: by company", OpenSortChoice));
            if (TileArt is { } logos)
            {
                if (logos.HasCompanyLogo(c.Company))
                {
                    var hidden = LogoHidden(c.Company);
                    GameOptions.Add(new ChoiceViewModel(hidden ? "Show logo" : "Hide logo",
                        hidden ? "Now showing the name" : "Show the name; the logo is kept", () =>
                        {
                            _settings.Set(_scope, LogoHiddenKey + c.Company, hidden ? "" : "true");
                            _ = SetCompanyLogo(c, hidden ? logos.CompanyLogo(c.Company) : Task.FromResult<Avalonia.Media.Imaging.Bitmap?>(null),
                                hidden ? $"{c.Company}: logo shown" : $"{c.Company}: logo hidden");
                        }));
                    GameOptions.Add(new ChoiceViewModel("Change logo", "Pick another picture on this PC", () => _ = ChooseCompanyLogo(c, logos)));
                    GameOptions.Add(new ChoiceViewModel("Delete logo", "Moved to Companies\\Old", () => _ = SetCompanyLogo(c, logos.RemoveCompanyLogo(c.Company), $"{c.Company}: logo deleted")));
                }
                else
                    GameOptions.Add(new ChoiceViewModel("Choose logo from a file", "A picture on this PC, shown on this tile", () => _ = ChooseCompanyLogo(c, logos)));
            }
            GameOptions.Add(new ChoiceViewModel("Cancel", null, CloseGameOptions));
            GameOptionIndex = -1;
            GameOptionIndex = 0;
            IsGameOptionsOpen = true;
            return;
        }
        if (SelectedTile is not SystemTileViewModel s) return;
        GameOptionsTitle = s.System.Name;
        GameOptions.Add(new ChoiceViewModel(SystemInfoOn ? "Hide system info" : "Show system info",
            "Its description and year, above the games", () =>
            {
                _settings.Set(_scope, SystemInfoKey, SystemInfoOn ? "false" : "true");
                CloseGameOptions();
                UpdateDetails();
            }));
        if (SystemInfo.BiosFor(s.System.Id) is { } bios)
            GameOptions.Add(new ChoiceViewModel("BIOS files", BiosSummary(bios), () => OpenBiosList(s.System)));
        else
            GameOptions.Add(new ChoiceViewModel("BIOS files", $"{s.System.ShortName} games don't need a BIOS", () => GameOptionsNote = $"The {s.System.Name} emulator doesn't need a BIOS file."));
        if (TileArt is { } photos)
        {
            GameOptions.Add(new ChoiceViewModel("Choose photo from a file", "A picture on this PC, shown on this tile", () => _ = ChooseSystemPhoto(s, photos)));
            if (photos.HasConsolePhoto(s.System.Id))
                GameOptions.Add(new ChoiceViewModel("Remove my photo", "Go back to the console photo", () => _ = SetTilePicture(s, photos.RemoveConsolePhoto(s.System.Id), $"{s.System.ShortName}: photo removed")));
        }
        GameOptions.Add(new ChoiceViewModel("Tile color", ColorName(s.CustomColor), () => OpenTileColors(s, "system:" + s.System.Id)));
        GameOptions.Add(new ChoiceViewModel("Sort systems", SortByCompany ? "Now: by company" : "Now: as they are", OpenSortChoice));
        GameOptions.Add(new ChoiceViewModel("Cancel", null, CloseGameOptions));
        GameOptionIndex = -1;
        GameOptionIndex = 0;
        IsGameOptionsOpen = true;
    }

    private const string TileColorKey = "dashboard.tileColor.";
    private const string LogoHiddenKey = "dashboard.logoHidden.";

    /// <summary>The player turned this company's logo off (the file stays): its tile shows the name.</summary>
    private bool LogoHidden(string company) => _settings.Get(_scope, LogoHiddenKey + company) == "true";

    /// <summary>The colours a system or company tile can have (null: its usual one).</summary>
    private static readonly (string Name, string? Hex)[] TileColorChoices =
    [
        ("Default", null), ("Red", "#E60012"), ("Orange", "#F07818"), ("Yellow", "#E8B820"), ("Light green", "#2E9E4A"),
        ("Green", "#107C10"), ("Teal", "#14A098"), ("Blue", "#1F5FD6"), ("Navy blue", "#003791"),
        ("Purple", "#6A3FC1"), ("Pink", "#D6418C"), ("Grey", "#5A606B"), ("Black", "#202228"),
    ];

    private string? TileColorFor(string key) => _settings.Get(_scope, TileColorKey + key) is { Length: > 0 } hex ? hex : null;

    private static string ColorName(string? hex) =>
        TileColorChoices.FirstOrDefault(c => string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase)).Name ?? hex ?? "Default";

    /// <summary>A list of colours: A puts one on the tile straight away, so several can be tried; B goes back.</summary>
    private void OpenTileColors(TileViewModel tile, string key, int highlight = -1)
    {
        _optionsBack = OpenSystemOptions;
        GameOptionsTitle = $"{tile.Title}: tile color";
        GameOptionsNote = null;
        GameOptionsHint = "A use this color · ↑↓ move · B back";
        GameOptions.Clear();
        foreach (var (name, hex) in TileColorChoices)
        {
            var inUse = string.Equals(tile.CustomColor, hex, StringComparison.OrdinalIgnoreCase);
            GameOptions.Add(new ChoiceViewModel(name, inUse ? "✓ In use" : hex is null ? "Its usual color" : null, () =>
            {
                var index = GameOptionIndex;
                tile.CustomColor = hex;
                _settings.Set(_scope, TileColorKey + key, hex ?? "");
                OpenTileColors(tile, key, index);
            }) { Swatch = hex is null ? tile.UsualBackground : TileViewModel.BrushFor(hex) });
        }
        GameOptionIndex = -1;
        GameOptionIndex = highlight >= 0 ? highlight
            : Math.Max(0, Array.FindIndex(TileColorChoices, c => string.Equals(c.Hex, tile.CustomColor, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>All systems in one list, or grouped by the company that made them.</summary>
    private void OpenSortChoice()
    {
        _optionsBack = OpenSystemOptions;
        GameOptionsTitle = "Sort systems";
        GameOptionsNote = null;
        GameOptions.Clear();
        GameOptions.Add(new ChoiceViewModel("As they are now", !SortByCompany ? "✓ In use" : "Every system in one list", () => SetSystemSort(false)));
        GameOptions.Add(new ChoiceViewModel("By company", SortByCompany ? "✓ In use" : "Nintendo, Sega, Sony… A on one shows its systems", () => SetSystemSort(true)));
        GameOptionIndex = -1;
        GameOptionIndex = SortByCompany ? 1 : 0;
    }

    private void SetSystemSort(bool byCompany)
    {
        _settings.Set(_scope, SystemSortKey, byCompany ? "company" : "default");
        CloseGameOptions();
        // Stay near what was highlighted: a system opens inside its company; a company leaves its first system highlighted.
        var system = SelectedTile switch { SystemTileViewModel s => s.System, CompanyTileViewModel c => c.System, _ => null };
        _openCompany = byCompany ? system?.Manufacturer : null;
        RefreshTiles(system?.Id);
        ShowStatus(byCompany ? "Systems sorted by company. B goes back to the companies." : "Systems shown as one list.");
    }

    private string BiosSummary(SystemBios bios)
    {
        var folder = BiosFolder?.Invoke();
        var found = folder is null ? 0 : bios.Files.Count(f => File.Exists(Path.Combine(folder, f.File)));
        return found > 0 ? $"{found} of {bios.Files.Count} added" : bios.Required ? "Needed: none added yet" : "Optional: none added yet";
    }

    /// <summary>Each BIOS file the system's emulator looks for: added or missing. A on one chooses the player's file.</summary>
    private void OpenBiosList(GameSystem system)
    {
        if (SystemInfo.BiosFor(system.Id) is not { } bios) return;
        var folder = BiosFolder?.Invoke();
        _optionsBack = OpenSystemOptions;
        GameOptionsTitle = $"{system.ShortName} BIOS files";
        var choosable = BiosChoice.CanChoose(system.Id);
        var activeKey = BiosChoice.KeyPrefix + system.Id;
        var active = choosable ? _settings.Get(ISettingsStore.GlobalScope, activeKey) : null;
        if (active != null && (folder == null || !File.Exists(Path.Combine(folder, active)))) active = null; // its file is gone: automatic
        _stickyNote = folder is null ? "RetroArch isn't set up yet, so there's nowhere to put BIOS files."
            : $"{(bios.Required ? "Needed. " : "Optional. ")}{bios.Note} Use your own console's BIOS."
              + (choosable ? " A on an added BIOS makes it the one in use; games from other regions may not start with it." : " A chooses a file.")
              + (BiosDropFolder?.Invoke(system.Id) is { } drop ? $" Or drop them in O-Mega's BIOS folder: {drop}" : "");
        GameOptionsNote = _stickyNote;
        GameOptionsHint = choosable ? "A use / add · Y replace file · ↑↓ move · B back" : "A choose a file · ↑↓ move · B back";
        var index = Math.Max(0, GameOptionIndex);
        GameOptions.Clear();
        if (choosable)
            GameOptions.Add(new ChoiceViewModel("Automatic", active == null ? "In use ✓  Each game gets its own region's BIOS" : "Each game gets its own region's BIOS",
                () => SetActiveBios(system, null)) { IsCurrent = active == null });
        foreach (var f in bios.Files)
        {
            var have = folder != null && File.Exists(Path.Combine(folder, f.File));
            var canUse = have && BiosChoice.CanChoose(system.Id, f.File);
            var inUse = canUse && string.Equals(active, f.File, StringComparison.OrdinalIgnoreCase);
            var detail = !have ? $"Missing  ({f.File})" : inUse ? $"In use ✓  ({f.File})" : $"Added ✓  ({f.File})";
            GameOptions.Add(new ChoiceViewModel(f.Label, detail, canUse ? () => SetActiveBios(system, f.File) : () => _ = AddBios(system, f))
            {
                IsCurrent = inUse,
                Alternate = () => _ = AddBios(system, f),
            });
        }
        GameOptionIndex = -1;
        GameOptionIndex = Math.Min(index, GameOptions.Count - 1);
    }

    /// <summary>Opens a system's BIOS list straight away (test mode: OPENMEGA_OPEN_BIOS=saturn).</summary>
    public void ShowBiosList(string systemId)
    {
        OpenBiosList(KnownSystems.Get(systemId));
        IsGameOptionsOpen = true;
    }

    /// <summary>Makes <paramref name="file"/> the system's BIOS for every game (null: automatic, by each game's region).</summary>
    private void SetActiveBios(GameSystem system, string? file)
    {
        var key = BiosChoice.KeyPrefix + system.Id;
        _settings.Set(ISettingsStore.GlobalScope, key, file ?? "auto");
        OpenBiosList(system);
        var label = file is null ? null : SystemInfo.BiosFor(system.Id)?.Files.FirstOrDefault(f => f.File == file)?.Label;
        GameOptionsNote = label is null ? "Automatic: each game gets its own region's BIOS." : $"{label} is now used for every {system.ShortName} game.";
        ShowStatus($"{system.ShortName} BIOS: {label ?? "automatic"}");
    }

    /// <summary>Copies the file the player picks into the system folder under the name the emulator expects.</summary>
    private async Task AddBios(GameSystem system, BiosFile bios)
    {
        if (BiosFolder?.Invoke() is not { } folder || PickFile is null) return;
        if (await PickFile($"Choose your {system.ShortName} {bios.Label}") is not { } source) return;
        try
        {
            var size = new FileInfo(source).Length;
            if (SystemInfo.CheckSize(bios, size) is { } wrong) { GameOptionsNote = wrong + " Nothing was copied."; return; }
            var target = Path.Combine(folder, bios.File);
            if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                GameOptionsNote = "That file is already in place.";
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // A BIOS already there is kept next to it, not overwritten.
            if (File.Exists(target)) File.Copy(target, target + ".before-omega", overwrite: true);
            await Task.Run(() =>
            {
                File.Copy(source, target, overwrite: true);
                File.SetCreationTimeUtc(target, DateTime.UtcNow);
                // A copy in the BIOS folder too, so that folder shows every BIOS O-Mega has.
                if (BiosDropFolder?.Invoke(system.Id) is { } drop)
                {
                    Directory.CreateDirectory(drop);
                    File.Copy(source, Path.Combine(drop, Path.GetFileName(bios.File)), overwrite: true);
                }
            });
            OpenBiosList(system);
            GameOptionsNote = $"Added your {bios.Label} as {bios.File}.";
            ShowStatus($"{system.ShortName}: {bios.Label} added");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GameOptionsNote = "Couldn't copy it: " + ex.Message;
        }
    }

    private async Task ChooseCompanyLogo(CompanyTileViewModel c, OpenMega.App.Services.TileArt logos)
    {
        if (PickImage is null || await PickImage() is not { } file) return;
        try
        {
            var load = logos.UseCompanyLogo(c.Company, file);
            _settings.Set(_scope, LogoHiddenKey + c.Company, "");
            await SetCompanyLogo(c, load, $"{c.Company}: new logo");
        }
        catch (Exception ex) { GameOptionsNote = "Couldn't use that picture: " + ex.Message; }
    }

    private async Task ChooseSystemPhoto(SystemTileViewModel s, OpenMega.App.Services.TileArt photos)
    {
        if (PickImage is null || await PickImage() is not { } file) return;
        try { await SetTilePicture(s, photos.UseConsolePhoto(s.System.Id, file), $"{s.System.ShortName}: new photo"); }
        catch (Exception ex) { GameOptionsNote = "Couldn't use that picture: " + ex.Message; }
    }

    private Task SetCompanyLogo(CompanyTileViewModel c, Task<Avalonia.Media.Imaging.Bitmap?> load, string done) => SetTilePicture(c, load, done);

    private async Task SetTilePicture(TileViewModel tile, Task<Avalonia.Media.Imaging.Bitmap?> load, string done)
    {
        tile.Picture = await load;
        CloseGameOptions();
        ShowStatus(done);
    }

    /// <summary>The highlighted system's description and year, when system info is on.</summary>
    private bool ShowSystemDetails()
    {
        if (SelectedTile is not SystemTileViewModel s || !SystemInfoOn) return false;
        HasDetails = true;
        DetailHasRating = false;
        DetailTitle = s.System.Name;
        DetailYear = s.System.Year > 0 ? s.System.Year.ToString() : "";
        DetailDescription = (SystemInfo.Description(s.System.Id) ?? $"Made by {s.System.Manufacturer}.") + "  Press Y for this system's options.";
        DetailSource = "";
        return true;
    }
}
