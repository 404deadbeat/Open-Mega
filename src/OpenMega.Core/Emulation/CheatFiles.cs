using System.Text;
using System.Text.RegularExpressions;
using OpenMega.Core.Artwork;

namespace OpenMega.Core.Emulation;

/// <summary>One cheat from a RetroArch .cht file.</summary>
public sealed record Cheat(int Index, string Description, string Code);

/// <summary>
/// RetroArch cheat lists (.cht): finding the one for a game in the cheat database
/// (cheats\&lt;system&gt;\&lt;game&gt;.cht), reading it, and writing the file RetroArch loads by itself
/// when the game starts (cheats\&lt;core name&gt;\&lt;game file name&gt;.cht) with the chosen cheats on.
/// </summary>
public static partial class CheatFiles
{
    /// <summary>First line of files O-Mega writes, so it knows they're its own.</summary>
    public const string Marker = "# Written by O-Mega: the cheats chosen before starting the game.";

    /// <summary>The cheat list for a game in RetroArch's cheat database, or null.</summary>
    public static string? Find(string cheatsRoot, string systemId, string title, string? region)
    {
        if (!GameArt.Repositories.TryGetValue(systemId, out var repo)) return null;
        var folder = Path.Combine(cheatsRoot, repo.Replace('_', ' '));
        if (!Directory.Exists(folder)) return null;
        var names = Directory.EnumerateFiles(folder, "*.cht").Select(Path.GetFileNameWithoutExtension).OfType<string>().ToList();
        return GameArt.Best(title, region, names) is { } best ? Path.Combine(folder, best + ".cht") : null;
    }

    /// <summary>The cheats in a .cht file (only ones with a code).</summary>
    public static List<Cheat> Read(string path)
    {
        var values = Values(File.ReadAllLines(path));
        var count = int.TryParse(values.GetValueOrDefault("cheats"), out var n) ? n : 0;
        var list = new List<Cheat>();
        for (var i = 0; i < count; i++)
        {
            var code = values.GetValueOrDefault($"cheat{i}_code") ?? "";
            if (code.Length == 0) continue;
            list.Add(new Cheat(i, values.GetValueOrDefault($"cheat{i}_desc") is { Length: > 0 } d ? d : $"Cheat {i + 1}", code));
        }
        return list;
    }

    /// <summary>
    /// Writes <paramref name="target"/> as a copy of <paramref name="source"/> with only the chosen cheats on,
    /// or (none chosen) takes O-Mega's file away. A file O-Mega didn't write is backed up first, and put back after.
    /// </summary>
    public static void Apply(string source, string target, IReadOnlyCollection<int> chosen)
    {
        var backup = target + ".before-omega";
        var ours = File.Exists(target) && File.ReadLines(target).FirstOrDefault() == Marker;
        if (chosen.Count == 0)
        {
            if (ours)
            {
                File.Delete(target);
                if (File.Exists(backup)) File.Move(backup, target);
            }
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (File.Exists(target) && !ours && !File.Exists(backup)) File.Copy(target, backup);

        var sb = new StringBuilder(Marker + "\n");
        var seen = new HashSet<int>();
        foreach (var line in File.ReadAllLines(source))
        {
            var m = EnableLine().Match(line);
            if (m.Success) seen.Add(int.Parse(m.Groups[1].Value));
            sb.Append(m.Success
                ? $"cheat{m.Groups[1].Value}_enable = \"{(chosen.Contains(int.Parse(m.Groups[1].Value)) ? "true" : "false")}\""
                : line).Append('\n');
        }
        foreach (var i in chosen.Where(i => !seen.Contains(i))) sb.Append($"cheat{i}_enable = \"true\"\n");
        File.WriteAllText(target, sb.ToString());
    }

    /// <summary>The core's name RetroArch uses for its folders ("Mupen64Plus-Next"), from info\&lt;core&gt;.info.</summary>
    public static string? CoreName(string retroArchDir, string coreDll)
    {
        var info = Path.Combine(retroArchDir, "info", Path.GetFileNameWithoutExtension(coreDll) + ".info");
        if (!File.Exists(info)) return null;
        return Values(File.ReadAllLines(info)).GetValueOrDefault("corename");
    }

    private static Dictionary<string, string> Values(IEnumerable<string> lines)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            d[line[..eq].Trim()] = line[(eq + 1)..].Trim().Trim('"');
        }
        return d;
    }

    [GeneratedRegex(@"^\s*cheat(\d+)_enable\s*=")]
    private static partial Regex EnableLine();
}
