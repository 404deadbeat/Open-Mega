using OpenMega.Core.Systems;
using Xunit;

namespace OpenMega.Tests;

public class SystemInfoTests
{
    [Fact]
    public void EverySystemHasADescription()
    {
        foreach (var s in KnownSystems.All) Assert.False(string.IsNullOrWhiteSpace(SystemInfo.Description(s.Id)), s.Id);
    }

    [Fact]
    public void BiosOnlyWhereNeeded()
    {
        Assert.Null(SystemInfo.BiosFor("snes"));
        Assert.Null(SystemInfo.BiosFor("n64"));
        Assert.True(SystemInfo.BiosFor("ps1")!.Required);
        Assert.Contains(SystemInfo.BiosFor("ps1")!.Files, f => f.File == "scph5501.bin");
        Assert.False(SystemInfo.BiosFor("dreamcast")!.Required);
    }

    [Fact]
    public void SizeCheck()
    {
        var ps1 = SystemInfo.BiosFor("ps1")!.Files[0];
        Assert.Null(SystemInfo.CheckSize(ps1, 512 * 1024));
        Assert.NotNull(SystemInfo.CheckSize(ps1, 1000));
        Assert.Null(SystemInfo.CheckSize(SystemInfo.BiosFor("neogeo")!.Files[0], 12345)); // any size
    }
}
