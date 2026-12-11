using System.Collections.ObjectModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.App.Input;
using OpenMega.Core.Models;

namespace OpenMega.App.ViewModels;

public partial class ControlRowViewModel(string section, string title, string hint, InputAction? action = null) : ObservableObject
{
    public string Section { get; } = section;
    public string Title { get; } = title;
    public string Hint { get; } = hint;
    public InputAction? Action { get; } = action;
    public bool HasSection => Section.Length > 0;
    [ObservableProperty] public partial string Value { get; set; } = "";
    [ObservableProperty] public partial bool IsFocused { get; set; }
    [ObservableProperty] public partial bool IsCapturing { get; set; }
}

public partial class ControlsViewModel : ViewModelBase, IInputHandler
{
    private readonly KeyBindings _keys;
    private readonly GamepadInput _pad;
    private readonly Func<int> _remixPads;
    private readonly ControlRowViewModel _remix;
    private readonly ControlRowViewModel _controller, _swap, _reset;

    public ObservableCollection<ControlRowViewModel> Rows { get; } = [];
    [ObservableProperty] public partial int FocusIndex { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    /// <summary>True while waiting for a key press to bind.</summary>
    public bool IsCapturing => Rows.Any(r => r.IsCapturing);

    public event Action? BackRequested;

    public ControlsViewModel(KeyBindings keys, GamepadInput pad, Func<int>? remixPads = null)
    {
        _keys = keys;
        _pad = pad;

        _remixPads = remixPads ?? (() => 0);
        _controller = new("CONTROLLER", "PC controllers", "Xbox-style (XInput) controllers over Bluetooth or USB. A select · B back · Y favorite · LB/RB sections · Start hardware · View add games.");
        _remix = new("", "Remix module controllers", "Controllers plugged into the Element Module. N64: A select · B back · Z favorite · L/R sections · Start hardware · D-pad or stick to move.");
        _swap = new("", "Swap A and B", "Use Nintendo-style buttons: B selects, A goes back.");
        Rows.Add(_controller);
        Rows.Add(_remix);
        Rows.Add(_swap);

        var first = true;
        foreach (var (action, name) in KeyBindings.Actions)
        {
            Rows.Add(new ControlRowViewModel(first ? "KEYBOARD" : "", name, "", action));
            first = false;
        }
        _reset = new("", "Reset keyboard to defaults", "Arrow keys, Enter and Esc always work, whatever you set here.");
        Rows.Add(_reset);

        pad.ConnectionChanged += _ => Refresh();
        Refresh();
    }

    public void Refresh()
    {
        var n = _pad.ConnectedCount;
        _controller.Value = n == 0 ? "None connected" : $"{n} connected";
        var rp = _remixPads();
        _remix.Value = rp == 0 ? "None connected" : $"{rp} connected";
        _swap.Value = _pad.SwapAB ? "On" : "Off";
        foreach (var r in Rows.Where(r => r.Action != null))
            r.Value = KeyBindings.Describe(_keys.KeysFor(r.Action!.Value));
        _reset.Value = "";
        UpdateFocus();
    }

    partial void OnFocusIndexChanged(int value) => UpdateFocus();

    private void UpdateFocus()
    {
        for (var i = 0; i < Rows.Count; i++) Rows[i].IsFocused = i == FocusIndex;
    }

    [RelayCommand]
    private void ActivateRow(ControlRowViewModel row)
    {
        FocusIndex = Rows.IndexOf(row);
        Activate();
    }

    private void Activate()
    {
        var row = Rows[FocusIndex];
        if (row == _swap)
        {
            _pad.SetSwapAB(!_pad.SwapAB);
            _swap.Value = _pad.SwapAB ? "On" : "Off";
            Message = _pad.SwapAB ? "B now selects and A goes back." : "A selects and B goes back.";
        }
        else if (row == _reset)
        {
            _keys.ResetToDefaults();
            Refresh();
            Message = "Keyboard reset to the default keys.";
        }
        else if (row.Action != null)
        {
            foreach (var r in Rows) r.IsCapturing = false;
            row.IsCapturing = true;
            row.Value = "Press a key…  (Esc cancels)";
            Message = null;
        }
    }

    /// <summary>Called by the window with the raw key while <see cref="IsCapturing"/>.</summary>
    public void CaptureKey(Key key)
    {
        var row = Rows.FirstOrDefault(r => r.IsCapturing);
        if (row?.Action is not { } action) return;
        row.IsCapturing = false;

        if (key == Key.Escape) { Message = "Cancelled."; Refresh(); return; }
        if (KeyBindings.IsReserved(key)) { Message = $"{KeyBindings.Name(key)} can't be used."; Refresh(); return; }

        var stolen = _keys.Bind(action, key);
        Refresh();
        var name = KeyBindings.Actions.First(a => a.Action == action).Name;
        Message = stolen is { } s
            ? $"{KeyBindings.Name(key)} is now {name}. It was removed from {KeyBindings.Actions.First(a => a.Action == s).Name}."
            : $"{KeyBindings.Name(key)} is now {name}.";
    }

    public void HandleInput(InputAction action)
    {
        if (IsCapturing)
        {
            // A controller press while waiting cancels the capture.
            foreach (var r in Rows) r.IsCapturing = false;
            Refresh();
            return;
        }
        switch (action)
        {
            case InputAction.Up when FocusIndex > 0: FocusIndex--; break;
            case InputAction.Down when FocusIndex < Rows.Count - 1: FocusIndex++; break;
            case InputAction.Confirm: Activate(); break;
            case InputAction.Back or InputAction.Left: Message = null; BackRequested?.Invoke(); break;
        }
    }
}
