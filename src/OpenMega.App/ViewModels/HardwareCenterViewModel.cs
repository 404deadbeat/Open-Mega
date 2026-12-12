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
    // The panel on the right: the Remix shows its disc drive; the SN Operator its cartridge.
    public string PanelTitle { get; init; } = "DISC IN DRIVE";
    public string? PanelNote { get; init; } = "Playing discs straight from the drive comes with emulator integration.";
    public string EmptyText { get; init; } = "No disc. Insert a game disc and it shows up here.";
    public bool HasPanelNote => !string.IsNullOrEmpty(PanelNote);

    public string DisplayName { get; } = s.DisplayName;
    public string Summary { get; } = s.Summary;
    public bool IsConnected { get; } = s.IsConnected;
    public IBrush StatusBrush { get; } = new SolidColorBrush(Color.Parse(s.IsConnected ? "#22D3C5" : "#E5484D"));
    public IReadOnlyList<HardwareComponentViewModel> Components { get; } = s.Components.Select(c => new HardwareComponentViewModel(c)).ToList();
    public bool HasDisc { get; init; } = s.Disc != null;
    public string DiscTitle { get; init; } = s.Disc?.Title ?? s.Disc?.VolumeLabel ?? "Untitled disc";
    public string DiscLine { get; init; } = s.Disc is { } d
        ? string.Join("  ·  ", new[] { d.SystemName, d.ProductCode, $"Drive {d.Drive}" }.Where(x => !string.IsNullOrWhiteSpace(x)))
        : "";
    public string UpdatedText { get; } = $"Checked {s.TakenAt:h:mm:ss tt}";
}

public partial class HardwareCenterViewModel : ViewModelBase, IInputHandler
{
    public ObservableCollection<HardwareCardViewModel> Cards { get; } = [];
    private IReadOnlyList<HardwareSnapshot> _snaps = [];
    private HardwareCardViewModel? _sn;
    [ObservableProperty] public partial bool IsScanning { get; set; } = true;

    public event Action? BackRequested;
    public event Action? RescanRequested;

    public void Update(IReadOnlyList<HardwareSnapshot> snapshots)
    {
        _snaps = snapshots;
        Rebuild();
        IsScanning = false;
    }

    /// <summary>Epilogue's SN Operator: a card of its own, below the Remix.</summary>
    public void SetSnOperator(OpenMega.Hardware.OperatorDevice? device, OpenMega.App.Services.SnCart? cart)
    {
        var connected = device != null;
        var port = device?.Port;
        var name = "Epilogue " + (device?.Name ?? "Operator");
        var canRead = device is { CanRead: true };
        var reading = cart is { RomPath: null, Note: null };
        var slot = !connected ? "\u2014"
            : !canRead ? "Recognised. Reading its cartridges needs a recording of Epilogue's Playback reading one."
            : cart is null ? "Empty. Put a cartridge in."
            : cart.Note ?? (reading ? "Reading the cartridge\u2026" : cart.Title);
        var snap = new HardwareSnapshot("operator", name, connected, connected ? "Connected" : "Not connected",
        [
            new HardwareComponent("USB connection", connected ? $"{port}. O-Mega only sends the read commands Epilogue's Playback uses." : "Not detected. Check the USB cable.", connected),
            new HardwareComponent("Cartridge slot", slot, cart is { RomPath: not null }),
            new HardwareComponent("Save memory", cart is { RomPath: not null } ? (cart.SramPath != null ? "Read. It comes along when you play the cart." : "This cartridge has none.") : "\u2014", cart?.SramPath != null),
        ], null, DateTime.Now);
        _sn = new HardwareCardViewModel(snap)
        {
            PanelTitle = "CARTRIDGE",
            HasDisc = canRead && cart is { RomPath: not null },
            DiscTitle = cart?.Title ?? "",
            DiscLine = cart is null ? "" : string.Join("  \u00b7  ", new[] { OpenMega.Core.Systems.KnownSystems.Get(cart.SystemId).Name, cart.Region, $"Checksum {cart.Checksum:X4}" }.Where(x => x != null)),
            PanelNote = "On the dashboard, A plays it and X saves it to this PC.",
            EmptyText = !connected ? "Plug in an Epilogue Operator and its cartridge shows up here."
                : !canRead ? $"O-Mega can't read the {device!.Name}'s cartridges yet."
                : "No cartridge. Put one in and it shows up here.",
        };
        Rebuild();
    }

    private void Rebuild()
    {
        Cards.Clear();
        // What's plugged in comes first.
        var all = _snaps.Select(s => new HardwareCardViewModel(s)).ToList();
        if (_sn != null) all.Add(_sn);
        foreach (var c in all.OrderBy(c => !c.IsConnected)) Cards.Add(c);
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
