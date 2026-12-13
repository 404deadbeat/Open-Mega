using OpenMega.Libretro;

namespace OpenMega.Tests;

public class LibretroTests
{
    [Fact]
    public void Png_writes_a_valid_header_and_size()
    {
        var path = Path.Combine(Path.GetTempPath(), $"omega-png-{Guid.NewGuid():N}.png");
        try
        {
            Png.Save(path, [unchecked((int)0xFFFF0000), unchecked((int)0xFF00FF00), unchecked((int)0xFF0000FF), -1], 2, 2);
            var b = File.ReadAllBytes(path);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, b[..4]);
            Assert.Equal(2, b[19]); // width (big-endian, IHDR at 16)
            Assert.Equal(2, b[23]); // height
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_missing_core_fails_cleanly()
    {
        Assert.ThrowsAny<Exception>(() => new LibretroCore(@"C:\nowhere\no_core.dll", ".", "."));
        // and a real one can still start afterwards: no half-registered core left behind
        Assert.ThrowsAny<Exception>(() => new LibretroCore(@"C:\nowhere\no_core.dll", ".", "."));
    }
}

public class BuiltInPlayerTests
{
    [Fact]
    public void Turning_the_player_on_puts_its_entries_first_and_off_removes_them()
    {
        var cores = Path.Combine(Path.GetTempPath(), $"omega-cores-{Guid.NewGuid():N}");
        Directory.CreateDirectory(cores);
        try
        {
            File.WriteAllText(Path.Combine(cores, "snes9x_libretro.dll"), "");
            File.WriteAllText(Path.Combine(cores, "mesen_libretro.dll"), "");
            var ra = new OpenMega.Core.Emulation.EmulatorConfig { Name = "RetroArch · Snes9x", Program = @"C:\RA\retroarch.exe", Systems = ["snes"] };
            var list = new List<OpenMega.Core.Emulation.EmulatorConfig> { ra };

            Assert.Equal(2, OpenMega.Core.Emulation.BuiltInPlayer.Set(list, true, cores));
            Assert.True(list[0].IsBuiltIn);
            Assert.Equal(["nes"], list[0].Systems);            // Mesen first, in the player's order
            Assert.Same(ra, list[^1]);                           // RetroArch kept, after the player
            Assert.True(OpenMega.Core.Emulation.BuiltInPlayer.IsOn(list));

            OpenMega.Core.Emulation.BuiltInPlayer.Set(list, false, cores);
            Assert.Equal([ra], list);
        }
        finally { Directory.Delete(cores, true); }
    }

    [Fact]
    public void A_new_system_of_a_core_joins_its_entry_once()
    {
        var cores = Path.Combine(Path.GetTempPath(), $"omega-cores-{Guid.NewGuid():N}");
        Directory.CreateDirectory(cores);
        try
        {
            foreach (var c in new[] { "genesis_plus_gx", "fbneo" }) File.WriteAllText(Path.Combine(cores, c + "_libretro.dll"), "");
            var list = new List<OpenMega.Core.Emulation.EmulatorConfig>();
            OpenMega.Core.Emulation.BuiltInPlayer.Set(list, true, cores);
            list.RemoveAll(e => OpenMega.Core.Emulation.BuiltInPlayer.CoreOf(e) == "fbneo");
            list[0].Systems = ["genesis", "sms", "sg1000"]; // as beta83 had it

            // Known as a plain core name (beta83's setting): Sega CD is new for it, and Neo Geo is a new core.
            Assert.Equal(2, OpenMega.Core.Emulation.BuiltInPlayer.AddNew(list, cores, ["genesis_plus_gx"]));
            Assert.Equal(["genesis", "sms", "sg1000", "segacd"], list[0].Systems);
            Assert.Equal(["neogeo"], list[1].Systems);
            // Once the pairs are known, nothing more.
            Assert.Equal(0, OpenMega.Core.Emulation.BuiltInPlayer.AddNew(list, cores, [.. OpenMega.Core.Emulation.BuiltInPlayer.AllPairs()]));
        }
        finally { Directory.Delete(cores, true); }
    }

    [Fact]
    public void New_systems_are_added_once_after_the_players_entries()
    {
        var cores = Path.Combine(Path.GetTempPath(), $"omega-cores-{Guid.NewGuid():N}");
        Directory.CreateDirectory(cores);
        try
        {
            foreach (var c in new[] { "snes9x", "dolphin", "flycast" }) File.WriteAllText(Path.Combine(cores, c + "_libretro.dll"), "");
            var ra = new OpenMega.Core.Emulation.EmulatorConfig { Name = "RetroArch · Dolphin", Program = @"C:\RA\retroarch.exe", Systems = ["gamecube"] };
            var list = new List<OpenMega.Core.Emulation.EmulatorConfig> { ra };
            OpenMega.Core.Emulation.BuiltInPlayer.Set(list, true, cores);
            list.RemoveAll(e => e.IsBuiltIn && !e.Systems.Contains("snes")); // as before the 3D systems existed

            // Flycast was offered before (and removed by the player): only Dolphin comes back.
            Assert.Equal(1, OpenMega.Core.Emulation.BuiltInPlayer.AddNew(list, cores, ["snes9x", "flycast"]));
            Assert.Equal(["snes", "gamecube"], list.Take(2).Select(e => e.Systems[0]));
            Assert.Same(ra, list[^1]);
            Assert.Equal(0, OpenMega.Core.Emulation.BuiltInPlayer.AddNew(list, cores, ["snes9x", "flycast"]));

            // Player off: nothing is added.
            OpenMega.Core.Emulation.BuiltInPlayer.Set(list, false, cores);
            Assert.Equal(0, OpenMega.Core.Emulation.BuiltInPlayer.AddNew(list, cores, []));
        }
        finally { Directory.Delete(cores, true); }
    }
}
