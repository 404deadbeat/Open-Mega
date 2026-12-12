using OpenMega.Core.Models;
using OpenMega.Data;
using OpenMega.Hardware;
using Xunit;

namespace OpenMega.Tests;

public sealed class DiscIdentifierTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("om-disc-").FullName;

    [Theory]
    [InlineData("BOOT = cdrom:\\SLUS_012.34;1\r\nTCB = 4\r\n", "ps1", "SLUS-01234")]
    [InlineData("BOOT=cdrom:SCES_000.01;1", "ps1", "SCES-00001")]
    [InlineData("BOOT2 = cdrom0:\\SLUS_200.62;1", null, "SLUS-20062")]
    public void Reads_PlayStation_product_code(string cnf, string? system, string code)
    {
        File.WriteAllText(Path.Combine(_dir, "SYSTEM.CNF"), cnf);
        var info = DiscIdentifier.Identify(_dir + Path.DirectorySeparatorChar);
        Assert.Equal(system, info.SystemId);
        Assert.Equal(code, info.ProductCode);
    }

    [Fact]
    public void Recognises_NeoGeo_CD()
    {
        File.WriteAllText(Path.Combine(_dir, "IPL.TXT"), "PROG.PRG,0,0");
        Assert.Equal("Neo Geo CD", DiscIdentifier.Identify(_dir + Path.DirectorySeparatorChar).SystemName);
    }

    [Fact]
    public void Unknown_disc_is_reported_not_thrown()
    {
        Assert.Equal("Unknown disc", DiscIdentifier.Identify(_dir + Path.DirectorySeparatorChar).SystemName);
    }

    public void Dispose() => Directory.Delete(_dir, true);
}

public sealed class DatabaseTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("om-db-").FullName;

    [Fact]
    public void Favorites_and_play_history_are_per_profile()
    {
        var db = new OpenMegaDatabase(Path.Combine(_dir, "t.db"));
        var lib = new SqliteLibraryRepository(db);
        var profiles = new SqliteProfileRepository(db);
        var a = profiles.Create("Alice", "#22D3C5");
        var b = profiles.Create("Bob", "#7C5CFF");
        var id = lib.AddGame(new Game { Title = "Test", SystemId = "snes" });

        lib.SetFavorite(a.Id, id, true);
        lib.RecordPlay(a.Id, id, TimeSpan.FromMinutes(5));

        var forA = lib.GetLibrary(a.Id).Single();
        var forB = lib.GetLibrary(b.Id).Single();
        Assert.True(forA.Stats.IsFavorite);
        Assert.Equal(1, forA.Stats.PlayCount);
        Assert.False(forB.Stats.IsFavorite);
        Assert.Null(forB.Stats.LastPlayed);
    }

    [Fact]
    public void Removed_subfolder_is_skipped_by_rescans_until_brought_back()
    {
        var db = new OpenMegaDatabase(Path.Combine(_dir, "f.db"));
        var lib = new SqliteLibraryRepository(db);
        Game G(string t, string path) => new() { Title = t, SystemId = "nes", FilePath = path };
        var scan = new[] { G("A", @"F:\Games\a.nes"), G("B", @"F:\Games\Junk\b.nes"), G("C", @"F:\Games\Junk\Deep\c.nes") };
        lib.AddLibraryFolder(@"F:\Games");
        Assert.Equal(3, lib.AddGames(scan));

        Assert.Equal(2, lib.RemoveFolder(@"F:\Games\Junk"));
        Assert.Equal(["A"], lib.GetLibrary(0).Select(e => e.Game.Title));
        Assert.Equal([@"F:\Games\Junk"], lib.GetExcludedFolders());
        Assert.Equal(0, lib.AddGames(scan)); // rescan: Junk stays out

        lib.RestoreFolder(@"F:\Games\Junk");
        Assert.Equal(2, lib.AddGames(scan));

        // Removing the game folder itself: all its games go, and it's no longer scanned.
        Assert.Equal(3, lib.RemoveFolder(@"F:\Games"));
        Assert.Empty(lib.GetLibraryFolders());
        Assert.Empty(lib.GetExcludedFolders());
    }

    [Fact]
    public void Settings_round_trip_and_reopen()
    {
        var file = Path.Combine(_dir, "s.db");
        new SqliteSettingsStore(new OpenMegaDatabase(file)).Set("global", "video.fullscreen", "true");
        Assert.Equal("true", new SqliteSettingsStore(new OpenMegaDatabase(file)).Get("global", "video.fullscreen"));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }
}
