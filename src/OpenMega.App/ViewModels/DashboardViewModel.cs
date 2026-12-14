using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.Core.Hardware;
using OpenMega.Core.Models;
using OpenMega.Core.Services;
using OpenMega.Core.Systems;

namespace OpenMega.App.ViewModels;

/// <summary>Where the controller focus is on the dashboard.</summary>
public enum DashboardFocus { Menu, Hero, Grid, Profile }

public partial class MenuItemViewModel(string key, string title, bool isAction = false) : ObservableObject
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    /// <summary>Opens another screen instead of filling the grid.</summary>
    public bool IsAction { get; } = isAction;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial bool IsFocused { get; set; }
}

/// <summary>Anything shown in the dashboard grid: a system or a game.</summary>
public abstract partial class TileViewModel : ObservableObject
{
    public abstract string Title { get; }
    public abstract string Caption { get; }
    public abstract GameSystem System { get; }
    public IBrush CoverBrush => SystemBrushes.Cover(System);
    public IBrush StageBrush => SystemBrushes.Stage(System);
    public IBrush AccentBrush => SystemBrushes.Accent(System);
    public string SystemShortName => System.ShortName;
    public string SystemName => System.Name;

    /// <summary>The console photo (system tiles) or box art (game tiles), once loaded.</summary>
    [ObservableProperty] public partial Avalonia.Media.Imaging.Bitmap? Picture { get; set; }
    public bool HasPicture => Picture != null;
    partial void OnPictureChanged(Avalonia.Media.Imaging.Bitmap? value) => OnPropertyChanged(nameof(HasPicture));

    /// <summary>A colour the player chose for this tile (#RRGGBB), or null for its usual one.</summary>
    [ObservableProperty] public partial string? CustomColor { get; set; }
    partial void OnCustomColorChanged(string? value) => OnPropertyChanged(nameof(TileBackground));

    protected virtual IBrush DefaultBackground => StageBrush;

    /// <summary>Behind a system or company tile: the player's colour, or the usual one.</summary>
    public IBrush TileBackground => CustomColor is { } hex ? BrushFor(hex) ?? DefaultBackground : DefaultBackground;

    /// <summary>The tile's colour when the player hasn't chosen one.</summary>
    public IBrush UsualBackground => DefaultBackground;

    /// <summary>A chosen colour as it looks on a tile: the colour, darkening towards the bottom.</summary>
    public static IBrush? BrushFor(string hex) => Color.TryParse(hex, out var c)
        ? Shade(c, Color.FromRgb((byte)(c.R * 0.6), (byte)(c.G * 0.6), (byte)(c.B * 0.6)))
        : null;

    protected static IBrush Shade(Color from, Color to) => new LinearGradientBrush
    {
        StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
        EndPoint = new Avalonia.RelativePoint(0, 1, Avalonia.RelativeUnit.Relative),
        GradientStops = { new GradientStop(from, 0), new GradientStop(to, 1) },
    };
}

public sealed class SystemTileViewModel(GameSystem system, int count) : TileViewModel
{
    public override GameSystem System { get; } = system;
    public override string Title => System.ShortName;
    public override string Caption => $"{count:N0} game{(count == 1 ? "" : "s")}";
    public string Maker => System.Manufacturer;
}

/// <summary>A company's tile when systems are sorted by company: A shows its systems.</summary>
public sealed class CompanyTileViewModel(string company, GameSystem first, int systems, int games) : TileViewModel
{
    public string Company { get; } = company;
    /// <summary>Its first system, for the tile's colours.</summary>
    public override GameSystem System { get; } = first;
    public override string Title => Company;
    public override string Caption => $"{systems} system{(systems == 1 ? "" : "s")} · {games:N0} game{(games == 1 ? "" : "s")}";

    /// <summary>Companies whose tile has its own colour behind the logo (Nintendo: red).</summary>
    private static readonly Dictionary<string, (Color From, Color To)> TileColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Nintendo"] = (Color.Parse("#E60012"), Color.Parse("#8C000B")),
    };

    protected override IBrush DefaultBackground => TileColors.TryGetValue(Company, out var c) ? Shade(c.From, c.To) : StageBrush;
}

public partial class GameTileViewModel(LibraryEntry entry) : TileViewModel
{
    public LibraryEntry Entry { get; } = entry;
    public override GameSystem System { get; } = KnownSystems.Get(entry.Game.SystemId);
    public long Id => Entry.Game.Id;
    public override string Title => Entry.Game.Title;
    public override string Caption => System.Name;
    public bool IsDemo => Entry.Game.IsDemo;

    [ObservableProperty] public partial bool IsFavorite { get; set; } = entry.Stats.IsFavorite;

    /// <summary>The player's 1–5 star rating, shown on the tile.</summary>
    [ObservableProperty] public partial int? Rating { get; set; } = entry.Stats.Rating;
    public bool HasRating => Rating != null;
    public string RatingStars => new string('\u2605', Rating ?? 0);
    public string RatingStarsEmpty => new string('\u2605', 5 - (Rating ?? 0));
    partial void OnRatingChanged(int? value)
    {
        OnPropertyChanged(nameof(HasRating));
        OnPropertyChanged(nameof(RatingStars));
        OnPropertyChanged(nameof(RatingStarsEmpty));
    }

    public string PlayLine => Entry.Stats.LastPlayed is { } lp
        ? $"Last played {Humanize(lp)} · {Entry.Stats.PlayCount} session{(Entry.Stats.PlayCount == 1 ? "" : "s")}"
        : $"Never played · added {Humanize(Entry.Game.AddedAt)}";

    private static string Humanize(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours} h ago";
        if (d.TotalDays < 2) return "yesterday";
        if (d.TotalDays < 30) return $"{(int)d.TotalDays} days ago";
        return utc.ToLocalTime().ToString("MMM d, yyyy");
    }
}

internal static class SystemBrushes
{
    private static readonly Dictionary<string, (IBrush Cover, IBrush Accent, IBrush Hero)> Cache = [];

    public static IBrush Cover(GameSystem s) => Get(s).Cover;
    public static IBrush Accent(GameSystem s) => Get(s).Accent;
    public static IBrush Hero(GameSystem s) => Get(s).Hero;

    /// <summary>A dark stage with a soft glow in the system's colour, for console photos.</summary>
    public static IBrush Stage(GameSystem s)
    {
        if (StageCache.TryGetValue(s.Id, out var b)) return b;
        var c = Color.Parse(s.AccentColor);
        b = new RadialGradientBrush
        {
            Center = new Avalonia.RelativePoint(0.5, 0.62, Avalonia.RelativeUnit.Relative),
            GradientOrigin = new Avalonia.RelativePoint(0.5, 0.62, Avalonia.RelativeUnit.Relative),
            RadiusX = new Avalonia.RelativeScalar(0.75, Avalonia.RelativeUnit.Relative),
            RadiusY = new Avalonia.RelativeScalar(0.75, Avalonia.RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(0x70, c.R, c.G, c.B), 0), new GradientStop(Color.Parse("#14161C"), 1) },
        };
        StageCache[s.Id] = b;
        return b;
    }

    private static readonly Dictionary<string, IBrush> StageCache = [];

    private static (IBrush Cover, IBrush Accent, IBrush Hero) Get(GameSystem s)
    {
        if (Cache.TryGetValue(s.Id, out var b)) return b;
        var c = Color.Parse(s.AccentColor);
        Color Dim(double f) => Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
        var cover = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 1, Avalonia.RelativeUnit.Relative),
            GradientStops = { new GradientStop(c, 0), new GradientStop(Dim(0.22), 1) },
        };
        var hero = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 0, Avalonia.RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#08090C"), 0.35), new GradientStop(Dim(0.55), 1) },
        };
        b = (cover, new SolidColorBrush(c), hero);
        Cache[s.Id] = b;
        return b;
    }
}

public partial class DashboardViewModel : ViewModelBase, IInputHandler
{
    private const string MenuSettingKey = "dashboard.menu";
    private const string SystemSettingKey = "dashboard.system";

    private readonly ILibraryRepository _library;
    private readonly ISettingsStore _settings;
    private UserProfile _profile;
    private string _scope;
    private readonly DispatcherTimer _statusTimer;
    private List<LibraryEntry> _entries = [];
    private string? _openSystem; // My Games: null = system grid, else that system's games
    private string? _openCompany; // My Games sorted by company: null = the companies, else that company's systems
    private bool _remixConnected;
    private DiscInfo? _disc;
    private OpenMega.Core.Artwork.DiscEntry? _discEntry;
    private CancellationTokenSource? _discLookupCts;

    /// <summary>Which side the hero shows: the disc drive (true) or the cart module (LB/RB switch).</summary>
    private bool _preferDisc;

    private bool CartIn => _cart is { CartridgeInserted: true };
    private bool ShowingDisc => _preferDisc && _disc != null;
    private bool CanSwapSource => _remixConnected;

    /// <summary>Names the disc from its product code: (disc, cancel) → redump's entry, or null.</summary>
    public Func<DiscInfo, CancellationToken, Task<OpenMega.Core.Artwork.DiscEntry?>>? LookupDisc
    {
        get;
        set { field = value; if (_disc != null) _ = LookupDiscAsync(_disc); }
    }

    /// <summary>Copies (if needed) and plays the disc: (disc, progress, cancel) → an error, or null.</summary>
    public Func<DiscInfo, Action<string>, CancellationToken, Task<string?>>? PlayDisc { get; set; }
    /// <summary>The disc came out of the drive.</summary>
    public Action? DiscRemoved { get; set; }

    /// <summary>Saves the disc to this PC: (disc, progress, cancel) → the message to show.</summary>
    public Func<DiscInfo, Action<string>, CancellationToken, Task<string>>? SaveDisc { get; set; }

    private async Task LookupDiscAsync(DiscInfo disc)
    {
        if (LookupDisc is null) return;
        _discLookupCts?.Cancel();
        var cts = _discLookupCts = new CancellationTokenSource();
        try
        {
            var entry = await LookupDisc(disc, cts.Token);
            Trace($"disc lookup {disc.SystemName} {disc.ProductCode} {disc.Title}: {entry?.Name ?? "(not found)"}");
            if (cts.IsCancellationRequested || _disc?.ProductCode != disc.ProductCode) return;
            _discEntry = entry;
            ApplyHero();
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>LB/RB on the hero: switch between the disc and the cartridge.</summary>
    private void SwapSource()
    {
        _preferDisc = !_preferDisc;
        ApplyHero();
    }
    private CartridgeInfo? _cart;

    private static bool RemixExtensionPolymegaRunning() =>
        OperatingSystem.IsWindows() && OpenMega.Hardware.RemixExtension.PolymegaAppRunning;

    public ObservableCollection<MenuItemViewModel> Menu { get; } =
    [
        new("mygames", "Games Library"),
        new("favorites", "Favorites"),
        new("addgames", "Add Games", isAction: true),
        new("hardware", "USB Hardware", isAction: true),
        new("controllers", "Controllers", isAction: true),
        new("settings", "Settings", isAction: true),
        new("power", "Power Down", isAction: true),
    ];

    public ObservableCollection<TileViewModel> Tiles { get; } = [];

    /// <summary>Raised when a menu entry that opens another screen is chosen (Add Games, Hardware).</summary>
    public event Action<string>? OpenScreenRequested;

    [ObservableProperty] public partial int SelectedIndex { get; set; } = -1;
    [ObservableProperty] public partial TileViewModel? SelectedTile { get; set; }
    [ObservableProperty] public partial DashboardFocus Focus { get; set; } = DashboardFocus.Grid;
    [ObservableProperty] public partial bool IsGridFocused { get; set; } = true;
    [ObservableProperty] public partial bool IsHeroFocused { get; set; }
    [ObservableProperty] public partial bool IsMenuFocused { get; set; }
    /// <summary>Tiles per row; set by the view from its width.</summary>
    [ObservableProperty] public partial int Columns { get; set; } = 5;

    [ObservableProperty] public partial string GridTitle { get; set; } = "";
    [ObservableProperty] public partial string GridSubtitle { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string EmptyText { get; set; } = "";
    [ObservableProperty] public partial string Clock { get; set; } = "";
    [ObservableProperty] public partial string? StatusMessage { get; set; }

    // Hero banner: what's in the Remix
    [ObservableProperty] public partial string HeroLabel { get; set; } = "";
    [ObservableProperty] public partial string HeroTag { get; set; } = "";
    [ObservableProperty] public partial bool HasHeroTag { get; set; }
    [ObservableProperty] public partial IBrush HeroTagBrush { get; set; } = Brushes.Transparent;
    [ObservableProperty] public partial string HeroTitle { get; set; } = "Checking the Module Loader…";
    [ObservableProperty] public partial string HeroSubtitle { get; set; } = "";
    [ObservableProperty] public partial IBrush HeroBrush { get; set; } = new SolidColorBrush(Color.Parse("#101217"));
    [ObservableProperty] public partial bool HeroHasGame { get; set; }
    /// <summary>The hero's button text: "Play from Cart", "Play from Disc", or progress while starting.</summary>
    [ObservableProperty] public partial string HeroPlayText { get; set; } = "Play from Cart";
    [ObservableProperty] public partial string HeroSaveText { get; set; } = "Save Cart";

    /// <summary>Shown when both a disc and a cartridge are in: "LB/RB  Cartridge" (what you'd switch to).</summary>
    [ObservableProperty] public partial string HeroSwapText { get; set; } = "";
    [ObservableProperty] public partial bool HasHeroSwap { get; set; }
    /// <summary>The disc panel is showing a disc: Y ejects it (after asking).</summary>
    [ObservableProperty] public partial bool HeroCanEject { get; set; }
    /// <summary>A picture of the game in the Remix, shown behind the hero text.</summary>
    [ObservableProperty] public partial Avalonia.Media.Imaging.Bitmap? HeroArt { get; set; }

    /// <summary>Reads the name and game code of the cartridge in the module (set on Windows with the Remix).</summary>
    public Func<CancellationToken, Task<(string Title, string? Code)?>>? IdentifyCartridge { get; set; }
    /// <summary>Finds pictures of games; null when picture downloads are off.</summary>
    public Func<OpenMega.Core.Artwork.GameArt?>? Art { get; set; }
    private (string Title, string? Code)? _cartGame;

    /// <summary>The cartridge in the module was identified (or taken out: null), for the USB Hardware page.</summary>
    public event Action<(string Title, string? Code)?>? CartGameChanged;
    private string? _artFor;
    private CancellationTokenSource? _identifyCts;
    [ObservableProperty] public partial IBrush RemixDotBrush { get; set; } = new SolidColorBrush(Color.Parse("#5C6272"));
    [ObservableProperty] public partial string RemixText { get; set; } = "Module: checking…";

    public string ProfileName => _profile.Name;
    public string ProfileInitial => _profile.Name[..1].ToUpperInvariant();
    public IBrush ProfileBrush => new SolidColorBrush(Color.Parse(_profile.AvatarColor));
    [ObservableProperty] public partial Avalonia.Media.Imaging.Bitmap? ProfilePhoto { get; set; }
    public bool HasProfilePhoto => ProfilePhoto != null;
    partial void OnProfilePhotoChanged(Avalonia.Media.Imaging.Bitmap? value) => OnPropertyChanged(nameof(HasProfilePhoto));
    [ObservableProperty] public partial bool IsProfileFocused { get; set; }

    /// <summary>Switches player: their favourites, history and dashboard settings.</summary>
    public void SetProfile(UserProfile profile)
    {
        var same = profile.Id == _profile.Id;
        _profile = profile;
        _scope = ISettingsStore.ProfileScope(profile.Id);
        var old = ProfilePhoto;
        ProfilePhoto = ProfilesViewModel.LoadPhoto(profile.AvatarPath, 96);
        old?.Dispose();
        OnPropertyChanged(nameof(ProfileName));
        OnPropertyChanged(nameof(ProfileInitial));
        OnPropertyChanged(nameof(ProfileBrush));
        if (!same) { ReloadLibrary(); ShowStatus($"Playing as {profile.Name}"); }
    }

    /// <summary>A on the player row: open the Players screen.</summary>
    [RelayCommand]
    private void OpenProfiles() => OpenScreenRequested?.Invoke("profiles");
    public string VersionText => Services.AppVersion.Display;

    private MenuItemViewModel CurrentMenu => Menu.First(m => m.IsSelected);

    public DashboardViewModel(ILibraryRepository library, ISettingsStore settings, UserProfile profile)
    {
        _library = library;
        _settings = settings;
        _profile = profile;
        _scope = ISettingsStore.ProfileScope(profile.Id);
        ProfilePhoto = ProfilesViewModel.LoadPhoto(profile.AvatarPath, 96);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _statusTimer.Tick += (_, _) => { StatusMessage = null; _statusTimer.Stop(); };
        RefreshClock();
        var clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        clockTimer.Tick += (_, _) => UpdateClock();
        clockTimer.Start();

        _entries = _library.GetLibrary(_profile.Id).ToList();
        var saved = _settings.Get(_scope, MenuSettingKey);
        (Menu.FirstOrDefault(m => m.Key == saved && !m.IsAction) ?? Menu[0]).IsSelected = true;
        var savedSystem = _settings.Get(_scope, SystemSettingKey);
        if (CurrentMenu.Key == "mygames" && !string.IsNullOrEmpty(savedSystem) && _entries.Any(e => e.Game.SystemId == savedSystem))
            _openSystem = savedSystem;
        RefreshTiles();
        UpdateFocusFlags();
        ApplyHero();
    }

    private bool _clock24;

    public void RefreshClock()
    {
        _clock24 = _settings.Get(ISettingsStore.GlobalScope, SettingsViewModel.Clock24Key) == "true";
        UpdateClock();
    }

    private void UpdateClock() => Clock = DateTime.Now.ToString(_clock24 ? "HH:mm" : "h:mm tt");

    public void ShowStatus(string message)
    {
        StatusMessage = message;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    // ───────────── library / grid ─────────────

    public void ReloadLibrary()
    {
        _entries = _library.GetLibrary(_profile.Id).ToList();
        if (_openSystem != null && !_entries.Any(e => e.Game.SystemId == _openSystem)) _openSystem = null;
        if (_openCompany != null && !_entries.Any(e => KnownSystems.Get(e.Game.SystemId).Manufacturer == _openCompany)) _openCompany = null;
        RefreshTiles();
    }

    private void RefreshTiles(object? keep = null)
    {
        keep ??= SelectedTile switch { GameTileViewModel g => g.Id, SystemTileViewModel s => s.System.Id, CompanyTileViewModel c => "company:" + c.Company, _ => null };
        Tiles.Clear();
        var key = CurrentMenu.Key;

        if (key == "mygames" && _openSystem is null)
        {
            var systems = _entries.GroupBy(e => e.Game.SystemId)
                .OrderBy(g => KnownSystems.All.ToList().FindIndex(s => s.Id == g.Key) is var i && i < 0 ? 999 : i).ToList();
            var games = $"{_entries.Count:N0} game{(_entries.Count == 1 ? "" : "s")}";
            if (SortByCompany && _openCompany is null)
            {
                // One tile per company, in the order their first system appears.
                foreach (var c in systems.GroupBy(g => KnownSystems.Get(g.Key).Manufacturer))
                    Tiles.Add(new CompanyTileViewModel(c.Key, KnownSystems.Get(c.First().Key), c.Count(), c.Sum(g => g.Count())) { CustomColor = TileColorFor("company:" + c.Key) });
                GridTitle = "Games Library";
                GridSubtitle = $"{games} on {systems.Count} system{(systems.Count == 1 ? "" : "s")} from {Tiles.Count} compan{(Tiles.Count == 1 ? "y" : "ies")}";
            }
            else
            {
                var company = SortByCompany ? _openCompany : null;
                foreach (var g in systems.Where(g => company is null || KnownSystems.Get(g.Key).Manufacturer == company))
                    Tiles.Add(new SystemTileViewModel(KnownSystems.Get(g.Key), g.Count()) { CustomColor = TileColorFor("system:" + g.Key) });
                GridTitle = company ?? "Games Library";
                GridSubtitle = company is null
                    ? $"{games} on {Tiles.Count} system{(Tiles.Count == 1 ? "" : "s")}"
                    : $"{Tiles.Count} system{(Tiles.Count == 1 ? "" : "s")} · B back to the companies";
            }
            EmptyText = "No games yet. Choose Add Games (or press G) to scan a folder.";
        }
        else
        {
            IEnumerable<LibraryEntry> q = _entries;
            if (key == "mygames") q = q.Where(e => e.Game.SystemId == _openSystem);
            q = key switch
            {
                "favorites" => q.Where(e => e.Stats.IsFavorite).OrderBy(e => e.Game.Title, StringComparer.CurrentCultureIgnoreCase),
                "recent" => q.Where(e => e.Stats.LastPlayed != null).OrderByDescending(e => e.Stats.LastPlayed),
                "added" => q.OrderByDescending(e => e.Game.AddedAt).ThenBy(e => e.Game.Title).Take(60),
                _ => q.OrderBy(e => e.Game.Title, StringComparer.CurrentCultureIgnoreCase),
            };
            foreach (var e in q) Tiles.Add(new GameTileViewModel(e));

            GridTitle = key == "mygames" ? KnownSystems.Get(_openSystem!).Name : CurrentMenu.Title;
            GridSubtitle = $"{Tiles.Count:N0} game{(Tiles.Count == 1 ? "" : "s")}" + (key == "mygames" ? " · B to go back to systems" : "");
            EmptyText = key switch
            {
                "favorites" => "No favorites yet. Press Y (or F) on a game to add it.",
                "recent" => "Nothing played yet. Games you play show up here.",
                _ => "No games here yet.",
            };
        }

        LoadTilePictures();
        IsEmpty = Tiles.Count == 0;
        var idx = keep switch
        {
            long id => Tiles.ToList().FindIndex(t => t is GameTileViewModel g && g.Id == id),
            string co when co.StartsWith("company:") => Tiles.ToList().FindIndex(t => t is CompanyTileViewModel c && "company:" + c.Company == co),
            string sys => Tiles.ToList().FindIndex(t => t is SystemTileViewModel s && s.System.Id == sys),
            _ => -1,
        };
        SelectedIndex = -1;
        SelectedIndex = Tiles.Count == 0 ? -1 : Math.Max(0, idx);
    }

    partial void OnSelectedIndexChanged(int value) =>
        SelectedTile = value >= 0 && value < Tiles.Count ? Tiles[value] : null;

    partial void OnFocusChanged(DashboardFocus value) => UpdateFocusFlags();

    private void UpdateFocusFlags()
    {
        IsGridFocused = Focus == DashboardFocus.Grid;
        IsHeroFocused = Focus == DashboardFocus.Hero;
        IsMenuFocused = Focus == DashboardFocus.Menu;
        IsProfileFocused = Focus == DashboardFocus.Profile;
        foreach (var m in Menu) m.IsFocused = IsMenuFocused && m.IsSelected;
    }

    // ───────────── Remix hero ─────────────

    /// <summary>Loads console photos and box art for the tiles (set by the main view model).</summary>
    public OpenMega.App.Services.TileArt? TileArt
    {
        get => _tileArt;
        set { _tileArt = value; LoadTilePictures(); }
    }
    private OpenMega.App.Services.TileArt? _tileArt;

    /// <summary>Fills in each tile's picture in the background; tiles without one keep their coloured look.</summary>
    /// <summary>Loads the tiles' pictures again (after a box-art rescan).</summary>
    public void ReloadPictures() => LoadTilePictures();

    private void LoadTilePictures()
    {
        if (TileArt is not { } art) return;
        foreach (var tile in Tiles.ToList())
        {
            var load = tile switch
            {
                SystemTileViewModel s => art.Console(s.System.Id),
                CompanyTileViewModel c => LogoHidden(c.Company) ? Task.FromResult<Avalonia.Media.Imaging.Bitmap?>(null) : art.CompanyLogo(c.Company),
                GameTileViewModel g => art.BoxArt(g.System.Id, g.Title),
                _ => null,
            };
            if (load is null) continue;
            if (load.IsCompletedSuccessfully) { tile.Picture = load.Result; continue; }
            load.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && t.Result is { } bmp)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => tile.Picture = bmp);
            }, TaskScheduler.Default);
        }
    }

    /// <summary>Testing: show a cartridge on the banner without the Remix.</summary>
    private bool _fakeCart;
    public void FakeCartridge(string title, string? code)
    {
        _fakeCart = true;
        _remixConnected = true;
        _cart = new CartridgeInfo("N64", null, "n64", true);
        _cartGame = (title, code);
        ApplyHero();
    }

    public void UpdateHardware(IReadOnlyList<HardwareSnapshot> snaps)
    {
        if (_fakeCart) return;
        var remix = snaps.FirstOrDefault(s => s.ExtensionId == "remix");
        if (remix is null) return;

        var wasConnected = _remixConnected;
        var oldDisc = _disc;
        _remixConnected = remix.IsConnected;
        _disc = remix.Disc;

        if (wasConnected != _remixConnected && RemixText != "Module: checking…")
            ShowStatus(_remixConnected ? "Module connected" : "Module disconnected");
        if (_disc != null && (oldDisc is null || oldDisc.ProductCode != _disc.ProductCode || oldDisc.Title != _disc.Title))
        {
            ShowStatus($"Disc inserted: {_disc.Title ?? _disc.SystemName}");
            _preferDisc = true; // the newest thing put in is what the hero shows
            _discEntry = null;
            _ = LookupDiscAsync(_disc);
        }
        else if (_disc is null) { _discEntry = null; _discLookupCts?.Cancel(); if (oldDisc != null) DiscRemoved?.Invoke(); }
        if (_disc is null && oldDisc != null && remix.Cartridge is { CartridgeInserted: true }) _preferDisc = false; // disc out: show the cart

        var oldCart = _cart;
        _cart = remix.Cartridge;
        if (_cart is { } c && (oldCart is null || oldCart.ModuleType != c.ModuleType))
            ShowStatus($"{c.ModuleName ?? "Cart module"} ({c.ModuleType}) detected");
        else if (_cart is { CartridgeInserted: true } && oldCart is { CartridgeInserted: false })
        {
            ShowStatus($"{_cart.ModuleType} cartridge inserted");
            _preferDisc = false;
        }
        else if (_cart is { CartridgeInserted: false } && oldCart is { CartridgeInserted: true })
        {
            ShowStatus($"{_cart.ModuleType} cartridge removed");
            if (_disc != null) _preferDisc = true; // cart out: show the disc
        }

        UpdateModuleText();
        if (_cart is not { CartridgeInserted: true }) { if (_cartGame != null) CartGameChanged?.Invoke(null); _cartGame = null; _identifyCts?.Cancel(); }
        else if (oldCart is not { CartridgeInserted: true } || _cart.ModuleType != oldCart.ModuleType) _ = IdentifyAsync(_cart);
        ApplyHero();
    }

    /// <summary>Saves the cartridge to this PC: (progress, cancel) → the message to show.</summary>
    public Func<Action<string>, CancellationToken, Task<string>>? SaveCartridge { get; set; }

    /// <summary>X on the hero: save the cartridge (or disc) to this PC, showing progress in it.</summary>
    private async Task SaveRemix()
    {
        if (ShowingDisc)
        {
            if (SaveDisc is null || _startingCart) return;
            await RunBusy(ct => SaveDisc(_disc!, p => HeroSaveText = p, ct).ContinueWith(t => (string?)t.Result, ct), save: true);
            return;
        }
        if (ShowingSn) { SaveSnCart(); return; }
        if (_cart is not { CartridgeInserted: true } || SaveCartridge is null || _startingCart) return;
        _startingCart = true;
        _identifyCts?.Cancel();
        HeroSaveText = "Saving…";
        try { ShowStatus(await SaveCartridge(p => HeroSaveText = p, CancellationToken.None)); }
        finally
        {
            _startingCart = false;
            ApplyHero();
        }
    }

    private CancellationTokenSource? _busyCts;

    /// <summary>
    /// Runs a long disc job (copying takes minutes) with its progress in the hero's button text.
    /// B on the hero stops it.
    /// </summary>
    private async Task RunBusy(Func<CancellationToken, Task<string?>> job, bool save)
    {
        _startingCart = true;
        using var cts = _busyCts = new CancellationTokenSource();
        if (save) HeroSaveText = "Saving…"; else HeroPlayText = "Starting…";
        try
        {
            if (await job(cts.Token) is { } message) ShowStatus(message);
        }
        catch (OperationCanceledException) { ShowStatus("Stopped."); }
        finally
        {
            _busyCts = null;
            _startingCart = false;
            ApplyHero();
        }
    }

    /// <summary>Starts the cartridge straight from the hero, showing progress in it.</summary>
    private async Task StartCartridge()
    {
        if (_startingCart) return;
        _startingCart = true;
        _identifyCts?.Cancel(); // the play step reads the label itself
        HeroPlayText = "Starting…";
        try
        {
            var error = await PlayCartridge!(p => HeroPlayText = p, CancellationToken.None);
            if (error != null) ShowStatus(error);
        }
        finally
        {
            _startingCart = false;
            ApplyHero();
        }
    }

    /// <summary>Reads which game the cartridge is (its header), then shows its name and picture.</summary>
    private async Task IdentifyAsync(CartridgeInfo cart)
    {
        if (IdentifyCartridge is not { } identify) return;
        _identifyCts?.Cancel();
        var cts = _identifyCts = new CancellationTokenSource();
        try
        {
            // Right after a cart goes in, the module's port can vanish for a moment: try a few times.
            (string Title, string? Code)? game = null;
            for (var attempt = 1; ; attempt++)
            {
                try { game = await identify(cts.Token); break; }
                catch (Exception e) when (attempt < 6 && e is IOException or InvalidOperationException or TimeoutException)
                {
                    Trace($"identify cart attempt {attempt}: {e.Message}");
                    await Task.Delay(2000, cts.Token);
                }
            }
            Trace($"identify cart: {game?.Title ?? "(no label)"}");
            if (cts.IsCancellationRequested || _cart is not { CartridgeInserted: true }) return;
            _cartGame = game;
            CartGameChanged?.Invoke(game);
            if (game is { } g) ShowStatus($"Cartridge: {g.Title}");
            ApplyHero();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or TimeoutException or NotSupportedException)
        {
            // Couldn't read it now; the hero keeps the plain "cartridge" text.
            Trace($"identify cart failed: {e.GetType().Name}: {e.Message}");
        }
    }

    private static void Trace(string text)
    {
        if (Environment.GetEnvironmentVariable("OPENMEGA_TRACE") is { Length: > 0 } f)
            try { File.AppendAllText(f, $"{DateTime.Now:HH:mm:ss.fff} {text}\n"); } catch (IOException) { }
    }

    /// <summary>Shows a picture of the game behind the hero text (found or downloaded in the background).</summary>
    private void ShowArt(string? systemId, string? title, string? region)
    {
        var key = systemId != null && title != null ? $"{systemId}|{title}|{region}" : null;
        if (key == _artFor) return;
        _artFor = key;
        var old = HeroArt;
        HeroArt = null;
        old?.Dispose();
        // Flash carts have no box art online: Open-Mega has its own (Assets/Boxart, made by tools/art).
        if (systemId == "n64" && title == "SummerCart64")
        {
            try { HeroArt = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://OpenMega/Assets/Boxart/SummerCart64.png"))); }
            catch (Exception e) when (e is IOException or FileNotFoundException) { }
            return;
        }
        if (key is null || Art?.Invoke() is not { } art) return;
        _ = Task.Run(async () =>
        {
            var path = await art.FindAsync(systemId!, title!, region, OpenMega.Core.Artwork.ArtKind.Boxarts)
                       ?? await art.FindAsync(systemId!, title!, region, OpenMega.Core.Artwork.ArtKind.Titles);
            Trace($"hero art {systemId} {title} {region}: {path ?? "(none)"}");
            if (path is null) return;
            Avalonia.Media.Imaging.Bitmap? bmp = null;
            try { bmp = new Avalonia.Media.Imaging.Bitmap(path); } catch (Exception) { return; }
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_artFor == key) HeroArt = bmp;
                else bmp.Dispose();
            });
        });
    }

    private void ApplyHero()
    {
        var disc = _preferDisc;
        if (!_startingCart)
        {
            HeroPlayText = disc ? "Play from Disc" : "Play from Cart";
            HeroSaveText = disc ? "Save CD" : "Save Cart";
        }
        HasHeroSwap = CanSwapSource;
        HeroCanEject = _remixConnected && ShowingDisc && EjectDisc != null;
        HeroSwapText = disc ? "Cartridge" : "Disc";
        if (ShowingSn) { ApplySnHero(_sno!); return; }
        if (!_remixConnected)
        {
            ClearHero("");
            HeroTitle = "No module loaded";
            HeroSubtitle = "Connect the Module Loader or an Operator Loader over USB to play games from it.";
        }
        else if (RemixExtensionPolymegaRunning())
        {
            ClearHero("");
            HeroTitle = "Module Loader in use";
            HeroSubtitle = "Another app is using the Module Loader right now. Close it and O-Mega reconnects.";
        }
        else if (disc && _disc is null)
        {
            ClearHero("DISC DRIVE");
            HeroTitle = "No disc";
            HeroSubtitle = "Put a game disc in the drive.";
        }
        else if (disc && _disc is { } d)
        {
            var sys = d.SystemId != null ? KnownSystems.Get(d.SystemId) : null;
            // redump's name: "Jade Cocoon - Story of the Tamamayu (USA)" → title + region.
            var (name, nameRegion) = _discEntry is { } e ? OpenMega.Core.Artwork.GameArt.FromFileTitle(e.Name) : (null, null);
            var region = nameRegion ?? _discEntry?.Region ?? OpenMega.Core.Artwork.GameArt.DiscRegion(d.ProductCode);
            HeroLabel = "DISC DRIVE";
            HasHeroTag = sys != null;
            HeroTag = sys?.ShortName ?? "";
            HeroTagBrush = sys != null ? SystemBrushes.Accent(sys) : Brushes.Transparent;
            HeroTitle = name ?? d.Title ?? d.VolumeLabel ?? "Unknown disc";
            HeroSubtitle = string.Join("  ·  ", new[] { $"{d.SystemName} disc", d.ProductCode, region }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            if (d.SystemName == "Sega Dreamcast")
                HeroSubtitle += "\nA plays your library copy of this game (a PC drive can't read Dreamcast game data).";
            HeroBrush = sys != null ? SystemBrushes.Hero(sys) : new SolidColorBrush(Color.Parse("#101217"));
            HeroHasGame = sys != null;
            ShowArt(sys?.Id, name ?? d.Title, region);
        }
        else if (_cart is { } c)
        {
            var sys = c.SystemId != null ? KnownSystems.Get(c.SystemId) : null;
            var module = c.ModuleName != null ? $"{c.ModuleName} {c.ModuleType} module" : $"{c.ModuleType} module";
            HeroLabel = module.ToUpperInvariant();
            HasHeroTag = sys != null;
            HeroTag = sys?.ShortName ?? c.ModuleType;
            HeroTagBrush = sys != null ? SystemBrushes.Accent(sys) : Brushes.Transparent;
            HeroBrush = sys != null ? SystemBrushes.Hero(sys) : new SolidColorBrush(Color.Parse("#101217"));
            HeroHasGame = false;
            if (c.CartridgeInserted)
            {
                HeroTitle = _cartGame?.Title ?? $"{sys?.Name ?? c.ModuleType} cartridge";
                HeroSubtitle = _cartGame != null
                    ? $"{sys?.Name ?? c.ModuleType} cartridge{(_cartGame.Value.Code is { } code ? " · " + code : "")}{(OpenMega.Core.Artwork.GameArt.N64Region(_cartGame.Value.Code) is { } rg ? " · " + rg : "")}"
                    : $"In the {module}.";
                HeroHasGame = true;
                if (_cartGame is { } g && sys != null) ShowArt(sys.Id, g.Title, OpenMega.Core.Artwork.GameArt.N64Region(g.Code));
                else ShowArt(null, null, null);
            }
            else
            {
                HeroTitle = "Insert a cartridge";
                ShowArt(null, null, null);
                HeroSubtitle = $"The {module} is ready. Put a cartridge in it.";
            }
        }
        else
        {
            ClearHero("CART MODULE");
            HeroTitle = "No cart module";
            HeroSubtitle = "Attach a cart module to the Module Loader to play cartridges.";
        }
    }

    /// <summary>An empty hero: no game, no tag, no picture.</summary>
    private void ClearHero(string label)
    {
        HeroLabel = label;
        ShowArt(null, null, null);
        HasHeroTag = false;
        HeroHasGame = false;
        HeroBrush = new SolidColorBrush(Color.Parse("#101217"));
    }

    // ───────────── actions ─────────────

    [RelayCommand]
    public void SelectMenu(MenuItemViewModel item)
    {
        if (item.IsAction)
        {
            OpenScreenRequested?.Invoke(item.Key);
            return;
        }
        var changed = !item.IsSelected;
        foreach (var m in Menu) m.IsSelected = m == item;
        UpdateFocusFlags();
        _settings.Set(_scope, MenuSettingKey, item.Key);
        if (changed || item.Key == "mygames") { if (item.Key == "mygames") SetOpenSystem(null); else RefreshTiles(); }
    }

    private void SetOpenSystem(string? systemId)
    {
        var previous = _openSystem;
        _openSystem = systemId;
        _settings.Set(_scope, SystemSettingKey, systemId ?? "");
        RefreshTiles(systemId is null ? previous : null);
    }

    [RelayCommand]
    public void ActivateTile(TileViewModel? tile)
    {
        tile ??= SelectedTile;
        switch (tile)
        {
            case SystemTileViewModel s:
                SetOpenSystem(s.System.Id);
                break;
            case CompanyTileViewModel c:
                _openCompany = c.Company;
                RefreshTiles();
                break;
            case GameTileViewModel g:
                if (g.IsDemo || string.IsNullOrEmpty(g.Entry.Game.FilePath))
                    ShowStatus($"“{g.Title}” is a demo entry with no game file. Add your own games with Add Games.");
                else OpenStart(g); // Start Game, cheats, patch
                break;
        }
    }

    /// <summary>A game from the library should start.</summary>
    public event Action<Game>? PlayRequested;

    public long ProfileId => _profile.Id;

    /// <summary>Plays the cartridge in the module: (progress, cancel) → null when it started, or what went wrong.</summary>
    public Func<Action<string>, CancellationToken, Task<string?>>? PlayCartridge { get; set; }
    private bool _startingCart;

    [RelayCommand]
    public void PlayRemix()
    {
        if (ShowingDisc)
        {
            if (PlayDisc is null || _startingCart) return;
            _ = RunBusy(ct => PlayDisc(_disc!, p => HeroPlayText = p, ct), save: false);
            return;
        }
        if (ShowingSn) { PlaySnCart(); return; }
        if (_cart is { CartridgeInserted: true })
        {
            if (PlayCartridge is null) { OpenScreenRequested?.Invoke("cartridge"); return; }
            _ = StartCartridge();
            return;
        }
        ShowStatus(HeroTitle);
    }

    [RelayCommand]
    public void ToggleFavorite()
    {
        if (SelectedTile is not GameTileViewModel g) return;
        var fav = !g.IsFavorite;
        _library.SetFavorite(_profile.Id, g.Id, fav);
        g.IsFavorite = fav;
        g.Entry.Stats.IsFavorite = fav;
        ShowStatus(fav ? $"Added “{g.Title}” to Favorites" : $"Removed “{g.Title}” from Favorites");
        if (CurrentMenu.Key == "favorites") RefreshTiles();
    }

    // ───────────── controller / keyboard ─────────────

    public void HandleInput(InputAction action)
    {
        if (IsGameOptionsOpen) { GameOptionsInput(action); return; }
        switch (Focus)
        {
            case DashboardFocus.Menu: MenuInput(action); break;
            case DashboardFocus.Hero: HeroInput(action); break;
            case DashboardFocus.Profile: ProfileInput(action); break;
            default: GridInput(action); break;
        }

        if (action is InputAction.PreviousSection or InputAction.NextSection && Focus != DashboardFocus.Hero)
        {
            var sections = Menu.Where(m => !m.IsAction).ToList();
            var i = sections.IndexOf(CurrentMenu) + (action == InputAction.NextSection ? 1 : -1);
            SelectMenu(sections[(i + sections.Count) % sections.Count]);
        }
        // Y on a game: its options (favourite, remove, delete); on a system: its info and BIOS files. X: favourite.
        if (action == InputAction.Favorite && Focus != DashboardFocus.Hero && SelectedTile is GameTileViewModel) OpenGameOptions();
        else if (action == InputAction.Favorite && Focus != DashboardFocus.Hero && SelectedTile is SystemTileViewModel or CompanyTileViewModel) OpenSystemOptions();
        else if (action is InputAction.Favorite or InputAction.Save && Focus != DashboardFocus.Hero) ToggleFavorite();
    }

    private void MenuInput(InputAction action)
    {
        var i = Menu.IndexOf(CurrentMenu);
        switch (action)
        {
            case InputAction.Up when i > 0:
                MoveMenu(i - 1);
                break;
            case InputAction.Down when i < Menu.Count - 1:
                MoveMenu(i + 1);
                break;
            case InputAction.Up:
                Focus = DashboardFocus.Profile; // up past the menu: the player (top left)
                break;
            case InputAction.Right or InputAction.Back:
                Focus = DashboardFocus.Grid;
                break;
            case InputAction.Confirm:
                if (CurrentMenu.IsAction) OpenScreenRequested?.Invoke(CurrentMenu.Key);
                else Focus = DashboardFocus.Grid;
                break;
        }
    }

    // Moving through the menu previews each section; action entries are only highlighted.
    private void MoveMenu(int index)
    {
        var item = Menu[index];
        foreach (var m in Menu) m.IsSelected = m == item;
        if (!item.IsAction)
        {
            _settings.Set(_scope, MenuSettingKey, item.Key);
            if (item.Key == "mygames") { _openSystem = null; _openCompany = null; }
            RefreshTiles();
        }
        UpdateFocusFlags();
    }

    private void ProfileInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Down or InputAction.Back: Focus = DashboardFocus.Menu; break;
            case InputAction.Right: Focus = DashboardFocus.Hero; break;
            case InputAction.Confirm: OpenProfiles(); break;
        }
    }

    private void HeroInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Back when _busyCts != null: _busyCts.Cancel(); break; // stop a disc copy
            case InputAction.Down or InputAction.Back: Focus = DashboardFocus.Grid; break;
            case InputAction.Left: Focus = DashboardFocus.Menu; break;
            case InputAction.PreviousSection or InputAction.NextSection when CanSwapSource && !_startingCart: SwapSource(); break;
            case InputAction.Confirm: PlayRemix(); break;
            case InputAction.Save: _ = SaveRemix(); break;
            case InputAction.Favorite when ShowingDisc: AskEjectDisc(); break;
        }
    }

    private void GridInput(InputAction action)
    {
        var cols = Math.Max(1, Columns);
        var i = SelectedIndex;
        switch (action)
        {
            case InputAction.Left:
                if (i % cols == 0 || i < 0) Focus = DashboardFocus.Menu; else SelectedIndex = i - 1;
                break;
            case InputAction.Right:
                if (i >= 0 && i < Tiles.Count - 1 && (i + 1) % cols != 0) SelectedIndex = i + 1;
                break;
            case InputAction.Up:
                if (i - cols >= 0) SelectedIndex = i - cols; else Focus = DashboardFocus.Hero;
                break;
            case InputAction.Down:
                if (i + cols < Tiles.Count) SelectedIndex = i + cols;
                else if (i / cols < (Tiles.Count - 1) / cols) SelectedIndex = Tiles.Count - 1; // short last row
                break;
            case InputAction.Confirm:
                ActivateTile(null);
                break;
            case InputAction.Back:
                if (CurrentMenu.Key == "mygames" && _openSystem != null)
                {
                    if (SortByCompany) _openCompany ??= KnownSystems.Get(_openSystem).Manufacturer; // back to its company's systems
                    SetOpenSystem(null);
                }
                else if (CurrentMenu.Key == "mygames" && _openCompany != null)
                {
                    var company = _openCompany;
                    _openCompany = null;
                    RefreshTiles("company:" + company);
                }
                else Focus = DashboardFocus.Menu;
                break;
        }
    }
}
