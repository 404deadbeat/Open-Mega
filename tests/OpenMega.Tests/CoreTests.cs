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
