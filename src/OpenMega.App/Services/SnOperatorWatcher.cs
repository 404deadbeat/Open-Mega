using System.Globalization;
using System.Runtime.Versioning;
using Avalonia.Threading;
using OpenMega.Hardware;

namespace OpenMega.App.Services;

/// <summary>The cartridge in the SN Operator. RomPath is null while it's being read (or when it can't be).</summary>
public sealed record SnCart(string Title, string? Region, ushort Checksum, string? RomPath, string? SramPath, string? Note);

/// <summary>
/// Watches Epilogue's SN Operator: when a SNES cartridge goes in, reads it once (about a second)
/// into O-Mega's cache, so it can be played or saved. Paused while a game is running.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SnOperatorWatcher : IDisposable
{
    private readonly string _cacheFolder;
    private readonly Func<bool> _paused;
    private readonly CancellationTokenSource _cts = new();

    public SnCart? Current { get; private set; }

    /// <summary>The Epilogue Operator plugged in (SN, GB, ...), else null.</summary>
    public OperatorDevice? Device { get; private set; }

    /// <summary>An Operator was plugged in, swapped or unplugged (UI thread). Null: none.</summary>
    public event Action<OperatorDevice?>? DeviceChanged;

    /// <summary>The cartridge changed (UI thread). Null: no SN Operator, or no cartridge in it.</summary>
    public event Action<SnCart?>? Changed;

    public SnOperatorWatcher(string dataRoot, Func<bool> paused)
    {
        _cacheFolder = Path.Combine(dataRoot, "Cache", "SN Operator");
        _paused = paused;
        _ = Task.Run(() => Loop(_cts.Token));
    }

    private async Task Loop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_paused()) Check(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException or InvalidOperationException)
            {
                // Another app (Playback) has the port, or the cart was pulled mid-read: say so and try again shortly.
                Set(e is UnauthorizedAccessException
                    ? new SnCart("SN Operator in use", null, 0, null, null, "Another app is using the SN Operator. Close it and O-Mega reads the cartridge.")
                    : Current is { RomPath: not null } ? Current : null);
            }
            try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { break; }
        }
    }

    private void Check(CancellationToken ct)
    {
        var device = SnOperator.FindOperator();
        if (device != Device)
        {
            Device = device;
            Dispatcher.UIThread.Post(() => DeviceChanged?.Invoke(device));
        }
        // Only the SN Operator's commands are known (from Playback); others are shown, not read.
        if (device is not { CanRead: true }) { Set(null); return; }
        var port = device.Port;
        var status = SnOperator.Status(port);
        if (!status.Inserted) { Set(null); return; }
        if (Current is { RomPath: not null } c && c.Checksum == status.Checksum) return; // same cartridge, already read

        // Read before? Use the copy (the checksum names it).
        Directory.CreateDirectory(_cacheFolder);
        // One folder per cartridge (named by its checksum), the game inside named like the saved copy,
        // so playing from the cart and from the library share one save.
        var folder = Path.Combine(_cacheFolder, status.Checksum.ToString("X4"));
        Directory.CreateDirectory(folder);
        var cached = Directory.EnumerateFiles(folder, "*.sfc").FirstOrDefault();
        if (cached is null)
        {
            Set(new SnCart("Reading the cartridge…", null, status.Checksum, null, null, null));
            var image = SnOperator.ReadRom(port, null, ct);
            var title = Nice(image.Title);
            var region = Region(image.Rom, image.HiRom);
            cached = Path.Combine(folder, Safe(region != null ? $"{title} ({region})" : title) + ".sfc");
            File.WriteAllBytes(cached, image.Rom);
            if (!image.ChecksumOk)
            {
                File.Delete(cached);
                Set(new SnCart(title, null, status.Checksum, null, null, "The cartridge didn't read cleanly. Clean the contacts and reseat it."));
                return;
            }
        }
        // The save memory changes as the cart is played on a real console, so it's read every time.
        string? sramPath = null;
        if (status.SramBytes > 0)
        {
            var sram = SnOperator.ReadSram(port, ct);
            if (sram.Length > 0)
            {
                sramPath = Path.ChangeExtension(cached, ".srm");
                File.WriteAllBytes(sramPath, sram);
            }
        }
        var rom = File.ReadAllBytes(cached);
        var info = SnOperator.Check(rom);
        Set(new SnCart(Nice(info.Title), Region(rom, info.HiRom), status.Checksum, cached, sramPath, null));
    }

    private void Set(SnCart? cart)
    {
        if (Equals(cart, Current)) return;
        Current = cart;
        Dispatcher.UIThread.Post(() => Changed?.Invoke(cart));
    }

    /// <summary>"SUPER MARIO KART" → "Super Mario Kart".</summary>
    private static string Nice(string header) =>
        header.Length == 0 ? "SNES cartridge" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(header.ToLowerInvariant());

    /// <summary>The header's country byte, as libretro's names write it.</summary>
    private static string? Region(byte[] rom, bool hiRom)
    {
        var at = (hiRom ? 0xFFC0 : 0x7FC0) + 0x19;
        return at < rom.Length ? rom[at] switch
        {
            0x00 => "Japan",
            0x01 => "USA",
            0x02 or 0x03 or 0x04 or 0x05 or 0x06 or 0x07 or 0x08 or 0x09 or 0x0A or 0x0B => "Europe",
            0x0D => "Korea",
            _ => null,
        } : null;
    }

    private static string Safe(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }

    public void Dispose() => _cts.Cancel();
}
