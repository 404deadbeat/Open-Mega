using Avalonia.Media;
using OpenMega.App.Services;
using OpenMega.Core.Systems;

namespace OpenMega.App.ViewModels;

/// <summary>Epilogue's SN Operator on the hero: its SNES cartridge, A plays it, X saves it to this PC.</summary>
public partial class DashboardViewModel
{
    private SnCart? _sno;
    private string? _operatorName;
    private bool _snConnected => _operatorName != null;

    /// <summary>An Epilogue Operator (SN, GB, ...) was plugged in or out: it counts as a module, top left.</summary>
    public void SetOperator(string? name)
    {
        if (_operatorName == name) return;
        var old = _operatorName;
        _operatorName = name;
        ShowStatus(name != null ? $"{name} module connected" : $"{old} module disconnected");
        UpdateModuleText();
    }

    /// <summary>Top left: which modules are plugged in (the Remix, the SN Operator), lit while any is.</summary>
    private void UpdateModuleText()
    {
        RemixText = (_remixConnected, _snConnected) switch
        {
            (true, true) => "2 modules connected",
            (true, false) => "Module connected",
            (false, true) => $"{_operatorName} module connected",
            _ => "Module not connected",
        };
        RemixDotBrush = new SolidColorBrush(Color.Parse(_remixConnected || _snConnected ? "#22D3C5" : "#5C6272"));
    }

    /// <summary>Plays the SN Operator's cartridge: null when it started, or what went wrong (set by the main view model).</summary>
    public Func<SnCart, string?>? PlaySn { get; set; }

    /// <summary>Saves the SN Operator's cartridge to this PC: the message to show (set by the main view model).</summary>
    public Func<SnCart, string>? SaveSn { get; set; }

    /// <summary>The hero shows the SN Operator when no disc or Remix cartridge is up there.</summary>
    private bool ShowingSn => _sno != null && !ShowingDisc && !(_remixConnected && _cart is { CartridgeInserted: true });

    public void UpdateSnOperator(SnCart? cart)
    {
        var was = _sno;
        _sno = cart;
        if (cart is { RomPath: not null } && (was?.Checksum != cart.Checksum || was.RomPath is null))
        {
            ShowStatus($"{_operatorName ?? "Operator"}: {cart.Title}");
            _preferDisc = false; // the newest thing put in is what the hero shows
        }
        else if (cart is null && was is { RomPath: not null }) ShowStatus($"{_operatorName ?? "Operator"} cartridge removed");
        ApplyHero();
    }

    private void ApplySnHero(SnCart sn)
    {
        var sys = KnownSystems.Get(sn.SystemId);
        HeroLabel = (_operatorName ?? "Operator").ToUpperInvariant();
        HasHeroTag = sn.RomPath != null; // no system tag on "in use" or "reading"
        HeroTag = sys.ShortName;
        HeroTagBrush = SystemBrushes.Accent(sys);
        HeroBrush = SystemBrushes.Hero(sys);
        HeroTitle = sn.Title;
        HeroSubtitle = sn.Note ?? (sn.RomPath is null
            ? "Reading the cartridge…"
            : string.Join("  ·  ", new[] { $"{sys.Name} cartridge", sn.Region, sn.SramPath != null ? "its save comes along" : null }
                .Where(s => s != null)));
        HeroHasGame = sn.RomPath != null;
        if (sn.RomPath != null) ShowArt(sn.SystemId, sn.Title, sn.Region);
        else ShowArt(null, null, null);
    }

    private void PlaySnCart()
    {
        if (_sno is not { RomPath: not null } sn || PlaySn is null) { ShowStatus(_sno?.Note ?? HeroTitle); return; }
        if (PlaySn(sn) is { } error) ShowStatus(error);
    }

    private void SaveSnCart()
    {
        if (_sno is not { RomPath: not null } sn || SaveSn is null) { ShowStatus(_sno?.Note ?? HeroTitle); return; }
        ShowStatus(SaveSn(sn));
    }
}
