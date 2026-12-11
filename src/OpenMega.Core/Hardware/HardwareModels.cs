namespace OpenMega.Core.Hardware;

/// <summary>One part of a hardware device (controller, drive, interface...).</summary>
public sealed record HardwareComponent(string Name, string Detail, bool IsPresent, bool IsPlanned = false);

/// <summary>What OpenMega could read about the disc currently in a drive.</summary>
public sealed record DiscInfo(
    string Drive,
    string? VolumeLabel,
    string? SystemId,
    string SystemName,
    string? ProductCode,
    string? Title);

public sealed record HardwareSnapshot(
    string ExtensionId,
    string DisplayName,
    bool IsConnected,
    string Summary,
    IReadOnlyList<HardwareComponent> Components,
    DiscInfo? Disc,
    DateTime TakenAt)
{
    /// <summary>The Element Module and cartridge, when the device can report them.</summary>
    public CartridgeInfo? Cartridge { get; init; }
}

/// <summary>An Element Module (cartridge slot) and whether a cartridge is in it.</summary>
/// <param name="ModuleType">What the module calls itself, e.g. "N64".</param>
/// <param name="SystemId">OpenMega system id, if known.</param>
public sealed record CartridgeInfo(string ModuleType, string? ModuleName, string? SystemId, bool CartridgeInserted);

/// <summary>
/// A hardware extension (e.g. Polymega Remix). Extensions only observe devices through
/// the operating system; anything that talks to a device must live behind its own,
/// explicitly enabled feature.
/// </summary>
public interface IHardwareExtension
{
    string Id { get; }
    string DisplayName { get; }
    HardwareSnapshot Scan();
}
