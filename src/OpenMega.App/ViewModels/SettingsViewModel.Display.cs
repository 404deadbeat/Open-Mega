using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.App.Services;
using OpenMega.Core.Models;
using OpenMega.Core.Services;

namespace OpenMega.App.ViewModels;

public partial class ChoiceViewModel(string label, string? detail, Action choose) : ObservableObject
{
    public string Label { get; } = label;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDetail))] public partial string? Detail { get; set; } = detail;
    public bool HasDetail => Detail is not null;
    public Action Choose { get; } = choose;
    /// <summary>Y on the row (e.g. replace a BIOS file), or null.</summary>
    public Action? Alternate { get; init; }
    [ObservableProperty] public partial bool IsFocused { get; set; }
    [ObservableProperty] public partial bool IsCurrent { get; set; }

    /// <summary>A colour shown as a small square before the label (tile colours), or null.</summary>
    public Avalonia.Media.IBrush? Swatch { get; init; }
    public bool HasSwatch => Swatch is not null;
}

/// <summary>Display settings: which screen, and its resolution. Picked from a list (A opens it).</summary>
public partial class SettingsViewModel
{
    public ObservableCollection<ChoiceViewModel> Choices { get; } = [];
    [ObservableProperty] public partial bool IsPicking { get; set; }
    [ObservableProperty] public partial string PickTitle { get; set; } = "";
    [ObservableProperty] public partial string? PickNote { get; set; }
    [ObservableProperty] public partial int ChoiceIndex { get; set; }

    private DispatcherTimer? _keepTimer;
    private Action? _onPickerClosed;

    private string? ScreenSetting => _settings.Get(ISettingsStore.GlobalScope, ScreenKey);
    private string? ResolutionSetting => _settings.Get(ISettingsStore.GlobalScope, ResolutionKey);

    private void RefreshDisplay()
    {
        if (!OperatingSystem.IsWindows()) { _screen.Value = _resolution.Value = "—"; return; }
        var all = DisplayModes.All();
        var current = DisplayModes.Find(ScreenSetting);
        _screen.Value = all.Count <= 1 ? "Only one screen" : current?.Label ?? "Main screen";
        _resolution.Value = DisplayModes.Mode.Parse(ResolutionSetting) is { } m ? m.Label : "Desktop";
    }

    partial void OnChoiceIndexChanged(int value)
    {
        for (var i = 0; i < Choices.Count; i++) Choices[i].IsFocused = i == value;
    }

    private void OpenPicker(Action fill)
    {
        if (!OperatingSystem.IsWindows()) { Message = "Display settings are for Windows."; return; }
        Choices.Clear();
        PickNote = null;
        _onPickerClosed = null;
        fill();
        if (Choices.Count == 0) return;
        var current = Choices.ToList().FindIndex(c => c.IsCurrent);
        ChoiceIndex = -1;
        ChoiceIndex = Math.Max(0, current);
        IsPicking = true;
    }

    private void ClosePicker()
    {
        IsPicking = false;
        _keepTimer?.Stop();
        _keepTimer = null;
        var after = _onPickerClosed;
        _onPickerClosed = null;
        after?.Invoke();
        RefreshDisplay();
    }

    [RelayCommand]
    private void PickChoice(ChoiceViewModel choice)
    {
        ChoiceIndex = Choices.IndexOf(choice);
        choice.Choose();
    }

    [System.Runtime.Versioning.SupportedOSPlatformGuard("windows")]
    private static bool Windows => OperatingSystem.IsWindows();

    private void PickScreen()
    {
        if (!Windows) return;
        PickTitle = "Screen";
        var current = DisplayModes.Find(ScreenSetting);
        foreach (var d in DisplayModes.All())
            Choices.Add(new ChoiceViewModel(d.Label, $"{d.Hz} Hz", () =>
            {
                var before = ScreenSetting;
                _settings.Set(ISettingsStore.GlobalScope, ScreenKey, d.Device);
                // A resolution is for one screen; the new screen starts at its own.
                if (!string.Equals(before, d.Device, StringComparison.OrdinalIgnoreCase))
                    _settings.Set(ISettingsStore.GlobalScope, ResolutionKey, "");
                Message = DisplayChanged?.Invoke() ?? $"O-Mega is on screen {d.Number}.";
                ClosePicker();
            }) { IsCurrent = d.Device == current?.Device });
    }

    private void PickResolution()
    {
        if (!Windows) return;
        var screen = DisplayModes.Find(ScreenSetting);
        if (screen is null) return;
        PickTitle = $"Resolution · Screen {screen.Number}";
        var desktop = DisplayModes.DesktopMode(screen.Device);
        var chosen = DisplayModes.Mode.Parse(ResolutionSetting);
        Choices.Add(new ChoiceViewModel("Desktop", desktop is { } dm ? $"Windows' own · {dm.Label}" : "Windows' own",
            () => ChooseResolution(null)) { IsCurrent = chosen is null });
        foreach (var m in DisplayModes.ModesFor(screen.Device))
            Choices.Add(new ChoiceViewModel(m.Label, m == desktop ? "Desktop" : null, () => ChooseResolution(m)) { IsCurrent = m == chosen });
    }

    private void ChooseResolution(DisplayModes.Mode? mode)
    {
        var before = ResolutionSetting ?? "";
        var key = mode?.Key ?? "";
        if (key == before) { ClosePicker(); return; }
        _settings.Set(ISettingsStore.GlobalScope, ResolutionKey, key);
        if (DisplayChanged?.Invoke() is { } error)
        {
            _settings.Set(ISettingsStore.GlobalScope, ResolutionKey, before);
            DisplayChanged?.Invoke();
            PickNote = error;
            return;
        }
        // A window just changes size. A screen changing mode might go blank: ask, and go back if nobody answers.
        if (!Fullscreen || mode is null) { Message = mode is null ? "Back to the desktop resolution." : $"Window set to {mode.Value.Width} × {mode.Value.Height}."; ClosePicker(); return; }
        AskToKeep(mode.Value, before);
    }

    private void AskToKeep(DisplayModes.Mode mode, string before)
    {
        Choices.Clear();
        PickTitle = $"Keep {mode.Width} × {mode.Height} · {mode.Hz} Hz?";
        var left = 15;
        var undo = new ChoiceViewModel("Go back", null, () => Revert(before));
        Choices.Add(new ChoiceViewModel("Keep this resolution", null, () => { Message = $"Resolution set to {mode.Label}."; ClosePicker(); }));
        Choices.Add(undo);
        ChoiceIndex = -1;
        ChoiceIndex = 0;
        PickNote = $"Going back in {left} seconds.";
        _onPickerClosed = null;
        _keepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _keepTimer.Tick += (_, _) =>
        {
            if (--left <= 0) { Revert(before); return; }
            PickNote = $"Going back in {left} seconds.";
        };
        _keepTimer.Start();
    }

    private void Revert(string before)
    {
        _settings.Set(ISettingsStore.GlobalScope, ResolutionKey, before);
        DisplayChanged?.Invoke();
        Message = "Went back to the previous resolution.";
        ClosePicker();
    }

    private void PickerInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up when ChoiceIndex > 0: ChoiceIndex--; break;
            case InputAction.Down when ChoiceIndex < Choices.Count - 1: ChoiceIndex++; break;
            case InputAction.Confirm when ChoiceIndex >= 0 && ChoiceIndex < Choices.Count: Choices[ChoiceIndex].Choose(); break;
            case InputAction.Back:
                // While asking to keep a resolution, B means go back to the old one.
                if (_keepTimer is not null) Choices[^1].Choose();
                else ClosePicker();
                break;
        }
    }
}
