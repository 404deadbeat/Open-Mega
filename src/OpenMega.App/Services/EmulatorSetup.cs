using System.IO.Compression;
using OpenMega.Core.Emulation;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace OpenMega.App.Services;

/// <summary>
/// Sets up the emulators for people who have none: downloads the cores O-Mega's own player runs from libretro's
/// official buildbot into the data folder (Emulators\Cores) and turns the player on. RetroArch isn't needed (it can
/// still be added: "Use my own RetroArch"). No admin rights, nothing installed system-wide.
/// </summary>
public sealed class EmulatorSetup(string dataRoot, EmulatorRegistry registry)
{
    /// <summary>Global setting: "never" once the user said don't ask again.</summary>
    public const string OfferKey = "emulators.setupOffer";

    public const string RetroArchUrl = "https://buildbot.libretro.com/stable/1.22.2/windows/x86_64/RetroArch.7z";
    private const string CoreUrl = "https://buildbot.libretro.com/nightly/windows/x86_64/latest/{0}_libretro.dll.zip";

    /// <summary>
    /// The cores fetched: the player's, one per system. Not Dolphin or PCSX2: they need data files the plain
    /// download doesn't have (set those up with RetroArch, and O-Mega copies them in).
    /// </summary>
    public static readonly string[] CoreNames = BuiltInPlayer.Cores.Select(c => c.Core).Where(c => c is not ("dolphin" or "pcsx2")).ToArray();

    /// <summary>About how much is downloaded, for the question.</summary>
    public const string DownloadSize = "about 43 MB";

    public string Folder => Path.Combine(dataRoot, "Emulators", "RetroArch");
    public string RetroArchExe => Path.Combine(Folder, "retroarch.exe");

    /// <summary>No emulator set up at all (a fresh install).</summary>
    public bool NothingSetUp() => registry.Load().Count == 0;

    /// <summary>
    /// Downloads and unpacks everything, then adds the cores as emulators. Progress goes to
    /// <paramref name="progress"/> as text. Null when done, otherwise what went wrong.
    /// </summary>
    public async Task<string?> Run(IProgress<string> progress, CancellationToken cancel)
    {
        var temp = Path.Combine(Path.GetTempPath(), "omega-setup-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            // The cores.
            var cores = PlayerFiles.Cores(dataRoot);
            Directory.CreateDirectory(PlayerFiles.System(dataRoot));
            Directory.CreateDirectory(cores);
            var failed = new List<string>();
            for (var i = 0; i < CoreNames.Length; i++)
            {
                var core = CoreNames[i];
                var dll = Path.Combine(cores, core + "_libretro.dll");
                if (File.Exists(dll)) continue;
                try
                {
                    var zip = Path.Combine(temp, core + ".zip");
                    await Download(string.Format(CoreUrl, core), zip, $"Emulator cores ({i + 1} of {CoreNames.Length})", progress, cancel);
                    await Task.Run(() =>
                    {
                        using var z = ZipFile.OpenRead(zip);
                        var entry = z.Entries.FirstOrDefault(e => e.Name.Equals(core + "_libretro.dll", StringComparison.OrdinalIgnoreCase))
                                    ?? throw new InvalidDataException("no core in the download");
                        entry.ExtractToFile(dll, overwrite: true);
                    }, cancel);
                    File.Delete(zip);
                }
                catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException) { failed.Add(core); }
            }

            // O-Mega's player runs them (its entries go first).
            var list = registry.Load();
            BuiltInPlayer.Set(list, true, cores);
            registry.Save(list);

            return failed.Count == 0 ? null
                : $"Set up, but {failed.Count} core{(failed.Count == 1 ? "" : "s")} didn't download ({string.Join(", ", failed)}). Try again from Settings → Emulators.";
        }
        catch (OperationCanceledException) { return "Stopped. Start it again any time from Settings → Emulators."; }
        catch (HttpRequestException e) { return $"The download didn't work ({e.Message}). Check the internet connection and try again."; }
        catch (IOException e) { return $"Couldn't save the files: {e.Message}"; }
        catch (Exception e) when (e is InvalidFormatException or ArchiveException) { return $"The RetroArch download was damaged ({e.Message}). Try again."; }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task Download(string url, string file, string what, IProgress<string> progress, CancellationToken cancel)
    {
        using var response = await OpenMega.Core.Artwork.GameArt.Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        await using var source = await response.Content.ReadAsStreamAsync(cancel);
        await using var target = File.Create(file);
        var buffer = new byte[1 << 16];
        long done = 0, shown = -1;
        int read;
        while ((read = await source.ReadAsync(buffer, cancel)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancel);
            done += read;
            var mb = done / (1 << 20);
            if (mb == shown) continue;
            shown = mb;
            progress.Report(total is > 0
                ? $"Downloading {what}… {mb} of {total.Value / (1 << 20)} MB"
                : $"Downloading {what}… {mb} MB");
        }
    }

    /// <summary>Moves everything from <paramref name="from"/> into <paramref name="to"/> (which may already hold a cores folder).</summary>
    private static void MoveInto(string from, string to)
    {
        if (!Directory.Exists(to)) { Directory.Move(from, to); return; }
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(file, target, overwrite: true);
        }
        Directory.Delete(from, recursive: true);
    }

    private static void Unpack7z(string archive, string folder, CancellationToken cancel)
    {
        Directory.CreateDirectory(folder);
        using var sevenZip = SevenZipArchive.OpenArchive(archive, new ReaderOptions());
        using var reader = sevenZip.ExtractAllEntries();
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        while (reader.MoveToNextEntry())
        {
            cancel.ThrowIfCancellationRequested();
            if (reader.Entry.IsDirectory || reader.Entry.Key is not { } key) continue;
            // RetroArch.7z holds everything under "RetroArch-Win64\": drop that folder.
            var parts = key.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1 && parts[0].StartsWith("RetroArch", StringComparison.OrdinalIgnoreCase)) parts = parts[1..];
            var target = Path.GetFullPath(Path.Combine(folder, Path.Combine(parts)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // never outside the folder
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = File.Create(target);
            reader.WriteEntryTo(output);
        }
    }
}
