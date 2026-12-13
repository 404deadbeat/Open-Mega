using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.Core.Emulation;
using OpenMega.Core.Models;
using OpenMega.Core.Systems;

namespace OpenMega.App.ViewModels;

/// <summary>A row on the Emulators screen: an action ("Add an emulator…") or one of the user's emulators.</summary>
public partial class EmulatorRowViewModel : ObservableObject
{
    public EmulatorConfig? Emulator { get; init; }
    public Action? Action { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public string Value { get; init; } = "";
    public bool IsAction => Action != null;
    [ObservableProperty] public partial bool IsFocused { get; set; }
}

public partial class SystemChipViewModel(GameSystem system, bool on) : ObservableObject
{
    public GameSystem System { get; } = system;
    public string Label => System.ShortName;
    [ObservableProperty] public partial bool IsOn { get; set; } = on;
}

/// <summary>Settings → Emulators: add any program as an emulator and choose which systems it plays.</summary>
public partial class EmulatorsViewModel : ViewModelBase, IInputHandler
{
    private readonly EmulatorRegistry _registry;
    private List<EmulatorConfig> _list = [];
    private EmulatorConfig? _editing;

    public ObservableCollection<EmulatorRowViewModel> Rows { get; } = [];
    public ObservableCollection<SystemChipViewModel> Chips { get; } = [];
    [ObservableProperty] public partial int FocusIndex { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }

    [ObservableProperty] public partial bool IsEditing { get; set; }
    [ObservableProperty] public partial string EditName { get; set; } = "";
    [ObservableProperty] public partial string EditProgram { get; set; } = "";
    [ObservableProperty] public partial string EditArguments { get; set; } = "";
    [ObservableProperty] public partial string EditFolder { get; set; } = "";
    [ObservableProperty] public partial string EditTitle { get; set; } = "";

    public event Action? BackRequested;

    /// <summary>Set by the view: shows a file picker for an emulator program.</summary>
    public Func<Task<string?>>? PickProgram { get; set; }

    public const string TokensHelp =
        "{rom} game file  ·  {romdir} its folder  ·  {romname} name without extension  ·  {emudir} emulator folder  ·  {system} system id";

    public EmulatorsViewModel(EmulatorRegistry registry) => _registry = registry;

    /// <summary>O-Mega's own cores folder (set by the main view model).</summary>
    public string? OwnCores { get; set; }

    /// <summary>Starts the RetroArch download and setup (set by the main view model).</summary>
    public Action? SetUp { get; set; }

    public int Count => _registry.Load().Count;

    public void Refresh()
    {
        _list = _registry.Load();
        Rows.Clear();
        Rows.Add(new EmulatorRowViewModel
        {
            Title = "Add an emulator…", Detail = "Pick any emulator program. O-Mega fills in the settings for ones it knows.",
            Action = () => _ = AddEmulator(),
        });
        Rows.Add(new EmulatorRowViewModel
        {
            Title = "Find RetroArch", Detail = "Adds one entry for each RetroArch core you have installed.",
            Action = FindRetroArch,
        });
        var playerOn = BuiltInPlayer.IsOn(_list);
        Rows.Add(new EmulatorRowViewModel
        {
            Title = "O-Mega's own player",
            Detail = "Plays games inside O-Mega, without RetroArch: NES, SNES, N64, GameCube, Genesis, Sega CD, 32X, Master "
                     + "System, Saturn, Dreamcast, PlayStation, PS2, Game Boy, GBA, TurboGrafx-16 and CD, Neo Geo and Atari 2600. "
                     + "Its emulators are in O-Mega's Emulators\\Cores folder. Same save files as RetroArch.",
            Value = playerOn ? "On" : "Off",
            Action = () => SetPlayer(!playerOn),
        });
        if (SetUp is { } setUp)
            Rows.Add(new EmulatorRowViewModel
            {
                Title = "Download the emulators", Detail = "Downloads the player's emulator for each system from libretro (about 43 MB) and turns the player on.",
                Action = setUp,
            });
        foreach (var e in _list)
        {
            var systems = e.Systems.Count == 0 ? "No systems picked" : string.Join(", ", e.Systems.Select(s => KnownSystems.Get(s).ShortName));
            Rows.Add(new EmulatorRowViewModel
            {
                Emulator = e,
                Title = e.Name,
                Detail = File.Exists(e.Program) ? $"{systems}  ·  {e.Program}" : $"{systems}  ·  program not found: {e.Program}",
                Value = "Edit",
            });
        }
        FocusIndex = Math.Clamp(FocusIndex, 0, Rows.Count - 1);
        UpdateFocus();
    }

    private async Task AddEmulator()
    {
        if (PickProgram is null) return;
        var program = await PickProgram();
        if (program is null) return;
        if (Path.GetFileName(program).Equals("retroarch.exe", StringComparison.OrdinalIgnoreCase))
        {
            AddRetroArch(program);
            return;
        }
        BeginEdit(EmulatorPresets.For(program), isNew: true);
    }

    private void SetPlayer(bool on)
    {
        var cores = BuiltInPlayer.CoresFolder(_list, OwnCores);
        if (on && cores is null)
        {
            Message = "No emulators were found for O-Mega's player. Use “Download the emulators” first.";
            return;
        }
        var added = BuiltInPlayer.Set(_list, on, cores);
        _registry.Save(_list);
        Message = !on ? "O-Mega's own player is off: RetroArch plays those games again."
            : added == 0 ? "None of the emulators O-Mega's player uses are installed. Use “Download the emulators” first."
            : $"O-Mega's own player is on for {added} core{(added == 1 ? "" : "s")}. Try a game: the in-game menu (Right + Start) still works.";
        Refresh();
    }

    private void FindRetroArch()
    {
        if (RetroArch.Find() is { } exe) AddRetroArch(exe);
        else Message = "RetroArch wasn't found in the usual places. Use “Add an emulator…” and pick retroarch.exe.";
    }

    private void AddRetroArch(string exe)
    {
        var found = RetroArch.EntriesFor(exe);
        var added = 0;
        foreach (var e in found)
        {
            if (_list.Any(x => x.Program.Equals(e.Program, StringComparison.OrdinalIgnoreCase) && x.Arguments == e.Arguments)) continue;
            _list.Add(e);
            added++;
        }
        _registry.Save(_list);
        Message = found.Count == 0
            ? $"RetroArch is at {exe}, but none of its cores are ones O-Mega knows. Add it by hand with “-L \"cores\\name_libretro.dll\" \"{{rom}}\"”."
            : added == 0 ? "Those RetroArch cores are already added." : $"Added {added} RetroArch core{(added == 1 ? "" : "s")}.";
        Refresh();
    }

    private void BeginEdit(EmulatorConfig e, bool isNew)
    {
        _editing = isNew ? e : e.Clone();
        _editingIsNew = isNew;
        EditTitle = isNew ? "Add an emulator" : "Edit emulator";
        EditName = e.Name;
        EditProgram = e.Program;
        EditArguments = e.Arguments;
        EditFolder = e.WorkingFolder;
        Chips.Clear();
        foreach (var s in KnownSystems.All) Chips.Add(new SystemChipViewModel(s, e.Systems.Contains(s.Id)));
        Message = null;
        IsEditing = true;
    }

    private bool _editingIsNew;

    [RelayCommand]
    private async Task Browse()
    {
        if (PickProgram is null) return;
        if (await PickProgram() is { } p) EditProgram = p;
    }

    [RelayCommand]
    private void SaveEdit()
    {
        if (_editing is null) return;
        if (string.IsNullOrWhiteSpace(EditName)) { Message = "Give it a name."; return; }
        if (!File.Exists(EditProgram)) { Message = "The program wasn't found. Use Browse to pick it."; return; }
        if (!EditArguments.Contains("{rom}")) { Message = "The arguments need {rom} where the game file goes."; return; }

        _editing.Name = EditName.Trim();
        _editing.Program = EditProgram.Trim();
        _editing.Arguments = EditArguments.Trim();
        _editing.WorkingFolder = EditFolder.Trim();
        _editing.Systems = Chips.Where(c => c.IsOn).Select(c => c.System.Id).ToList();

        var i = _list.FindIndex(x => x.Id == _editing.Id);
        if (i >= 0) _list[i] = _editing; else _list.Add(_editing);
        _registry.Save(_list);
        Message = _editing.Systems.Count == 0 ? $"Saved {_editing.Name}. Pick at least one system for it to be used." : $"Saved {_editing.Name}.";
        IsEditing = false;
        Refresh();
    }

    [RelayCommand]
    private void RemoveEdit()
    {
        if (_editing is null) return;
        _list.RemoveAll(x => x.Id == _editing.Id);
        _registry.Save(_list);
        Message = _editingIsNew ? null : $"Removed {_editing.Name}.";
        IsEditing = false;
        Refresh();
    }

    /// <summary>Moves the emulator up the list: the first one that plays a system is the one used.</summary>
    [RelayCommand]
    private void MoveUpEdit()
    {
        if (_editing is null) return;
        var i = _list.FindIndex(x => x.Id == _editing.Id);
        if (i <= 0) return;
        (_list[i - 1], _list[i]) = (_list[i], _list[i - 1]);
        _registry.Save(_list);
        Message = $"{_editing.Name} moved up. It's used before the emulators below it.";
        Refresh();
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        Message = null;
    }

    partial void OnFocusIndexChanged(int value) => UpdateFocus();

    private void UpdateFocus()
    {
        for (var i = 0; i < Rows.Count; i++) Rows[i].IsFocused = i == FocusIndex;
    }

    [RelayCommand]
    private void ActivateRow(EmulatorRowViewModel row)
    {
        FocusIndex = Rows.IndexOf(row);
        Activate(row);
    }

    private void Activate(EmulatorRowViewModel row)
    {
        if (row.Action is { } a) a();
        else if (row.Emulator is { } e) BeginEdit(e, isNew: false);
    }

    public void HandleInput(InputAction action)
    {
        if (IsEditing)
        {
            if (action == InputAction.Back) CancelEdit();
            return;
        }
        switch (action)
        {
            case InputAction.Up when FocusIndex > 0: FocusIndex--; break;
            case InputAction.Down when FocusIndex < Rows.Count - 1: FocusIndex++; break;
            case InputAction.Confirm: Activate(Rows[FocusIndex]); break;
            case InputAction.Back: BackRequested?.Invoke(); break;
        }
    }
}
