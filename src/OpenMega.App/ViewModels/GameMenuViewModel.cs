using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenMega.App.Services;
using OpenMega.Core.Emulation;
using OpenMega.Core.Models;
using OpenMega.Core.Services;

namespace OpenMega.App.ViewModels;

/// <summary>One tile in the in-game menu.</summary>
public partial class GameMenuTile : ObservableObject
{
    public required string Id { get; init; }
    /// <summary>A Segoe Fluent Icons glyph.</summary>
    public string Icon { get; init; } = "";
    [ObservableProperty] public partial string Label { get; set; } = "";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial bool IsSelected { get; set; }
    /// <summary>The choice that's in use (a filter, for example).</summary>
    [ObservableProperty] public partial bool IsCurrent { get; set; }
    /// <summary>Nothing to do right now (Load State with no saves): shown dimmed.</summary>
    [ObservableProperty] public partial bool IsDisabled { get; set; }
    [ObservableProperty] public partial Bitmap? Picture { get; set; }
    public bool HasPicture => Picture != null;
    partial void OnPictureChanged(Bitmap? value) => OnPropertyChanged(nameof(HasPicture));
}

/// <summary>
/// The menu that opens over a game with Right + Start: a row of tiles, and a second row for
/// save slots and display choices.
/// </summary>
public partial class GameMenuViewModel : ViewModelBase
{
    private readonly GameLauncher _launcher;
    private readonly ISettingsStore _settings;
    private DisplayOptions _display = new();
    private bool _restartNeeded;
    private bool _busy;

    public ObservableCollection<GameMenuTile> Tiles { get; } = [];
    public ObservableCollection<GameMenuTile> SubTiles { get; } = [];

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string SystemTag { get; set; } = "";
    [ObservableProperty] public partial Avalonia.Media.IBrush SystemColor { get; set; } = Avalonia.Media.Brushes.Gray;
    [ObservableProperty] public partial string SizeText { get; set; } = "";
    [ObservableProperty] public partial string EmulatorText { get; set; } = "";
    [ObservableProperty] public partial string PlayTime { get; set; } = "";
    private Avalonia.Threading.DispatcherTimer? _clock;
    [ObservableProperty] public partial string SubTitle { get; set; } = "";
    [ObservableProperty] public partial bool InSubRow { get; set; }
    [ObservableProperty] public partial bool HasSubRow { get; set; }
    [ObservableProperty] public partial string Hint { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";

    private int _index, _subIndex;
    private string? _subFor;

    /// <summary>The selected tile in the second row changed (its index): the view scrolls to it.</summary>
    public event Action<int>? SubSelectionChanged;

    /// <summary>Screen shape or pixel-perfect changed: the game is reshaped live.</summary>
    public event Action? DisplayChanged;

    /// <summary>The menu is done: close it and go back to the game.</summary>
    public event Action? CloseRequested;

    public GameMenuViewModel(GameLauncher launcher, ISettingsStore settings)
    {
        _launcher = launcher;
        _settings = settings;
    }

    public void Open()
    {
        var s = _launcher.Session;
        Title = (s?.Title ?? "").ToUpperInvariant();
        if (s != null)
        {
            var sys = Core.Systems.KnownSystems.Get(s.SystemId);
            SystemTag = sys.ShortName;
            SystemColor = Avalonia.Media.Brush.Parse(sys.AccentColor);
            SizeText = File.Exists(s.RomPath) ? Size(new FileInfo(s.RomPath).Length) : "";
            EmulatorText = s.Emulator.Name.Replace("RetroArch · ", "");
            UpdateClock();
            _clock ??= new Avalonia.Threading.DispatcherTimer(TimeSpan.FromSeconds(1), Avalonia.Threading.DispatcherPriority.Background, (_, _) => UpdateClock());
            _clock.Start();
        }
        _display = s != null ? DisplayOptions.Load(_settings, s.SystemId) : new();
        _restartNeeded = false;
        Message = "";
        Tiles.Clear();
        Tiles.Add(new GameMenuTile { Id = "resume", Icon = "", Label = "Resume" });
        if (s is { IsRetroArch: true } or { IsBuiltIn: true })
        {
            Tiles.Add(new GameMenuTile { Id = "save", Icon = "", Label = "Save State" });
            Tiles.Add(new GameMenuTile { Id = "load", Icon = "", Label = "Load State", IsDisabled = !HasStates(s) });
            if (s is { Player.DiscCount: > 1, Discs.Count: > 1 })
                Tiles.Add(new GameMenuTile { Id = "disc", Icon = "\uE958", Label = "Swap Disc", Detail = DiscText(s) });
            if (s is { Player: { } player })
            {
                Tiles.Add(new GameMenuTile { Id = "fast", Icon = "\uEB9D", Label = player.FastForward ? "Normal Speed" : "Fast Forward", Detail = player.FastForward ? "On · 3× speed" : "Off", IsCurrent = player.FastForward });
                if (!player.RewindOff)
                    Tiles.Add(new GameMenuTile { Id = "rewind", Icon = "\uE7A7", Label = "Rewind", IsDisabled = player.RewindSeconds == 0,
                        Detail = player.RewindSeconds > 0 ? $"Up to {player.RewindSeconds} s back" : "" });
            }
            Tiles.Add(new GameMenuTile { Id = "display", Icon = "", Label = "Display" });
            Tiles.Add(new GameMenuTile { Id = "screenshot", Icon = "", Label = "Screenshot" });
            Tiles.Add(new GameMenuTile { Id = "reset", Icon = "", Label = "Reset" });
        }
        Tiles.Add(new GameMenuTile { Id = "exit", Icon = "", Label = "Exit Game" });
        _index = 0;
        CloseSub();
        if (s is not ({ IsRetroArch: true } or { IsBuiltIn: true })) Message = "Save states and filters work with RetroArch games and O-Mega's player.";
    }

    private void UpdateClock()
    {
        if (_launcher.Session is { } s) PlayTime = (DateTime.Now - s.Started).ToString(@"hh\:mm\:ss");
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        _ => $"{Math.Max(1, bytes / 1024)} KB",
    };

    private void RefreshLoadTile()
    {
        if (_launcher.Session is { } s && Tiles.FirstOrDefault(t => t.Id == "load") is { } load) load.IsDisabled = !HasStates(s);
    }

    private static bool HasStates(GameSession s) => Enumerable.Range(1, 4).Any(i => File.Exists(GameLauncher.StatePath(s, i)));

    public void HandleInput(InputAction action)
    {
        if (_busy) return;
        if (InSubRow)
        {
            switch (action)
            {
                case InputAction.Left: MoveSub(-1); break;
                case InputAction.Right: MoveSub(1); break;
                case InputAction.Up or InputAction.Back: CloseSub(); break;
                case InputAction.Confirm: _ = ChooseSub(); break;
                case InputAction.Favorite when _subFor == "load" || _subFor == "save": DeleteSlot(); break;
            }
            return;
        }
        switch (action)
        {
            case InputAction.Left: Move(-1); break;
            case InputAction.Right: Move(1); break;
            case InputAction.Back or InputAction.GameMenu: _ = Close(); break;
            case InputAction.Confirm or InputAction.Down: _ = Choose(action == InputAction.Down); break;
        }
    }

    private void Move(int by)
    {
        _index = Math.Clamp(_index + by, 0, Tiles.Count - 1);
        Select();
    }

    private void MoveSub(int by)
    {
        if (SubTiles.Count == 0) return;
        _subIndex = Math.Clamp(_subIndex + by, 0, SubTiles.Count - 1);
        Select();
    }

    private void Select()
    {
        for (var i = 0; i < Tiles.Count; i++) Tiles[i].IsSelected = !InSubRow && i == _index;
        for (var i = 0; i < SubTiles.Count; i++) SubTiles[i].IsSelected = InSubRow && i == _subIndex;
        if (InSubRow) SubSelectionChanged?.Invoke(_subIndex);
        Hint = InSubRow
            ? (_subFor is "save" or "load" ? "A choose · Y delete · B back" : "A choose · B back")
            : "A choose · B resume";
    }

    private void CloseSub()
    {
        InSubRow = false;
        HasSubRow = false;
        _subFor = null;
        foreach (var t in SubTiles) t.Picture?.Dispose();
        SubTiles.Clear();
        SubTitle = "";
        Select();
    }

    private async Task Choose(bool downOnly)
    {
        var tile = Tiles[_index];
        if (tile.Id is "save" or "load" or "display" or "disc" or "rewind") { OpenSub(tile.Id); return; }
        if (downOnly) return;
        switch (tile.Id)
        {
            case "resume": await Close(); break;
            case "fast" when _launcher.Session?.Player is { } fp:
                fp.FastForward = !fp.FastForward;
                tile.Label = fp.FastForward ? "Normal Speed" : "Fast Forward";
                tile.Detail = fp.FastForward ? "On · 3× speed" : "Off";
                tile.IsCurrent = fp.FastForward;
                await Close();
                break;
            case "screenshot":
                _launcher.Screenshot();
                await Close();
                break;
            case "reset":
                _busy = true;
                Message = "Starting the game over…";
                CloseRequested?.Invoke();
                if (await _launcher.Reset() is { } error) Message = error;
                _busy = false;
                break;
            case "exit":
                _busy = true;
                Message = "Closing the game…";
                CloseRequested?.Invoke();
                await _launcher.Exit();
                _busy = false;
                break;
        }
    }

    private void OpenSub(string id)
    {
        CloseSub();
        _subFor = id;
        var s = _launcher.Session!;
        if (id == "rewind")
        {
            SubTitle = "Go back";
            var most = s.Player?.RewindSeconds ?? 0;
            foreach (var seconds in most == 0 ? [] : new[] { 5, 15, 30, 60 }.Where(x => x < most - 3).Append(most).Distinct())
                SubTiles.Add(new GameMenuTile { Id = seconds.ToString(), Icon = "\uE7A7", Label = seconds == 60 ? "1 minute" : $"{seconds} seconds", Detail = seconds == most ? "As far as it goes" : "" });
        }
        else         if (id == "disc")
        {
            SubTitle = "Put in a disc";
            for (var i = 0; i < s.Discs.Count; i++)
                SubTiles.Add(new GameMenuTile
                {
                    Id = i.ToString(), Icon = "\uE958", Label = $"Disc {s.Discs[i].Number}",
                    Detail = i == s.Player?.CurrentDisc ? "In the drive" : Path.GetFileNameWithoutExtension(s.Discs[i].Path),
                    IsCurrent = i == s.Player?.CurrentDisc,
                });
        }
        else if (id is "save" or "load")
        {
            SubTitle = id == "save" ? "Save to a slot" : "Load a slot";
            for (var slot = 1; slot <= 4; slot++)
            {
                var path = GameLauncher.StatePath(s, slot);
                var exists = File.Exists(path);
                var tile = new GameMenuTile
                {
                    Id = slot.ToString(),
                    Icon = exists ? "" : "",
                    Label = $"Slot {slot}",
                    Detail = exists ? File.GetLastWriteTime(path).ToString("MMM d · h:mm tt") : "Empty",
                };
                if (exists && File.Exists(path + ".png"))
                    try { using var f = File.OpenRead(path + ".png"); tile.Picture = Bitmap.DecodeToWidth(f, 320); } catch (Exception) { }
                SubTiles.Add(tile);
            }
        }
        else
        {
            SubTitle = "Display · saved for every " + Core.Systems.KnownSystems.Get(s.SystemId).Name + " game";
            var driver = "gl";
            foreach (var f in DisplayOptions.Filters)
            {
                if (s.IsBuiltIn ? !Controls.CoreScreen.Filters.Contains(f.Id)
                    : DisplayOptions.PresetPath(s.Emulator.Program, driver, f) is null
                      && DisplayOptions.PresetPath(s.Emulator.Program, "vulkan", f) is null) continue;
                SubTiles.Add(new GameMenuTile
                {
                    Id = "filter:" + f.Id, Icon = "", Label = f.Name, Detail = f.Description,
                    IsCurrent = _display.Filter == f.Id || (_display.Filter == "" && f.Id == "none"),
                });
            }
            SubTiles.Add(new GameMenuTile { Id = "aspect", Icon = "", Label = "Screen shape", Detail = AspectText() });
            SubTiles.Add(new GameMenuTile { Id = "integer", Icon = "", Label = "Pixel-perfect", Detail = _display.PixelPerfect ? "On" : "Off" });
            if (CoreOptions.ResolutionNames(s.SystemId).Length > 0)
                SubTiles.Add(new GameMenuTile { Id = "resolution", Icon = "\uE7B3", Label = "Resolution", Detail = ResolutionText(s.SystemId) });
        }
        HasSubRow = true;
        InSubRow = true;
        _subIndex = 0;
        if (id == "display")
            _subIndex = Math.Max(0, SubTiles.ToList().FindIndex(t => t.IsCurrent));
        Select();
    }

    private static string DiscText(GameSession s) =>
        s.Player is { } p && p.CurrentDisc < s.Discs.Count ? $"Disc {s.Discs[p.CurrentDisc].Number} in" : "";

    private string ResolutionText(string systemId)
    {
        var names = CoreOptions.ResolutionNames(systemId);
        var level = _display.Resolution > 0 ? _display.Resolution : (systemId == "n64" ? 3 : 0);
        return level > 0 && level <= names.Length ? names[level - 1] : "Emulator's setting";
    }

    private string AspectText() => _display.Aspect == AspectMode.Widescreen ? "Stretched to fill" : "Original shape";

    private async Task ChooseSub()
    {
        if (SubTiles.Count == 0) return;
        var tile = SubTiles[_subIndex];
        switch (_subFor)
        {
            case "rewind":
                _busy = true;
                var back = await (_launcher.Session?.Player?.Rewind(int.Parse(tile.Id)) ?? Task.FromResult(false));
                _busy = false;
                if (!back) { Message = "Couldn't go back."; return; }
                await Close();
                break;
            case "disc":
                var index = int.Parse(tile.Id);
                if (_launcher.Session?.Player?.CurrentDisc == index) { Message = "That disc is already in."; return; }
                _busy = true;
                var changed = await _launcher.ChangeDisc(index);
                _busy = false;
                if (!changed) { Message = "The emulator didn't take the disc."; return; }
                await Close();
                break;
            case "save":
                _busy = true;
                Message = $"Saving to slot {tile.Id}…";
                var ok = await _launcher.SaveState(int.Parse(tile.Id));
                _busy = false;
                Message = ok ? $"Saved to slot {tile.Id}." : "The save didn't finish. Try again.";
                if (ok) { OpenSub("save"); _subIndex = int.Parse(tile.Id) - 1; Select(); }
                RefreshLoadTile();
                break;
            case "load":
                if (tile.Detail == "Empty") { Message = "That slot is empty."; return; }
                await _launcher.LoadState(int.Parse(tile.Id));
                await Close();
                break;
            case "display":
                if (tile.Id.StartsWith("filter:"))
                {
                    var id = tile.Id["filter:".Length..];
                    _display.Filter = id;
                    Message = _launcher.SetFilter(id) ? $"Filter: {tile.Label}" : "That filter isn't available for this game.";
                    foreach (var t in SubTiles) t.IsCurrent = t == tile;
                }
                else if (tile.Id == "aspect")
                {
                    _display.Aspect = _display.Aspect == AspectMode.Widescreen ? AspectMode.Original : AspectMode.Widescreen;
                    tile.Detail = AspectText();
                    SaveDisplay();
                }
                else if (tile.Id == "resolution" && _launcher.Session is { } rs)
                {
                    var count = CoreOptions.ResolutionNames(rs.SystemId).Length;
                    var now = _display.Resolution > 0 ? _display.Resolution : (rs.SystemId == "n64" ? 3 : 0);
                    _display.Resolution = now % count + 1;
                    tile.Detail = ResolutionText(rs.SystemId);
                    var stored = DisplayOptions.Load(_settings, rs.SystemId);
                    stored.Resolution = _display.Resolution;
                    stored.Save(_settings, rs.SystemId);
                    Message = "The emulator reads this when a game starts: it applies next time (Reset applies it now).";
                }
                else if (tile.Id == "integer")
                {
                    _display.PixelPerfect = !_display.PixelPerfect;
                    tile.Detail = _display.PixelPerfect ? "On" : "Off";
                    SaveDisplay();
                }
                break;
        }
    }

    private void SaveDisplay()
    {
        if (_launcher.Session is not { } s) return;
        var stored = DisplayOptions.Load(_settings, s.SystemId);
        stored.Aspect = _display.Aspect;
        stored.PixelPerfect = _display.PixelPerfect;
        stored.Save(_settings, s.SystemId);
        DisplayChanged?.Invoke(); // live: no restart
        Message = "Changed. You can see it behind this menu.";
    }

    private void DeleteSlot()
    {
        if (_launcher.Session is not { } s || SubTiles.Count == 0) return;
        var tile = SubTiles[_subIndex];
        var path = GameLauncher.StatePath(s, int.Parse(tile.Id));
        if (!File.Exists(path)) return;
        try
        {
            File.Delete(path);
            if (File.Exists(path + ".png")) File.Delete(path + ".png");
            Message = $"Deleted slot {tile.Id}.";
        }
        catch (IOException ex) { Message = ex.Message; }
        RefreshLoadTile();
        var keep = _subIndex;
        OpenSub(_subFor!);
        _subIndex = keep;
        Select();
    }

    /// <summary>Back to the game (restarting it in place first if the screen shape changed).</summary>
    public async Task Close()
    {
        _clock?.Stop();
        if (_restartNeeded)
        {
            _busy = true;
            Message = "Restarting with the new display settings…";
            CloseRequested?.Invoke();
            var error = await _launcher.RestartKeepingPlace();
            _busy = false;
            _restartNeeded = false;
            if (error != null) Message = error;
            return;
        }
        CloseRequested?.Invoke();
    }
}
