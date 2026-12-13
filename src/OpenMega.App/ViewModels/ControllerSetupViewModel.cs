using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.App.Input;
using OpenMega.Core.Models;

namespace OpenMega.App.ViewModels;

public partial class SetupRowViewModel : ObservableObject
{
    /// <summary>"owner", "reset", or a button's bit.</summary>
    public string Id { get; init; } = "";
    public int Bit { get; init; }
    public string Section { get; init; } = "";
    public bool HasSection => Section.Length > 0;
    public string Title { get; init; } = "";
    [ObservableProperty] public partial string Value { get; set; } = "";
    /// <summary>The button does something other than itself.</summary>
    [ObservableProperty] public partial bool IsChanged { get; set; }
    [ObservableProperty] public partial bool IsFocused { get; set; }
    /// <summary>This button is held right now.</summary>
    [ObservableProperty] public partial bool IsPressed { get; set; }
}

/// <summary>
/// One controller's setup: who it belongs to, and what each of its buttons does in games (A or Right: the next
/// choice, Left: the one before). Holding a button lights its row. Menus keep the buttons as they are.
/// </summary>
public partial class ControllerSetupViewModel : ViewModelBase, IInputHandler
{
    private readonly ControllerProfiles _profiles;
    private readonly Func<string, int?> _readBits;
    private readonly Func<IReadOnlyList<(long Id, string Name)>> _players;
    private readonly DispatcherTimer _timer;
    private PadButton[] _buttons = [];
    private string _id = "", _kind = "xbox";

    /// <summary>The controller (for its picture, position and name).</summary>
    [ObservableProperty] public partial ControllerRowViewModel? Controller { get; set; }
    public ObservableCollection<SetupRowViewModel> Rows { get; } = [];
    [ObservableProperty] public partial int FocusIndex { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    public event Action? BackRequested;

    public ControllerSetupViewModel(ControllerProfiles profiles, Func<string, int?> readBits, Func<IReadOnlyList<(long Id, string Name)>> players)
    {
        _profiles = profiles;
        _readBits = readBits;
        _players = players;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Background, (_, _) => Tick());
    }

    public void Open(ControllerRowViewModel controller)
    {
        Controller = controller;
        _id = controller.Id;
        _kind = controller.Kind;
        _buttons = ButtonMaps.For(_kind);
        Message = null;
        Rows.Clear();
        Rows.Add(new SetupRowViewModel { Id = "owner", Section = "BELONGS TO", Title = "Owner" });
        var first = true;
        foreach (var b in _buttons)
        {
            Rows.Add(new SetupRowViewModel { Id = "button", Bit = b.Bit, Section = first ? "BUTTONS IN GAMES" : "", Title = b.Name });
            first = false;
        }
        Rows.Add(new SetupRowViewModel { Id = "reset", Section = "", Title = "Reset buttons", Value = "Every button back to itself" });
        Show();
        FocusIndex = 0;
        UpdateFocus();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private string OwnerName() =>
        _profiles.PlayerFor(_id) is { } pid && _players().FirstOrDefault(p => p.Id == pid).Name is { } n ? n : "Anyone";

    private void Show()
    {
        var map = _profiles.MapFor(_id, _kind);
        foreach (var row in Rows)
        {
            if (row.Id == "owner") row.Value = OwnerName();
            if (row.Id != "button") continue;
            var to = map.TryGetValue(row.Bit, out var t) ? t : row.Bit;
            row.Value = to == 0 ? "Nothing" : _buttons.First(b => b.Bit == to).Name;
            row.IsChanged = to != row.Bit;
        }
    }

    private void Tick()
    {
        var bits = _readBits(_id);
        if (bits is null) { Message = "This controller was unplugged."; foreach (var r in Rows) r.IsPressed = false; return; }
        foreach (var r in Rows) r.IsPressed = r.Id == "button" && (bits.Value & r.Bit) != 0;
    }

    partial void OnFocusIndexChanged(int value) => UpdateFocus();

    private void UpdateFocus()
    {
        for (var i = 0; i < Rows.Count; i++) Rows[i].IsFocused = i == FocusIndex;
    }

    [RelayCommand]
    private void ActivateRow(SetupRowViewModel row)
    {
        FocusIndex = Rows.IndexOf(row);
        Change(+1);
    }

    /// <summary>The focused row's next (+1) or previous (-1) choice.</summary>
    private void Change(int step)
    {
        if (FocusIndex < 0 || FocusIndex >= Rows.Count) return;
        var row = Rows[FocusIndex];
        switch (row.Id)
        {
            case "owner":
                var players = _players();
                if (players.Count == 0) { Message = "There are no players yet. Make them with the player picture at the top of the dashboard."; return; }
                // Choices: Anyone, then each player.
                var choices = new List<long?> { null };
                choices.AddRange(players.Select(p => (long?)p.Id));
                var at = Math.Max(0, choices.IndexOf(_profiles.PlayerFor(_id)));
                var next = choices[(at + step + choices.Count) % choices.Count];
                _profiles.SetPlayer(_id, next);
                Show();
                Message = next is null ? "This controller isn't anyone's now." : $"This controller belongs to {OwnerName()}.";
                break;
            case "button":
                var map = new Dictionary<int, int>(_profiles.MapFor(_id, _kind));
                // Choices: each button on this controller, then Nothing.
                var targets = _buttons.Select(b => b.Bit).Append(0).ToList();
                var now = map.TryGetValue(row.Bit, out var t) ? t : row.Bit;
                var to = targets[(targets.IndexOf(now) + step + targets.Count) % targets.Count];
                map[row.Bit] = to;
                _profiles.SetMap(_id, _kind, map);
                Show();
                Message = to == 0 ? $"{row.Title} does nothing in games." : to == row.Bit ? $"{row.Title} is back to itself." : $"{row.Title} now works as {row.Value} in games.";
                break;
            case "reset":
                if (step < 0) return;
                _profiles.SetMap(_id, _kind, []);
                Show();
                Message = "Every button is back to itself.";
                break;
        }
    }

    public void HandleInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up when FocusIndex > 0: FocusIndex--; break;
            case InputAction.Down when FocusIndex < Rows.Count - 1: FocusIndex++; break;
            case InputAction.Confirm or InputAction.Right: Change(+1); break;
            case InputAction.Left: Change(-1); break;
            case InputAction.Back: Stop(); Message = null; BackRequested?.Invoke(); break;
        }
    }
}
