using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.App.Input;
using OpenMega.Core.Models;
using OpenMega.Hardware;

namespace OpenMega.App.ViewModels;

public partial class ControllerRowViewModel : ObservableObject
{
    /// <summary>The controller's id for its profile (pc0…pc3, remix1…remix4); empty for the other rows.</summary>
    public string Id { get; init; } = "";
    public bool IsRemix { get; init; }
    public string Section { get; init; } = "";
    public bool HasSection => Section.Length > 0;
    /// <summary>"P1"…"P4", or "–" for a controller past the fourth player.</summary>
    public string Position { get; init; } = "";
    public bool HasPosition => Position.Length > 0;
    public string Title { get; init; } = "";
    [ObservableProperty] public partial string Hint { get; set; } = "";
    [ObservableProperty] public partial string Value { get; set; } = "";
    /// <summary>The O-Mega player this controller is assigned to ("Anyone" when none).</summary>
    [ObservableProperty] public partial string PlayerName { get; set; } = "";
    public bool IsController => Id.StartsWith("pc") || Id.StartsWith("remix");
    /// <summary>Which picture to draw: an Xbox-style pad (PC), an N64 pad or a SNES pad (Remix).</summary>
    public bool IsN64 => Title.StartsWith("N64");
    public bool IsSnes => Title.StartsWith("SNES");
    public bool IsXbox => Title.StartsWith("Xbox");
    /// <summary>A controller O-Mega doesn't recognise (a wheel, an arcade stick…): the plain picture.</summary>
    public bool IsOther => IsController && !IsXbox && !IsN64 && !IsSnes;
    /// <summary>Its button list: "n64", "snes", or "xbox" for any PC controller.</summary>
    public string Kind => IsN64 ? "n64" : IsSnes ? "snes" : "xbox";
    [ObservableProperty] public partial bool IsFocused { get; set; }
    /// <summary>A button on this controller is held right now (so you can tell which one it is).</summary>
    [ObservableProperty] public partial bool IsPressed { get; set; }
}

/// <summary>
/// The Controllers screen: every controller plugged in now, which player it is in O-Mega's player, and its
/// profile. Press a button on a controller and its row lights up.
/// </summary>
public partial class ControllersViewModel : ViewModelBase, IInputHandler
{
    private const int StickPress = 12000;
    private readonly GamepadInput _pad;
    private readonly ControllerProfiles _profiles;
    private readonly Func<List<RemixPadState>> _remixPads;
    private readonly bool _hasRemix;
    private readonly Func<IReadOnlyList<(long Id, string Name)>> _players;
    private readonly DispatcherTimer _timer;
    private string _seen = "";

    public ObservableCollection<ControllerRowViewModel> Rows { get; } = [];
    [ObservableProperty] public partial int FocusIndex { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    public event Action? BackRequested;
    /// <summary>A controller was chosen: open its setup (owner and buttons).</summary>
    public event Action<ControllerRowViewModel>? SetupRequested;

    public ControllersViewModel(GamepadInput pad, ControllerProfiles profiles, Func<List<RemixPadState>> remixPads, bool hasRemix,
        Func<IReadOnlyList<(long Id, string Name)>>? players = null)
    {
        _pad = pad;
        _profiles = profiles;
        _remixPads = remixPads;
        _hasRemix = hasRemix;
        _players = players ?? (() => []);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Background, (_, _) => Tick());
    }

    /// <summary>Opens the screen: lists the controllers and starts watching their buttons.</summary>
    public void Refresh()
    {
        Message = null;
        Rebuild();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    /// <summary>The controllers in player order: (id, is Remix, name, where it's plugged in).</summary>
    private List<(string Id, bool Remix, string Name, string Where)> Plugged()
    {
        var pc = _pad.ReadForGame(withExternal: false).Where(p => p.Slot >= 0)
            .Select(p => (ControllerProfiles.PcId(p.Slot), false, GamepadInput.IsGamepad(p.Slot) ? "Xbox-style controller" : "Controller", $"USB or Bluetooth · Windows controller {p.Slot + 1}"));
        var remix = _remixPads()
            .Select(s => (ControllerProfiles.RemixId(s.Port), true, s.IsSnes ? "SNES controller" : "N64 controller", $"Module Loader · port {s.Port}"));
        if (Environment.GetEnvironmentVariable("OPENMEGA_TEST_PADS") == "1") // screenshots on a PC with none plugged in
        {
            if (!pc.Any(p => p.Item1 == ControllerProfiles.PcId(0)))
                pc = pc.Append((ControllerProfiles.PcId(0), false, "Xbox-style controller", "USB or Bluetooth · Windows controller 1"));
            if (!pc.Any(p => p.Item1 == ControllerProfiles.PcId(1)))
                pc = pc.Append((ControllerProfiles.PcId(1), false, "Controller", "USB or Bluetooth · Windows controller 2"));
            remix = remix.Append((ControllerProfiles.RemixId(1), true, "N64 controller", "Module Loader · port 1"))
                .Append((ControllerProfiles.RemixId(2), true, "SNES controller", "Module Loader · port 2"));
        }
        return [.. _profiles.RemixFirst ? remix.Concat(pc) : pc.Concat(remix)];
    }

    /// <summary>The id of the controller that is Player 1 right now, or null when none is plugged in.</summary>
    /// <summary>A plugged-in controller's buttons held now (see ButtonMaps), or null when it's gone.</summary>
    public int? ReadBits(string id)
    {
        if (id.StartsWith("pc") && int.TryParse(id[2..], out var slot))
            foreach (var p in _pad.ReadForGame(withExternal: false))
                if (p.Slot == slot) return ButtonMaps.Bits(p);
        if (id.StartsWith("remix") && int.TryParse(id[5..], out var port))
            foreach (var s in _remixPads())
                if (s.Port == port) return ButtonMaps.Bits(s);
        // A pretend controller (OPENMEGA_TEST_PADS) has nothing held.
        return Plugged().Any(p => p.Id == id) ? 0 : null;
    }

    public string? Player1Controller() => Plugged().Select(p => p.Id).FirstOrDefault();

    private void Rebuild()
    {
        var focusedId = FocusIndex >= 0 && FocusIndex < Rows.Count ? Rows[FocusIndex].Id : null;
        var plugged = Plugged();
        _seen = string.Join(",", plugged.Select(p => p.Id));
        Rows.Clear();
        if (plugged.Count == 0)
            Rows.Add(new ControllerRowViewModel
            {
                Section = "PLUGGED IN",
                Title = "No controllers plugged in",
                Hint = "Plug in a USB controller, pair a Bluetooth one, or plug a controller into the Module Loader. It shows here right away.",
            });
        for (var i = 0; i < plugged.Count; i++)
        {
            var (id, remix, name, where) = plugged[i];
            var row = new ControllerRowViewModel
            {
                Id = id,
                IsRemix = remix,
                Section = i == 0 ? "PLUGGED IN" : "",
                Position = i < 4 ? $"P{i + 1}" : "–",
                Title = name,
                Hint = i < 4 ? where : where + " · games take 4 players, so this one isn't used",
            };
            Describe(row);
            Rows.Add(row);
        }
        if (_hasRemix)
            Rows.Add(new ControllerRowViewModel
            {
                Id = "order",
                Section = "PLAYER ORDER",
                Title = "Player 1 is",
                Hint = "Which controllers count first when both the Module Loader and the PC have some plugged in.",
                Value = _profiles.RemixFirst ? "The Module Loader's controllers" : "The PC's controllers",
            });
        var again = focusedId is null ? -1 : Rows.ToList().FindIndex(r => r.Id == focusedId);
        FocusIndex = again >= 0 ? again : Math.Min(FocusIndex, Rows.Count - 1);
        UpdateFocus();
    }

    private void Describe(ControllerRowViewModel row, string? where = null)
    {
        var player = _profiles.PlayerFor(row.Id) is { } pid ? _players().FirstOrDefault(p => p.Id == pid).Name : null;
        row.PlayerName = player ?? "Anyone";
        if (where != null) row.Hint = where;
    }

    /// <summary>Every 80 ms: a controller came or went → list again; a held button → light its row.</summary>
    private void Tick()
    {
        var pc = _pad.ReadForGame(withExternal: false).Where(p => p.Slot >= 0).ToList();
        var remix = _remixPads();
        var now = string.Join(",", Plugged().Select(p => p.Id));
        if (now != _seen) { Rebuild(); return; }
        var held = new HashSet<string>();
        foreach (var p in pc)
            if (p.Buttons != 0 || p.LeftTrigger || p.RightTrigger || Math.Abs((int)p.LeftX) > StickPress || Math.Abs((int)p.LeftY) > StickPress
                || Math.Abs((int)p.RightX) > StickPress || Math.Abs((int)p.RightY) > StickPress)
                held.Add(ControllerProfiles.PcId(p.Slot));
        foreach (var s in remix)
            if (s.Buttons1 != 0 || s.Buttons2 != 0 || s.Snes != 0 || Math.Abs((int)s.StickX) > 30 || Math.Abs((int)s.StickY) > 30)
                held.Add(ControllerProfiles.RemixId(s.Port));
        foreach (var r in Rows) r.IsPressed = held.Contains(r.Id);
    }

    partial void OnFocusIndexChanged(int value) => UpdateFocus();

    private void UpdateFocus()
    {
        for (var i = 0; i < Rows.Count; i++) Rows[i].IsFocused = i == FocusIndex;
    }

    [RelayCommand]
    private void ActivateRow(ControllerRowViewModel row)
    {
        FocusIndex = Rows.IndexOf(row);
        Activate();
    }

    /// <summary>A controller's row: its setup. The order row: the other order.</summary>
    private void Activate()
    {
        if (FocusIndex < 0 || FocusIndex >= Rows.Count) return;
        var row = Rows[FocusIndex];
        if (row.Id == "order")
        {
            _profiles.RemixFirst = !_profiles.RemixFirst;
            Rebuild();
            FocusIndex = Rows.Count - 1;
            Message = _profiles.RemixFirst ? "The Module Loader's controllers are now the first players." : "The PC's controllers are now the first players.";
            return;
        }
        if (row.IsController) { Stop(); SetupRequested?.Invoke(row); }
    }

    [RelayCommand]
    private void ChangePlayerOf(ControllerRowViewModel row)
    {
        FocusIndex = Rows.IndexOf(row);
        NextPlayer();
    }

    private static string Who(ControllerRowViewModel row) => row.Position is "–" ? $"The {row.Title}" : $"Player {row.Position[1..]}'s {row.Title}";

    /// <summary>The focused controller's next O-Mega player (after the last one: anyone again).</summary>
    private void NextPlayer()
    {
        if (FocusIndex < 0 || FocusIndex >= Rows.Count || !Rows[FocusIndex].IsController) return;
        var row = Rows[FocusIndex];
        var players = _players();
        if (players.Count == 0) { Message = "There are no players yet. Make them with the player picture at the top of the dashboard."; return; }
        var now = _profiles.PlayerFor(row.Id);
        var at = now is { } n ? players.ToList().FindIndex(p => p.Id == n) : -1;
        long? next = at + 1 < players.Count ? players[at + 1].Id : null;
        _profiles.SetPlayer(row.Id, next);
        Describe(row);
        Message = next is null
            ? $"{Who(row)} isn't anyone's now."
            : $"{Who(row)} now belongs to {row.PlayerName}.";
    }

    public void HandleInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up when FocusIndex > 0: FocusIndex--; break;
            case InputAction.Down when FocusIndex < Rows.Count - 1: FocusIndex++; break;
            case InputAction.Confirm: Activate(); break;
            case InputAction.Back: Stop(); Message = null; BackRequested?.Invoke(); break;
        }
    }
}
