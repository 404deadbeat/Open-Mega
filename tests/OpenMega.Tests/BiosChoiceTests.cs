using OpenMega.Core.Systems;
using Xunit;

namespace OpenMega.Tests;

public class BiosChoiceTests
{
    [Fact]
    public void Japanese_Saturn_BIOS_sets_the_Japan_region()
    {
        var o = BiosChoice.OptionFor("saturn", "sega_101.bin")!.Value;
        Assert.Equal(("mednafen_saturn", "Beetle Saturn", "beetle_saturn_region", "Japan"), o);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("auto")]
    [InlineData("missing.bin")]
    public void No_choice_is_automatic(string? file)
    {
        Assert.Equal("Auto Detect", BiosChoice.OptionFor("saturn", file)!.Value.Value);
        Assert.Equal("auto", BiosChoice.OptionFor("ps1", file)!.Value.Value);
        Assert.Equal("auto", BiosChoice.OptionFor("segacd", file)!.Value.Value);
    }

    [Fact]
    public void Each_region_BIOS_maps_to_its_region()
    {
        Assert.Equal("ntsc-j", BiosChoice.OptionFor("ps1", "scph5500.bin")!.Value.Value);
        Assert.Equal("pal", BiosChoice.OptionFor("ps1", "scph5502.bin")!.Value.Value);
        Assert.Equal("ntsc-u", BiosChoice.OptionFor("segacd", "bios_CD_U.bin")!.Value.Value);
        Assert.Equal("North America", BiosChoice.OptionFor("saturn", "mpr-17933.bin")!.Value.Value);
    }

    [Fact]
    public void Systems_with_one_BIOS_have_no_choice()
    {
        Assert.Null(BiosChoice.OptionFor("gba", "gba_bios.bin"));
        Assert.False(BiosChoice.CanChoose("saturn", "saturn_bios.bin")); // YabaSanshiro's file: no region setting
    }
}

public class GameCubeOptionsTests
{
    [Fact]
    public void GameCube_builds_shaders_in_the_background()
    {
        Assert.Equal(("dolphin", "dolphin-emu"), OpenMega.Core.Emulation.CoreOptions.CoreFor("gamecube"));
        var o = OpenMega.Core.Emulation.CoreOptions.For("gamecube", new OpenMega.Core.Emulation.DisplayOptions());
        Assert.Equal("2", o["dolphin_shader_compilation_mode"]);
        Assert.Equal("disabled", o["dolphin_osd_enabled"]);
    }
}
