using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.Core.Models;

namespace OpenMega.App.ViewModels;

public partial class KeyViewModel : ObservableObject
{
    /// <summary>The character it types, or a command: shift, space, delete, done, cancel.</summary>
    public string Key { get; init; } = "";
    public int Column { get; init; }
    /// <summary>How many of the 10 columns it spans.</summary>
    public int Span { get; init; } = 1;
    public double Width => Span * 86 - 8;
    [ObservableProperty] public partial string Label { get; set; } = "";
    [ObservableProperty] public partial bool IsFocused { get; set; }
    [ObservableProperty] public partial bool IsOn { get; set; }
    public bool IsCommand => Key.Length > 1;
}

/// <summary>
/// A keyboard on the screen for players with only a controller: d-pad moves, A types, B deletes, X is a space,
/// LB is shift and Start (or the Done key) finishes. The mouse works too.
/// </summary>
public partial class OnScreenKeyboardViewModel : ObservableObject
{
    private static readonly string[] Letters = ["1234567890", "qwertyuiop", "asdfghjkl'", "zxcvbnm-.!"];

    public ObservableCollection<ObservableCollection<KeyViewModel>> Rows { get; } = [];
    [ObservableProperty] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial string Text { get; set; } = "";
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial bool Shift { get; set; }
    public int MaxLength { get; set; } = 32;

    private int _row, _col;
    private Action<string>? _done;
    private bool _shiftByHand;

    public OnScreenKeyboardViewModel()
    {
        foreach (var line in Letters)
            Rows.Add([.. line.Select((c, i) => new KeyViewModel { Key = c.ToString(), Column = i, Label = c.ToString() })]);
        Rows.Add(
        [
            new KeyViewModel { Key = "shift", Column = 0, Span = 2, Label = "⇧ Shift" },
            new KeyViewModel { Key = "space", Column = 2, Span = 3, Label = "Space" },
            new KeyViewModel { Key = "delete", Column = 5, Span = 2, Label = "⌫ Delete" },
            new KeyViewModel { Key = "cancel", Column = 7, Span = 1, Label = "✕" },
            new KeyViewModel { Key = "done", Column = 8, Span = 2, Label = "✓ Done" },
        ]);
    }

    /// <summary>Opens the keyboard on <paramref name="text"/>; <paramref name="done"/> gets the result (not on cancel).</summary>
    public void Open(string title, string text, Action<string> done)
    {
        Title = title;
        Text = text;
        _done = done;
        _shiftByHand = false;
        AutoShift();
        Focus(1, 0);
        IsOpen = true;
    }

    /// <summary>Capitals at the start of the name and after a space, unless shift was pressed by hand.</summary>
    private void AutoShift()
    {
        if (!_shiftByHand) Shift = Text.Length == 0 || Text.EndsWith(' ');
    }

    partial void OnShiftChanged(bool value)
    {
        foreach (var row in Rows)
            foreach (var k in row)
            {
                if (k.Key.Length == 1) k.Label = value ? k.Key.ToUpperInvariant() : k.Key;
                if (k.Key == "shift") k.IsOn = value;
            }
    }

    private void Focus(int row, int col)
    {
        _row = row;
        _col = col;
        for (var r = 0; r < Rows.Count; r++)
            foreach (var k in Rows[r]) k.IsFocused = r == row && col >= k.Column && col < k.Column + k.Span;
    }

    private KeyViewModel Current => Rows[_row].First(k => _col >= k.Column && _col < k.Column + k.Span);

    [RelayCommand]
    private void Press(KeyViewModel key)
    {
        var r = Rows.ToList().FindIndex(row => row.Contains(key));
        Focus(r, key.Column);
        Type(key);
    }

    private void Type(KeyViewModel key)
    {
        switch (key.Key)
        {
            case "shift": _shiftByHand = !Shift; Shift = !Shift; return;
            case "space": Add(" "); return;
            case "delete":
                if (Text.Length > 0) Text = Text[..^1];
                _shiftByHand = false;
                AutoShift();
                return;
            case "cancel": IsOpen = false; return;
            case "done": Finish(); return;
            default: Add(Shift ? key.Key.ToUpperInvariant() : key.Key); return;
        }
    }

    private void Add(string s)
    {
        if (Text.Length >= MaxLength) return;
        if (s == " " && (Text.Length == 0 || Text.EndsWith(' '))) return; // no leading or double spaces
        Text += s;
        _shiftByHand = false;
        AutoShift();
    }

    private void Finish()
    {
        IsOpen = false;
        _done?.Invoke(Text.Trim());
    }

    /// <summary>
    /// A key on a real keyboard while this one is open: letters, digits and the marks it has type, Space, Backspace,
    /// Enter finishes and Esc cancels. Arrow keys are left to move (false).
    /// </summary>
    public bool TypeKey(Avalonia.Input.Key key, bool shift)
    {
        string? c = key switch
        {
            >= Avalonia.Input.Key.A and <= Avalonia.Input.Key.Z => ((char)('a' + (key - Avalonia.Input.Key.A))).ToString(),
            >= Avalonia.Input.Key.D0 and <= Avalonia.Input.Key.D9 when !shift => ((char)('0' + (key - Avalonia.Input.Key.D0))).ToString(),
            >= Avalonia.Input.Key.NumPad0 and <= Avalonia.Input.Key.NumPad9 => ((char)('0' + (key - Avalonia.Input.Key.NumPad0))).ToString(),
            Avalonia.Input.Key.D1 when shift => "!",
            Avalonia.Input.Key.OemMinus or Avalonia.Input.Key.Subtract => "-",
            Avalonia.Input.Key.OemPeriod or Avalonia.Input.Key.Decimal => ".",
            Avalonia.Input.Key.OemQuotes => "'",
            _ => null,
        };
        if (c != null) { Add(shift && c.Length == 1 && char.IsLetter(c[0]) ? c.ToUpperInvariant() : c.Length == 1 && char.IsLetter(c[0]) && Shift ? c.ToUpperInvariant() : c); return true; }
        switch (key)
        {
            case Avalonia.Input.Key.Space: Add(" "); return true;
            case Avalonia.Input.Key.Back: Type(Rows[^1].First(k => k.Key == "delete")); return true;
            case Avalonia.Input.Key.Enter: Finish(); return true;
            case Avalonia.Input.Key.Escape: IsOpen = false; return true;
            default: return false;
        }
    }

    public void HandleInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Left: Focus(_row, Current.Column == 0 ? 9 : Current.Column - 1); break;
            case InputAction.Right: Focus(_row, Current.Column + Current.Span > 9 ? 0 : Current.Column + Current.Span); break;
            case InputAction.Up: Focus(_row == 0 ? Rows.Count - 1 : _row - 1, _col); break;
            case InputAction.Down: Focus(_row == Rows.Count - 1 ? 0 : _row + 1, _col); break;
            case InputAction.Confirm: Type(Current); break;
            case InputAction.Back: Type(Rows[^1].First(k => k.Key == "delete")); break;
            case InputAction.Save: Add(" "); break;                                   // X
            case InputAction.PreviousSection: Type(Rows[^1][0]); break;               // LB: shift
            case InputAction.Menu or InputAction.GameMenu: Finish(); break;          // Start
        }
    }
}
