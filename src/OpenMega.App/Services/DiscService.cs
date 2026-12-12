using System.Runtime.Versioning;
using Avalonia.Threading;
using OpenMega.Core.Artwork;
using OpenMega.Core.Services;
using OpenMega.Core.Hardware;
using OpenMega.Core.Models;
using OpenMega.Core.Systems;
using OpenMega.Hardware;

namespace OpenMega.App.Services;

/// <summary>
/// Game discs in the Remix's drive: names them, plays them and saves them to this PC.
/// Emulators can't play straight from this drive, so a disc is copied once to a .bin/.cue
/// image (checked against redump's checksums where the disc is listed) and played from that.
/// "Play from Disc" keeps the last copy in the cache; "Save CD" keeps it in the library.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DiscService(GameLauncher launcher, ILibraryRepository library, string dataRoot, Func<long> profileId, DiscDatabase database)
{
    /// <summary>Systems whose discs can be copied and played now.</summary>
    private static readonly HashSet<string> Supported = ["ps1", "saturn"];

    public event Action? LibraryChanged;

    public Task<DiscEntry?> Lookup(DiscInfo disc, CancellationToken ct) =>
        disc.SystemId is { } sys ? database.FindAsync(sys, disc.ProductCode, ct) : Task.FromResult<DiscEntry?>(null);

    /// <summary>The name to show and save under: redump's ("Jade Cocoon - Story of the Tamamayu (USA)"), else the disc's own.</summary>
    public static string NameFor(DiscInfo disc, DiscEntry? entry) =>
        entry?.Name ?? disc.Title ?? disc.VolumeLabel ?? disc.ProductCode ?? "Disc";

    private string? _copiedThisTime;

    /// <summary>The disc came out: the next Play copies the disc in the drive again.</summary>
    public void DiscRemoved() => _copiedThisTime = null;

    public async Task<string?> PlayNow(DiscInfo disc, Action<string> progress, CancellationToken ct)
    {
        if (disc.SystemId == "dreamcast") return await PlayDreamcast(disc, ct);
        if (disc.SystemId == "saturn" && launcher.MissingSaturnBios() is { } bios) return bios; // before a 2-minute copy
        if (Unsupported(disc) is { } why) return why;
        try
        {
            var entry = await Lookup(disc, ct);
            var name = NameFor(disc, entry);
            var title = GameArt.FromFileTitle(name).Title;

            // Always from the disc in the drive, never the saved copy (the library plays that). The copy taken
            // from it is reused only while this disc stays in; a disc put in again is copied again.
            var cacheFolder = Path.Combine(dataRoot, "Cache", "Disc");
            // Same name as the saved copy, so RetroArch keeps one save file whether it plays from here or the library.
            var cached = Path.Combine(cacheFolder, $"{Safe(name)} ({Code(disc)}).cue");
            if (!File.Exists(cached) || _copiedThisTime is not { } done || !Same(done, cached))
            {
                _copiedThisTime = null;
                Directory.CreateDirectory(cacheFolder);
                foreach (var old in Directory.GetFiles(cacheFolder)) TryDelete(old);
                if (await CopyDisc(disc, Path.ChangeExtension(cached, ".bin"), entry, "Copying the disc", progress, ct) is { } error) return error;
                _copiedThisTime = cached;
            }
            return Play(cached, disc, title, null);
        }
        catch (OperationCanceledException) { return "Stopped."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return ex.Message; }
    }

    public async Task<string> SaveNow(DiscInfo disc, Action<string> progress, CancellationToken ct)
    {
        if (Unsupported(disc) is { } why) return why;
        try
        {
            var entry = await Lookup(disc, ct);
            var name = NameFor(disc, entry);
            var title = GameArt.FromFileTitle(name).Title;
            if (FindSaved(disc) is not null) return $"{title} is already saved on this PC.";

            var folder = SystemFolder(disc);
            Directory.CreateDirectory(folder);
            var bin = Path.Combine(folder, $"{Safe(name)} ({Code(disc)}).bin");

            // Played already? The checked copy in the cache moves into the library.
            var cached = Path.Combine(dataRoot, "Cache", "Disc", $"{Safe(name)} ({Code(disc)}).bin");
            if (File.Exists(cached) && File.Exists(Path.ChangeExtension(cached, ".cue")))
            {
                progress("Saving…");
                await Task.Run(() => File.Move(cached, bin, overwrite: true), ct);
                var cue = File.ReadAllText(Path.ChangeExtension(cached, ".cue")).Replace($"\"{Path.GetFileName(cached)}\"", $"\"{Path.GetFileName(bin)}\"");
                File.WriteAllText(Path.ChangeExtension(bin, ".cue"), cue);
                TryDelete(Path.ChangeExtension(cached, ".cue"));
            }
            else if (await CopyDisc(disc, bin, entry, "Saving", progress, ct) is { } error) return error;

            var cuePath = Path.ChangeExtension(bin, ".cue");
            if (!library.GetLibrary(profileId()).Any(e => Same(e.Game.FilePath, cuePath)))
                library.AddGame(new Game { Title = title, SystemId = disc.SystemId!, FilePath = cuePath });
            LibraryChanged?.Invoke();
            return $"Saved {title} to this PC. It's in your library under {KnownSystems.Get(disc.SystemId!).Name}.";
        }
        catch (OperationCanceledException) { return "Stopped."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return ex.Message; }
    }

    /// <summary>Copies the disc and checks the copy against redump's list. Returns an error, or null.</summary>
    private static async Task<string?> CopyDisc(DiscInfo disc, string binPath, DiscEntry? entry, string verb, Action<string> progress, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var lastShown = DateTime.MinValue;
        var (layout, trackCrcs, wholeCrc) = await Task.Run(() => DiscReader.Copy(disc.Drive, binPath, (done, total) =>
        {
            var now = DateTime.UtcNow;
            if (now - lastShown < TimeSpan.FromMilliseconds(500)) return;
            lastShown = now;
            var pct = 100 * done / Math.Max(1, total);
            var rate = done / Math.Max(1, (now - started).TotalSeconds);
            var left = done > 4_000_000 ? TimeSpan.FromSeconds((total - done) / rate) : (TimeSpan?)null;
            var eta = left is { } l ? $" · about {(l.TotalMinutes >= 1 ? $"{Math.Ceiling(l.TotalMinutes)} min" : $"{Math.Ceiling(l.TotalSeconds)} s")} left" : "";
            Dispatcher.UIThread.Post(() => progress($"{verb}… {pct}%{eta}"));
        }, ct), ct);

        if (entry is null) return null; // not in the list: nothing to check against
        // The game's data is the list's first track. Drives count the 2-second gap before a music track as
        // part of the data track; the list doesn't, so compare just the list's length of it.
        var first = entry.Tracks[0];
        var ok = layout.TotalBytes == first.Size && entry.Tracks.Count == 1
            ? wholeCrc == first.Crc
            : layout.TotalBytes >= first.Size && await Task.Run(() => PrefixCrc(binPath, first.Size), ct) == first.Crc;
        if (ok) return null;
        TryDelete(binPath);
        TryDelete(Path.ChangeExtension(binPath, ".cue"));
        return "The copy doesn't match this disc's known checksum. Clean the disc and try again.";
    }

    /// <summary>CRC-32 of the first <paramref name="length"/> bytes of a file.</summary>
    private static uint PrefixCrc(string path, long length)
    {
        using var f = File.OpenRead(path);
        var crc = Crc32.Start;
        var buffer = new byte[1 << 20];
        for (long left = length; left > 0;)
        {
            var n = f.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (n <= 0) break;
            crc = Crc32.Update(crc, buffer.AsSpan(0, n));
            left -= n;
        }
        return Crc32.Finish(crc);
    }

    private string? Play(string cue, DiscInfo disc, string title, long? gameId) =>
        launcher.Play(cue, disc.SystemId!, title, gameId, profileId());

    /// <summary>
    /// A PC drive can't read a Dreamcast disc's game area, so "play from disc" starts the copy of the
    /// same game in the library (matched by name), if there is one.
    /// </summary>
    private async Task<string?> PlayDreamcast(DiscInfo disc, CancellationToken ct)
    {
        var entry = await Lookup(disc, ct);
        var title = GameArt.FromFileTitle(NameFor(disc, entry)).Title;
        var copies = library.GetLibrary(profileId()).Where(e => e.Game.SystemId == "dreamcast" && !string.IsNullOrEmpty(e.Game.FilePath)).ToList();
        if (GameArt.Best(title, null, copies.Select(e => e.Game.Title)) is { } match && copies.First(e => e.Game.Title == match) is var copy)
            return launcher.Play(copy.Game.FilePath!, "dreamcast", copy.Game.Title, copy.Game.Id, profileId());
        return $"A PC drive can't read the game part of a Dreamcast disc. Add your copy of {title} to the library and this plays it.";
    }

    private static string? Unsupported(DiscInfo disc) => disc.SystemId switch
    {
        "dreamcast" => "A PC drive can't read the game part of a Dreamcast disc, so it can't be copied.",
        null => $"O-Mega can't tell which system this disc is for ({disc.SystemName}).",
        var s when !Supported.Contains(s) => $"{KnownSystems.Get(s).Name} discs can't be played yet. PlayStation and Saturn discs can.",
        _ => null,
    };

    private string SystemFolder(DiscInfo disc) => Path.Combine(dataRoot, "Disc Backups", KnownSystems.Get(disc.SystemId!).Name);

    private string? FindSaved(DiscInfo disc)
    {
        var folder = SystemFolder(disc);
        return Directory.Exists(folder) ? Directory.GetFiles(folder, $"*({Code(disc)}).cue", SearchOption.AllDirectories).FirstOrDefault() : null;
    }

    private static string Code(DiscInfo disc) => DiscDatabase.Normalize(disc.ProductCode ?? disc.VolumeLabel ?? "DISC");

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Safe(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}
