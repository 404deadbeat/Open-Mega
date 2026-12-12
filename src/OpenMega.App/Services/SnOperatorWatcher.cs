using System.Globalization;
using System.Runtime.Versioning;
using Avalonia.Threading;
using OpenMega.Hardware;

namespace OpenMega.App.Services;

/// <summary>The cartridge in the SN Operator. RomPath is null while it's being read (or when it can't be).</summary>
public sealed record SnCart(string Title, string? Region, ushort Checksum, string? RomPath, string? SramPath, string? Note, string SystemId = "snes");

/// <summary>
/// Watches Epilogue's SN Operator: when a SNES cartridge goes in, reads it once (about a second)
/// into O-Mega's cache, so it can be played or saved. Paused while a game is running.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SnOperatorWatcher : IDisposable
{
    private readonly string _cacheFolder;
    private readonly string _gbCacheFolder;
    private readonly Func<bool> _paused;
    private readonly CancellationTokenSource _cts = new();

    public SnCart? Current { get; private set; }

    /// <summary>The Epilogue Operator plugged in (SN, GB, ...), else null.</summary>
    public OperatorDevice? Device { get; private set; }

    /// <summary>An Operator was plugged in, swapped or unplugged (UI thread). Null: none.</summary>
    public event Action<OperatorDevice?>? DeviceChanged;

    /// <summary>The cartridge changed (UI thread). Null: no SN Operator, or no cartridge in it.</summary>
    public event Action<SnCart?>? Changed;

    private readonly Func<string, string?> _database;

    /// <param name="database">Finds one of RetroArch's game databases by file name (names the games), or null.</param>
    public SnOperatorWatcher(string dataRoot, Func<bool> paused, Func<string, string?> database)
    {
        _database = database;
        _cacheFolder = Path.Combine(dataRoot, "Cache", "SN Operator");
        _gbCacheFolder = Path.Combine(dataRoot, "Cache", "GB Operator");
        MoveOldGameBoyCopies();
        _paused = paused;
        _ = Task.Run(() => Loop(_cts.Token));
    }

    private async Task Loop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Which Operator is plugged in is checked even during a game (it only reads Windows' device list);
                // the cartridge is only read when no game is running.
                if (UpdateDevice() is { } device && !_paused()) Check(device, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                if (e is not (IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException or InvalidOperationException or OperationCanceledException))
                    Log(e); // unexpected (a cable pulled mid-read, say): keep watching anyway
                // Another app (Playback) has the port, or the cart was pulled mid-read: say so and try again shortly.
                Set(e is UnauthorizedAccessException
                    ? new SnCart($"{Device?.Name ?? "Operator"} in use", null, 0, null, null, $"Another app is using the {Device?.Name ?? "Operator"}. Close it and O-Mega reads the cartridge.")
                    : Current is { RomPath: not null } ? Current : null);
            }
            try { await _wake.WaitAsync(2000, ct); } catch (OperationCanceledException) { break; }
        }
    }

    private readonly SemaphoreSlim _wake = new(0);

    /// <summary>Looks again now (USB Hardware's Rescan).</summary>
    public void ScanNow() { if (_wake.CurrentCount == 0) _wake.Release(); }

    /// <summary>Which Operator is plugged in; a different one (or none) clears the old cartridge. Null when none can be read.</summary>
    private OperatorDevice? UpdateDevice()
    {
        var device = SnOperator.FindOperator();
        if (device != Device)
        {
            Device = device;
            Set(null); // the old Operator's cartridge is gone with it
            Dispatcher.UIThread.Post(() => DeviceChanged?.Invoke(device));
        }
        // Only the commands seen from Playback are sent; Operators without them are shown, not read.
        return device is { CanRead: true } ? device : null;
    }

    private static void Log(Exception e)
    {
        if (Environment.GetEnvironmentVariable("OPENMEGA_TRACE") is { Length: > 0 } f)
            try { File.AppendAllText(f, $"{DateTime.Now:T} Operator watcher: {e}\n"); } catch (IOException) { }
    }

    private void Check(OperatorDevice device, CancellationToken ct)
    {
        var port = device.Port;
        if (device.Kind == OperatorKind.Gb) { CheckGb(port, ct); return; }
        var status = SnOperator.Status(port);
        if (!status.Inserted) { Set(null); return; }
        if (Current is { RomPath: not null } c && c.Checksum == status.Checksum) return; // same cartridge, already read

        Directory.CreateDirectory(_cacheFolder);
        // One folder per cartridge (named by its checksum), the game inside named like the saved copy,
        // so playing from the cart and from the library share one save.
        var folder = Path.Combine(_cacheFolder, status.Checksum.ToString("X4"));
        Directory.CreateDirectory(folder);
        // Read from the cartridge each time it goes in, so what plays is what is in the slot now.
        foreach (var old in Directory.EnumerateFiles(folder, "*.sfc")) Forget(old);
        string cached;
        {
            Set(new SnCart("Reading the cartridge…", null, status.Checksum, null, null, null));
            var image = SnOperator.ReadRom(port, null, ct);
            var title = Nice(image.Title);
            var region = Region(image.Rom, image.HiRom);
            var known = Known("Nintendo - Super Nintendo Entertainment System.rdb", image.Rom);
            cached = Path.Combine(folder, Safe(known ?? (region != null ? $"{title} ({region})" : title)) + ".sfc");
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
        var (shown, shownRegion) = Shown(cached);
        Set(new SnCart(shown, shownRegion, status.Checksum, cached, sramPath, null, "snes"));
    }

    /// <summary>Beta 36 kept Game Boy copies under "SN Operator\GB xxxx"; they belong to the GB Operator.</summary>
    private void MoveOldGameBoyCopies()
    {
        try
        {
            if (!Directory.Exists(_cacheFolder)) return;
            foreach (var old in Directory.EnumerateDirectories(_cacheFolder, "GB *"))
            {
                var target = Path.Combine(_gbCacheFolder, Path.GetFileName(old)[3..]);
                if (Directory.Exists(target)) continue;
                Directory.CreateDirectory(_gbCacheFolder);
                Directory.Move(old, target);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The GB Operator: a Game Boy or Game Boy Color cartridge, read the same way.</summary>
    private void CheckGb(string port, CancellationToken ct)
    {
        var status = SnOperator.GbStatus(port);
        if (!status.Inserted) { Set(null); return; }
        if (Current is { RomPath: not null } c && c.Checksum == status.Id) return; // same cartridge, already read
        if (SnOperator.GbUnsupported(status) is { } why) { Set(new SnCart("Game Boy cartridge", null, status.Id, null, null, why, "gb")); return; }

        var folder = Path.Combine(_gbCacheFolder, status.Id.ToString("X4"));
        Directory.CreateDirectory(folder);
        // Read from the cartridge each time it goes in, so what plays is what is in the slot now.
        foreach (var old in Directory.EnumerateFiles(folder).Where(f => f.EndsWith(".gb", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".gbc", StringComparison.OrdinalIgnoreCase))) Forget(old);
        string cached;
        {
            Set(new SnCart("Reading the cartridge…", null, status.Id, null, null, null, "gb"));
            var image = SnOperator.ReadGbRom(port, null, ct);
            if (!image.ChecksumOk)
            {
                Set(new SnCart(Nice(image.Title, "Game Boy cartridge"), null, status.Id, null, null, "The cartridge didn't read cleanly. Clean the contacts and reseat it.", "gb"));
                return;
            }
            var known = Known(image.Color ? "Nintendo - Game Boy Color.rdb" : "Nintendo - Game Boy.rdb", image.Rom)
                        ?? Known(image.Color ? "Nintendo - Game Boy.rdb" : "Nintendo - Game Boy Color.rdb", image.Rom);
            cached = Path.Combine(folder, Safe(known ?? Nice(image.Title, "Game Boy cartridge")) + (image.Color ? ".gbc" : ".gb"));
            File.WriteAllBytes(cached, image.Rom);
        }
        string? savePath = null;
        if (status.RamBytes > 0)
        {
            var save = SnOperator.ReadGbSave(port, ct);
            if (save.Length > 0)
            {
                savePath = Path.ChangeExtension(cached, ".srm");
                File.WriteAllBytes(savePath, save);
            }
        }
        var (shown, region) = Shown(cached);
        var system = cached.EndsWith(".gbc", StringComparison.OrdinalIgnoreCase) ? "gbc" : "gb";
        Set(new SnCart(shown, region, status.Id, cached, savePath, null, system));
    }

    private static void Forget(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    /// <summary>The game's name in RetroArch's database, found by the copy's CRC, e.g. "Legend of Zelda, The - Oracle of Ages (USA)".</summary>
    private string? Known(string database, byte[] rom) =>
        _database(database) is { } db ? OpenMega.Core.Artwork.GameDatabase.NameForCrc(db, Crc32(rom)) : null;

    /// <summary>What the dashboard shows for a copy: "The Legend of Zelda - Oracle of Ages" and its region.</summary>
    private static (string Title, string? Region) Shown(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        return (OpenMega.Core.Artwork.GameDatabase.ReadableTitle(name), OpenMega.Core.Artwork.GameArt.FromFileTitle(name).Region);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    private void Set(SnCart? cart)
    {
        if (Equals(cart, Current)) return;
        Current = cart;
        Dispatcher.UIThread.Post(() => Changed?.Invoke(cart));
    }

    /// <summary>"SUPER MARIO KART" → "Super Mario Kart".</summary>
    private static string Nice(string header, string blank = "SNES cartridge") =>
        header.Length == 0 ? blank : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(header.ToLowerInvariant());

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
