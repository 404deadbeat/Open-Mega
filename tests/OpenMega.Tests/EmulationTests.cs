using OpenMega.Core.Emulation;
using Xunit;

namespace OpenMega.Tests;

public class EmulationTests
{
    [Fact]
    public void Argument_template_fills_in_tokens()
    {
        var args = EmulatorLaunch.Expand("-L \"{emudir}\\cores\\x.dll\" \"{rom}\" --name {romname} --sys {system}",
            @"F:\Games\N64\1080 Snowboarding (NTEA).z64", @"F:\RetroArch\retroarch.exe", "n64");
        Assert.Equal("-L \"F:\\RetroArch\\cores\\x.dll\" \"F:\\Games\\N64\\1080 Snowboarding (NTEA).z64\" --name 1080 Snowboarding (NTEA) --sys n64", args);
    }

    [Theory]
    [InlineData(@"C:\Emu\duckstation-qt-x64-ReleaseLTCG.exe", "DuckStation", "-batch \"{rom}\"", "ps1")]
    [InlineData(@"C:\Emu\Project64.exe", "Project64", "\"{rom}\"", "n64")]
    [InlineData(@"C:\Emu\mGBA.exe", "mGBA", "\"{rom}\"", "gba")]
    public void Known_emulators_get_presets(string exe, string name, string args, string system)
    {
        var e = EmulatorPresets.For(exe);
        Assert.Equal(name, e.Name);
        Assert.Equal(args, e.Arguments);
        Assert.Contains(system, e.Systems);
    }

    [Fact]
    public void Unknown_emulator_gets_plain_rom_argument()
    {
        var e = EmulatorPresets.For(@"C:\Emu\SomethingNew.exe");
        Assert.Equal("SomethingNew", e.Name);
        Assert.Equal("\"{rom}\"", e.Arguments);
        Assert.Empty(e.Systems);
    }

    [Fact]
    public void RetroArch_entries_come_from_installed_cores()
    {
        var dir = Directory.CreateTempSubdirectory("om-ra-");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "cores"));
            File.WriteAllText(Path.Combine(dir.FullName, "cores", "mupen64plus_next_libretro.dll"), "");
            File.WriteAllText(Path.Combine(dir.FullName, "cores", "snes9x_libretro.dll"), "");
            File.WriteAllText(Path.Combine(dir.FullName, "cores", "unknown_libretro.dll"), "");
            var exe = Path.Combine(dir.FullName, "retroarch.exe");

            var list = RetroArch.EntriesFor(exe);
            Assert.Equal(2, list.Count);
            Assert.Equal(["n64"], list[0].Systems);
            Assert.Equal("-L \"cores\\mupen64plus_next_libretro.dll\" \"{rom}\"", list[0].Arguments);
            Assert.True(list[0].IsRetroArch);
            Assert.Equal(["snes"], list[1].Systems);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void N64_header_is_read()
    {
        var rom = new byte[0x1000];
        rom[0] = 0x80; rom[1] = 0x37; rom[2] = 0x12; rom[3] = 0x40;
        "1080 SNOWBOARDING   "u8.CopyTo(rom.AsSpan(0x20));
        "NTEA"u8.CopyTo(rom.AsSpan(0x3B));
        var info = N64Rom.TryParse(rom);
        Assert.NotNull(info);
        Assert.Equal("1080 SNOWBOARDING", info.Title);
        Assert.Equal("NTEA", info.GameCode);
        Assert.Null(N64Rom.TryParse(new byte[0x1000]));
    }

    [Fact]
    public void Open_bus_and_mirrors_mark_the_end_of_a_cartridge()
    {
        var start = new byte[4096];
        Random.Shared.NextBytes(start);
        const int offset = 16 << 20;

        var openBus = new byte[4096];
        for (var i = 0; i < openBus.Length; i += 2) { openBus[i] = (byte)((offset + i) >> 8); openBus[i + 1] = (byte)(offset + i); }
        Assert.True(N64Rom.IsPastEnd(openBus, start, offset));
        Assert.True(N64Rom.IsPastEnd(start, start, offset));

        var data = new byte[4096];
        Random.Shared.NextBytes(data);
        Assert.False(N64Rom.IsPastEnd(data, start, offset));
    }

    /// <summary>Set OPENMEGA_N64_ROM to a .z64 you own to check the checksum code against a real game.</summary>
    [Fact]
    public void Real_rom_checksum_matches_when_available()
    {
        if (Environment.GetEnvironmentVariable("OPENMEGA_N64_ROM") is not { Length: > 0 } path || !File.Exists(path)) return;
        var rom = File.ReadAllBytes(path);
        Assert.True(N64Rom.VerifyChecksum(rom));
        rom[0x2000] ^= 0xFF;
        Assert.False(N64Rom.VerifyChecksum(rom));
    }
}
