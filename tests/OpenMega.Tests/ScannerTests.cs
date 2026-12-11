using OpenMega.Core.Library;
using Xunit;
using Xunit.Abstractions;

namespace OpenMega.Tests;

public sealed class ScannerTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Legend of Zelda, The (U) (PRG1) [!]", "The Legend of Zelda")]
    [InlineData("Contra (U)", "Contra")]
    [InlineData("Super Mario RPG - Legend of the Seven Stars (U) [!]", "Super Mario RPG - Legend of the Seven Stars")]
    [InlineData("Mortal Kombat 4", "Mortal Kombat 4")]
    [InlineData("Mario is Missing! (E) [!]", "Mario is Missing!")]
    public void Cleans_titles(string file, string expected) => Assert.Equal(expected, LibraryScanner.CleanTitle(file));

    [Theory]
    [InlineData("Contra (U) [b1]", true)]
    [InlineData("Contra (U) [h2C]", true)]
    [InlineData("Contra (U) [o1]", true)]
    [InlineData("Contra (U) [t1]", true)]
    [InlineData("Contra (U) [!]", false)]
    [InlineData("Contra (U) [a1]", false)]
    [InlineData("Contra (U)", false)]
    public void Flags_bad_dumps(string file, bool bad) => Assert.Equal(bad, LibraryScanner.IsBadDump(file));

    [Fact]
    public void Keeps_best_version_of_each_game()
    {
        var dir = Directory.CreateTempSubdirectory("om-scan-").FullName;
        try
        {
            foreach (var f in new[] { "Contra (U) [!].nes", "Contra (E).nes", "Contra (U) [b1].nes", "Metroid (U).nes", "readme.txt" })
                File.WriteAllText(Path.Combine(dir, f), "x");
            var r = LibraryScanner.Scan(dir);
            Assert.Equal(2, r.Games.Count);
            Assert.EndsWith("Contra (U) [!].nes", r.Games.Single(g => g.Title == "Contra").FilePath);
            Assert.Equal(1, r.BadDumpsSkipped);
            Assert.Equal(1, r.DuplicatesSkipped);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Manual: set OPENMEGA_SCAN_DIR to time a scan of a real collection.</summary>
    [Fact]
    public void Real_collection_scan()
    {
        var dir = Environment.GetEnvironmentVariable("OPENMEGA_SCAN_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = LibraryScanner.Scan(dir);
        output.WriteLine($"{sw.Elapsed.TotalSeconds:F1}s  files={r.FilesSeen} recognised={r.Recognised} kept={r.Games.Count} dups={r.DuplicatesSkipped} bad={r.BadDumpsSkipped} unreadableZips={r.UnreadableArchives}");
        foreach (var g in r.Games.GroupBy(g => g.SystemId)) output.WriteLine($"  {g.Key}: {g.Count()}");
        foreach (var g in r.Games.Take(15)) output.WriteLine($"  {g.SystemId} | {g.Title} | {Path.GetFileName(g.FilePath)}");
    }
}
