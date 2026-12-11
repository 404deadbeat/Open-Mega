using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.Core.Models;
using OpenMega.Core.Services;
using OpenMega.Core.Systems;

namespace OpenMega.App.ViewModels;

public enum DashboardFocus { Filters, Games }

public partial class SectionViewModel(string key, string title) : ObservableObject
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

public partial class SystemFilterViewModel(string? systemId, string label, IBrush accent) : ObservableObject
{
    public string? SystemId { get; } = systemId;
    public string Label { get; } = label;
    public IBrush Accent { get; } = accent;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial bool IsFocused { get; set; }
}

public partial class GameTileViewModel : ObservableObject
{
    public GameTileViewModel(LibraryEntry entry)
    {
        Entry = entry;
        var sys = KnownSystems.Get(entry.Game.SystemId);
        System = sys;
        var c = Color.Parse(sys.AccentColor);
        CoverBrush = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 1, Avalonia.RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(c, 0),
                new GradientStop(Color.FromRgb((byte)(c.R * 0.25), (byte)(c.G * 0.25), (byte)(c.B * 0.25)), 1),
            },
        };
        AccentBrush = new SolidColorBrush(c);
        IsFavorite = entry.Stats.IsFavorite;
    }

    public LibraryEntry Entry { get; }
    public GameSystem System { get; }
    public long Id => Entry.Game.Id;
    public string Title => Entry.Game.Title;
    public string SystemShortName => System.ShortName;
    public string SystemName => System.Name;
    public IBrush CoverBrush { get; }
    public IBrush AccentBrush { get; }
    public bool IsDemo => Entry.Game.IsDemo;
    public string Description => Entry.Game.Description ?? "No description yet.";

    public string MetaLine => string.Join("  ·  ", new[]
    {
        System.Name,
        Entry.Game.Year?.ToString(),
        Entry.Game.Publisher,
        Entry.Game.Genre,
    }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public string PlayLine => Entry.Stats.LastPlayed is { } lp
        ? $"Last played {Humanize(lp)}  ·  {Entry.Stats.PlayCount} session{(Entry.Stats.PlayCount == 1 ? "" : "s")}  ·  {(int)Entry.Stats.PlayTime.TotalHours}h {Entry.Stats.PlayTime.Minutes}m"
        : $"Never played  ·  Added {Humanize(Entry.Game.AddedAt)}";

    [ObservableProperty] public partial bool IsFavorite { get; set; }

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

public partial class DashboardViewModel : ViewModelBase, IInputHandler
{
    private const string SectionSettingKey = "dashboard.section";
    private const string FilterSettingKey = "dashboard.system";

    private readonly ILibraryRepository _library;
    private readonly ISettingsStore _settings;
    private readonly UserProfile _profile;
    private readonly string _scope;
    private List<LibraryEntry> _entries = [];
    private readonly DispatcherTimer _statusTimer;

    public ObservableCollection<SectionViewModel> Sections { get; } =
    [
        new("recent", "Recently Played"),
        new("favorites", "Favorites"),
        new("added", "Recently Added"),
        new("all", "All Games"),
    ];

    public ObservableCollection<SystemFilterViewModel> Filters { get; } = [];
    public ObservableCollection<GameTileViewModel> Games { get; } = [];

    [ObservableProperty] public partial GameTileViewModel? SelectedGame { get; set; }
    [ObservableProperty] public partial int SelectedIndex { get; set; } = -1;
    [ObservableProperty] public partial DashboardFocus Focus { get; set; } = DashboardFocus.Games;
    [ObservableProperty] public partial string Clock { get; set; } = "";
    [ObservableProperty] public partial string? StatusMessage { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string EmptyText { get; set; } = "";
    [ObservableProperty] public partial string CountText { get; set; } = "";

    [ObservableProperty] public partial string RemixText { get; set; } = "Remix: checking…";
    [ObservableProperty] public partial IBrush RemixBrush { get; set; } = new SolidColorBrush(Color.Parse("#5C6272"));

    public void UpdateHardware(IReadOnlyList<OpenMega.Core.Hardware.HardwareSnapshot> snaps)
    {
        var remix = snaps.FirstOrDefault(s => s.ExtensionId == "remix");
        if (remix is null) return;
        var was = RemixText;
        RemixText = remix.IsConnected
            ? remix.Disc is { } d ? $"Remix · {d.Title ?? d.SystemName}" : "Remix connected"
            : "Remix not connected";
        RemixBrush = new SolidColorBrush(Color.Parse(remix.IsConnected ? "#22D3C5" : "#5C6272"));
        if (was.StartsWith("Remix connected") && !remix.IsConnected) ShowStatus("Remix disconnected");
        else if (was == "Remix not connected" && remix.IsConnected) ShowStatus("Remix connected");
    }

    public string ProfileName => _profile.Name;
    public string ProfileInitial => _profile.Name[..1].ToUpperInvariant();
    public IBrush ProfileBrush => new SolidColorBrush(Color.Parse(_profile.AvatarColor));
    public bool HasDemoGames => _entries.Any(e => e.Game.IsDemo);
    public string VersionText => "OpenMega 0.1.0 beta 1";

    private SectionViewModel CurrentSection => Sections.First(s => s.IsSelected);
    private SystemFilterViewModel? CurrentFilter => Filters.FirstOrDefault(f => f.IsSelected);

    public DashboardViewModel(ILibraryRepository library, ISettingsStore settings, UserProfile profile)
    {
        _library = library;
        _settings = settings;
        _profile = profile;
        _scope = ISettingsStore.ProfileScope(profile.Id);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _statusTimer.Tick += (_, _) => { StatusMessage = null; _statusTimer.Stop(); };

        UpdateClock();
        var clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        clockTimer.Tick += (_, _) => UpdateClock();
        clockTimer.Start();

        LoadLibrary();

        var savedSection = _settings.Get(_scope, SectionSettingKey);
        var section = Sections.FirstOrDefault(s => s.Key == savedSection)
                      ?? (_entries.Any(e => e.Stats.LastPlayed != null) ? Sections[0] : Sections[3]);
        section.IsSelected = true;

        var savedFilter = _settings.Get(_scope, FilterSettingKey);
        (Filters.FirstOrDefault(f => f.SystemId == savedFilter) ?? Filters[0]).IsSelected = true;

        RefreshGames();
    }

    private void UpdateClock() => Clock = DateTime.Now.ToString("h:mm tt");

    /// <summary>Reloads the library after games were added.</summary>
    public void ReloadLibrary()
    {
        LoadLibrary();
        if (!Filters.Any(f => f.IsSelected)) Filters[0].IsSelected = true;
        RefreshGames();
    }

    private void LoadLibrary()
    {
        _entries = _library.GetLibrary(_profile.Id).ToList();
        var selectedId = CurrentFilter?.SystemId;
        Filters.Clear();
        Filters.Add(new SystemFilterViewModel(null, "All Systems", Brushes.White));
        foreach (var sys in KnownSystems.All.Where(s => _entries.Any(e => e.Game.SystemId == s.Id)))
            Filters.Add(new SystemFilterViewModel(sys.Id, sys.ShortName, new SolidColorBrush(Color.Parse(sys.AccentColor))));
        if (selectedId != null)
            (Filters.FirstOrDefault(f => f.SystemId == selectedId) ?? Filters[0]).IsSelected = true;
        OnPropertyChanged(nameof(HasDemoGames));
    }

    private void RefreshGames(long? keepGameId = null)
    {
        keepGameId ??= SelectedGame?.Id;
        IEnumerable<LibraryEntry> q = _entries;
        if (CurrentFilter?.SystemId is { } sys) q = q.Where(e => e.Game.SystemId == sys);

        q = CurrentSection.Key switch
        {
            "recent" => q.Where(e => e.Stats.LastPlayed != null).OrderByDescending(e => e.Stats.LastPlayed),
            "favorites" => q.Where(e => e.Stats.IsFavorite).OrderBy(e => e.Game.Title),
            "added" => q.OrderByDescending(e => e.Game.AddedAt).Take(50),
            _ => q.OrderBy(e => e.Game.Title, StringComparer.CurrentCultureIgnoreCase),
        };

        Games.Clear();
        foreach (var e in q) Games.Add(new GameTileViewModel(e));

        IsEmpty = Games.Count == 0;
        EmptyText = CurrentSection.Key switch
        {
            "recent" => "Nothing played yet. Games you play will show up here.",
            "favorites" => "No favorites yet. Press Y (or F) on a game to add it.",
            _ => "No games found for this system.",
        };
        CountText = $"{Games.Count} game{(Games.Count == 1 ? "" : "s")}";

        var idx = keepGameId is { } id ? Games.ToList().FindIndex(g => g.Id == id) : -1;
        SelectedIndex = Games.Count == 0 ? -1 : Math.Max(0, idx);
    }

    partial void OnSelectedIndexChanged(int value) =>
        SelectedGame = value >= 0 && value < Games.Count ? Games[value] : null;

    partial void OnFocusChanged(DashboardFocus value)
    {
        foreach (var f in Filters) f.IsFocused = value == DashboardFocus.Filters && f.IsSelected;
    }

    public void ShowStatus(string message)
    {
        StatusMessage = message;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    [RelayCommand]
    public void SelectSection(SectionViewModel section)
    {
        foreach (var s in Sections) s.IsSelected = s == section;
        _settings.Set(_scope, SectionSettingKey, section.Key);
        RefreshGames();
    }

    [RelayCommand]
    public void SelectFilter(SystemFilterViewModel filter)
    {
        foreach (var f in Filters)
        {
            f.IsSelected = f == filter;
            f.IsFocused = f.IsSelected && Focus == DashboardFocus.Filters;
        }
        _settings.Set(_scope, FilterSettingKey, filter.SystemId ?? "");
        RefreshGames();
    }

    [RelayCommand]
    public void ToggleFavorite()
    {
        if (SelectedGame is not { } g) return;
        var fav = !g.IsFavorite;
        _library.SetFavorite(_profile.Id, g.Id, fav);
        g.IsFavorite = fav;
        g.Entry.Stats.IsFavorite = fav;
        ShowStatus(fav ? $"Added “{g.Title}” to Favorites" : $"Removed “{g.Title}” from Favorites");
        if (CurrentSection.Key == "favorites") RefreshGames();
    }

    [RelayCommand]
    public void Launch()
    {
        if (SelectedGame is not { } g) return;
        if (g.IsDemo)
        {
            ShowStatus($"“{g.Title}” is a demo entry. Game launching arrives with emulator integration.");
            return;
        }
        ShowStatus("Emulator integration arrives in a later beta.");
    }

    public void HandleInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Left when Focus == DashboardFocus.Games:
                if (SelectedIndex > 0) SelectedIndex--;
                break;
            case InputAction.Right when Focus == DashboardFocus.Games:
                if (SelectedIndex < Games.Count - 1) SelectedIndex++;
                break;
            case InputAction.Left or InputAction.Right when Focus == DashboardFocus.Filters:
                var i = Filters.IndexOf(CurrentFilter!) + (action == InputAction.Right ? 1 : -1);
                if (i >= 0 && i < Filters.Count) SelectFilter(Filters[i]);
                break;
            case InputAction.Up:
                Focus = DashboardFocus.Filters;
                break;
            case InputAction.Down:
                Focus = DashboardFocus.Games;
                break;
            case InputAction.PreviousSection or InputAction.NextSection:
                var s = Sections.IndexOf(CurrentSection) + (action == InputAction.NextSection ? 1 : -1);
                SelectSection(Sections[(s + Sections.Count) % Sections.Count]);
                break;
            case InputAction.Confirm:
                if (Focus == DashboardFocus.Filters) Focus = DashboardFocus.Games;
                else Launch();
                break;
            case InputAction.Back:
                Focus = DashboardFocus.Games;
                break;
            case InputAction.Favorite:
                ToggleFavorite();
                break;
        }
    }
}
