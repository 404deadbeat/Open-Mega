using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenMega.Core.Hardware;
using OpenMega.Core.Models;

namespace OpenMega.App.ViewModels;

public sealed class HardwareComponentViewModel(HardwareComponent c)
{
    private static readonly IBrush Ok = new SolidColorBrush(Color.Parse("#22D3C5"));
    private static readonly IBrush Missing = new SolidColorBrush(Color.Parse("#5C6272"));
    private static readonly IBrush Planned = new SolidColorBrush(Color.Parse("#FFC53D"));

    public string Name { get; } = c.Name;
    public string Detail { get; } = c.Detail;
    public IBrush Dot { get; } = c.IsPlanned ? Planned : c.IsPresent ? Ok : Missing;
    public string State { get; } = c.IsPlanned ? "PLANNED" : c.IsPresent ? "OK" : "—";
}

public sealed class HardwareCardViewModel(HardwareSnapshot s)
{
    public string DisplayName { get; } = s.DisplayName;
    public string Summary { get; } = s.Summary;
    public bool IsConnected { get; } = s.IsConnected;
    public IBrush StatusBrush { get; } = new SolidColorBrush(Color.Parse(s.IsConnected ? "#22D3C5" : "#E5484D"));
    public IReadOnlyList<HardwareComponentViewModel> Components { get; } = s.Components.Select(c => new HardwareComponentViewModel(c)).ToList();
    public bool HasDisc { get; } = s.Disc != null;
    public string DiscTitle { get; } = s.Disc?.Title ?? s.Disc?.VolumeLabel ?? "Untitled disc";
    public string DiscLine { get; } = s.Disc is { } d
        ? string.Join("  ·  ", new[] { d.SystemName, d.ProductCode, $"Drive {d.Drive}" }.Where(x => !string.IsNullOrWhiteSpace(x)))
        : "";
    public string UpdatedText { get; } = $"Checked {s.TakenAt:h:mm:ss tt}";
}

public partial class HardwareCenterViewModel : ViewModelBase, IInputHandler
{
    public ObservableCollection<HardwareCardViewModel> Cards { get; } = [];
    [ObservableProperty] public partial bool IsScanning { get; set; } = true;

    public event Action? BackRequested;
    public event Action? RescanRequested;

    public void Update(IReadOnlyList<HardwareSnapshot> snapshots)
    {
        Cards.Clear();
        foreach (var s in snapshots) Cards.Add(new HardwareCardViewModel(s));
        IsScanning = false;
    }

    public void HandleInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Back or InputAction.Menu:
                BackRequested?.Invoke();
                break;
            case InputAction.Confirm:
                IsScanning = true;
                RescanRequested?.Invoke();
                break;
        }
    }
}
