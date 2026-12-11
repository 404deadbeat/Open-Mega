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
    DateTime TakenAt);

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
