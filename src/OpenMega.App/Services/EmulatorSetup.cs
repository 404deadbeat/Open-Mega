using System.IO.Compression;
using OpenMega.Core.Emulation;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace OpenMega.App.Services;

/// <summary>
/// Sets up O-Mega's own RetroArch for people who don't have one: downloads RetroArch 1.22.2 and one or two
/// cores per system from libretro's official buildbot, into the data folder (Emulators\RetroArch), and
/// adds them on the Emulators screen. No admin rights, nothing installed system-wide.
/// </summary>
public sealed class EmulatorSetup(string dataRoot, EmulatorRegistry registry)
{
    /// <summary>Global setting: "never" once the user said don't ask again.</summary>
    public const string OfferKey = "emulators.setupOffer";

    public const string RetroArchUrl = "https://buildbot.libretro.com/stable/1.22.2/windows/x86_64/RetroArch.7z";
    private const string CoreUrl = "https://buildbot.libretro.com/nightly/windows/x86_64/latest/{0}_libretro.dll.zip";

    /// <summary>The cores fetched: the ones O-Mega is tuned for, one or two per system.</summary>
    public static readonly string[] CoreNames =
    [
        "mupen64plus_next", "snes9x", "mesen", "genesis_plus_gx", "picodrive", "mgba", "gambatte",
        "mednafen_pce_fast", "mednafen_psx_hw", "mednafen_saturn", "flycast", "fbneo", "stella",
    ];

    /// <summary>About how much is downloaded, for the question.</summary>
    public const string DownloadSize = "about 236 MB";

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
            // 1. RetroArch (skipped when it's already there, e.g. a second try).
            if (!File.Exists(RetroArchExe))
            {
                var archive = Path.Combine(temp, "RetroArch.7z");
                await Download(RetroArchUrl, archive, "RetroArch", progress, cancel);
                progress.Report("Unpacking RetroArch…");
                // Unpack beside the folder first, so a stopped or failed unpack never looks finished.
                var partial = Folder + ".partial";
                if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
                await Task.Run(() => Unpack7z(archive, partial, cancel), cancel);
                File.Delete(archive);
                progress.Report("Finishing…");
                await Task.Run(() => MoveInto(partial, Folder), cancel);
                if (!File.Exists(RetroArchExe)) return "RetroArch downloaded, but retroarch.exe wasn't in it.";
            }

            // 2. The cores.
            var cores = Path.Combine(Folder, "cores");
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

            // 3. Add them, like "Find RetroArch" does.
            var list = registry.Load();
            // A core already listed for another RetroArch now uses this one, so nothing is listed twice.
            foreach (var e in RetroArch.EntriesFor(RetroArchExe))
            {
                var same = list.Where(x => x.IsRetroArch && x.Arguments == e.Arguments).ToList();
                if (same.Count == 0) { list.Add(e); continue; }
                foreach (var x in same) { x.Program = RetroArchExe; x.WorkingFolder = ""; }
                list.RemoveAll(x => same.Skip(1).Contains(x));
            }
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
