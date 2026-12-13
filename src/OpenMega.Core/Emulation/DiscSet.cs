using System.Text.RegularExpressions;

namespace OpenMega.Core.Emulation;

/// <summary>One disc of a game on several discs.</summary>
public sealed record GameDisc(int Number, string Path);

/// <summary>
/// The other discs of a game on several discs, found by name: "Metal Gear Solid (USA) (Disc 1) (Rev 1).cue" goes with
/// "… (Disc 2) …" in the same folder, or in a folder beside it named the same way (one folder per disc).
/// </summary>
public static partial class DiscSet
{
    private static readonly string[] DiscFiles = [".cue", ".chd", ".gdi", ".iso", ".cdi", ".pbp", ".ccd", ".img", ".bin"];

    /// <summary>All the discs, in disc order (the given one among them); just the given one when it stands alone.</summary>
    public static List<GameDisc> For(string gamePath)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(gamePath);
        if (DiscNumber().Match(name) is not { Success: true } m) return [new GameDisc(1, gamePath)];
        var number = int.Parse(m.Groups[2].Value);
        var extension = System.IO.Path.GetExtension(gamePath);
        // The name with the disc number taken out: discs of the same game match on it.
        var key = Key(name);
        var folder = System.IO.Path.GetDirectoryName(gamePath)!;

        var candidates = new List<string>();
        try
        {
            candidates.AddRange(Directory.EnumerateFiles(folder, "*" + extension));
            // One folder per disc: look in the folders beside this one too, when they're named like a disc.
            if (System.IO.Path.GetDirectoryName(folder) is { } parent && DiscNumber().IsMatch(System.IO.Path.GetFileName(folder)))
                foreach (var sibling in Directory.EnumerateDirectories(parent))
                    if (sibling != folder && Key(System.IO.Path.GetFileName(sibling)) == Key(System.IO.Path.GetFileName(folder)))
                        candidates.AddRange(Directory.EnumerateFiles(sibling, "*" + extension));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        var discs = new Dictionary<int, string> { [number] = gamePath };
        foreach (var file in candidates)
        {
            var other = System.IO.Path.GetFileNameWithoutExtension(file);
            if (DiscNumber().Match(other) is not { Success: true } om || Key(other) != key) continue;
            discs.TryAdd(int.Parse(om.Groups[2].Value), file);
        }
        return discs.OrderBy(d => d.Key).Select(d => new GameDisc(d.Key, d.Value)).ToList();
    }

    /// <summary>Whether a file is a disc image (games on cartridges never come in several discs).</summary>
    public static bool IsDiscImage(string path) => DiscFiles.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    private static string Key(string name) => DiscNumber().Replace(name, "(Disc)").Trim().ToLowerInvariant();

    /// <summary>"(Disc 2)", "(Disk 2 of 3)", "(CD2)", "[Disc 2]".</summary>
    [GeneratedRegex(@"[\(\[]\s*(Disc|Disk|CD)\s*(\d+)(\s*of\s*\d+)?\s*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex DiscNumber();
}
