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

    // A second panel under the first, for the Module Loader: the cartridge in its module.
    public bool HasCartPanel { get; init; }
    public bool HasCart { get; init; }
    public string CartTitle { get; init; } = "";
    public string CartLine { get; init; } = "";
    public string CartEmptyText { get; init; } = "";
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

    /// <summary>The Operator Loader (an SN or GB Operator): a card of its own, below the Module Loader.</summary>
    public void SetSnOperator(OpenMega.Hardware.OperatorDevice? device, OpenMega.App.Services.SnCart? cart)
    {
        var connected = device != null;
        var port = device?.Port;
        var name = "Operator Loader";
        var canRead = device is { CanRead: true };
        var reading = cart is { RomPath: null, Note: null };
        var slot = !connected ? "\u2014"
            : !canRead ? "Recognised. Reading its cartridges needs a recording of the official app reading one."
            : cart is null ? "Empty. Put a cartridge in."
            : cart.Note ?? (reading ? "Reading the cartridge\u2026" : cart.Title);
        var snap = new HardwareSnapshot("operator", name, connected, connected ? "Connected" : "Not connected",
        [
            new HardwareComponent("USB connection", connected ? $"{device!.Name} on {port}. O-Mega only sends the read commands the official app uses." : "Not detected. Check the USB cable.", connected),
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
            EmptyText = !connected ? "Plug in an Operator and its cartridge shows up here."
                : !canRead ? $"O-Mega can't read the {device!.Name}'s cartridges yet."
                : "No cartridge. Put one in and it shows up here.",
        };
        Rebuild();
    }

    private (string Title, string? Code)? _cartGame;

    /// <summary>The cartridge in the Module Loader's module, as the dashboard identified it (null: none, or not read yet).</summary>
    public void SetCartGame((string Title, string? Code)? game)
    {
        _cartGame = game;
        Rebuild();
    }

    private HardwareCardViewModel Card(HardwareSnapshot s)
    {
        if (s.ExtensionId != "remix") return new HardwareCardViewModel(s);
        var cart = s.Cartridge;
        var system = cart?.SystemId is { } id ? OpenMega.Core.Systems.KnownSystems.Get(id).Name : null;
        var inserted = s.IsConnected && cart is { CartridgeInserted: true };
        return new HardwareCardViewModel(s)
        {
            HasCartPanel = true,
            HasCart = inserted,
            CartTitle = _cartGame?.Title ?? "Reading the cartridge…",
            CartLine = string.Join("  ·  ", new[] { system, cart != null ? $"{cart.ModuleName ?? cart.ModuleType} module" : null, _cartGame?.Code }
                .Where(x => !string.IsNullOrWhiteSpace(x))),
            CartEmptyText = !s.IsConnected ? "Connect the Module Loader and the cartridge in its module shows up here."
                : cart is null ? "No module. Put one in and its cartridge shows up here."
                : "No cartridge. Put one in the module and it shows up here.",
        };
    }

    private void Rebuild()
    {
        Cards.Clear();
        // What's plugged in comes first.
        var all = _snaps.Select(Card).ToList();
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
