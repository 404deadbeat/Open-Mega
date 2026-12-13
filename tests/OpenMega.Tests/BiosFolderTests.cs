using OpenMega.App.Services;
using OpenMega.Core.Systems;
using Xunit;

namespace OpenMega.Tests;

public sealed class BiosFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "om-bios-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Drop(string system, string name, int size, byte fill = 1)
    {
        var path = Path.Combine(BiosFiles.FolderFor(_root, system)!, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Enumerable.Repeat(fill, size).ToArray());
        return path;
    }

    [Fact]
    public void Makes_a_named_folder_and_note_for_each_system()
    {
        BiosFiles.Sync(_root);
        foreach (var (_, folder) in BiosFiles.Systems)
            Assert.True(File.Exists(Path.Combine(_root, "BIOS", folder, "Put BIOS files here.txt")), folder);
        Assert.True(File.Exists(Path.Combine(_root, "BIOS", "README.txt")));
        Assert.Null(BiosFiles.FolderFor(_root, "snes"));
    }

    [Fact]
    public void Installs_dropped_files_under_the_names_the_emulators_expect()
    {
        BiosFiles.Sync(_root);
        Drop("ps1", "scph5501.bin", 512 * 1024);                 // by name
        Drop("gba", "my gba dump.rom", 16 * 1024);               // by size: the only 16 KB GBA BIOS
        Drop("segacd", "Sega CD (USA) v2.bin", 128 * 1024);      // same size as the others: by region word
        Drop("dreamcast", "boot.bin", 2048 * 1024);              // goes into its dc folder
        Drop("ps2", "SCPH-39001.bin", 4096);                      // any name, into pcsx2\bios
        Drop("3do", "mystery.bin", 1024 * 1024);                 // three the same size, no hint: left alone

        var note = BiosFiles.Sync(_root);
        var system = PlayerFiles.System(_root);
        Assert.True(File.Exists(Path.Combine(system, "scph5501.bin")));
        Assert.True(File.Exists(Path.Combine(system, "gba_bios.bin")));
        Assert.True(File.Exists(Path.Combine(system, "bios_CD_U.bin")));
        Assert.True(File.Exists(Path.Combine(system, "dc", "dc_boot.bin")));
        Assert.True(File.Exists(Path.Combine(system, "pcsx2", "bios", "SCPH-39001.bin")));
        Assert.Contains("mystery.bin", note);
        Assert.Null(GameLauncher.MissingBios("segacd", system));
        Assert.NotNull(GameLauncher.MissingBios("3do", system));
        Assert.DoesNotContain("installed", BiosFiles.Sync(_root)); // nothing new the second time
    }

    [Fact]
    public void Shows_bios_files_already_installed_in_the_bios_folder()
    {
        var system = PlayerFiles.System(_root);
        Directory.CreateDirectory(system);
        File.WriteAllBytes(Path.Combine(system, "mpr-17933.bin"), new byte[512 * 1024]);
        BiosFiles.Sync(_root);
        Assert.True(File.Exists(Path.Combine(BiosFiles.FolderFor(_root, "saturn")!, "mpr-17933.bin")));
    }

    [Fact]
    public void A_newly_dropped_bios_replaces_the_old_one_and_keeps_a_backup()
    {
        var system = PlayerFiles.System(_root);
        Directory.CreateDirectory(system);
        var old = Path.Combine(system, "gba_bios.bin");
        File.WriteAllBytes(old, Enumerable.Repeat((byte)7, 16 * 1024).ToArray());
        File.SetCreationTimeUtc(old, DateTime.UtcNow.AddDays(-30));
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));
        BiosFiles.Sync(_root);                                    // copies it into the BIOS folder
        var dropped = Drop("gba", "gba_bios.bin", 16 * 1024, fill: 9);   // the player replaces it there
        File.SetLastWriteTimeUtc(dropped, DateTime.UtcNow.AddYears(-10)); // an old dump, dropped in today
        BiosFiles.Sync(_root);
        Assert.Equal(9, File.ReadAllBytes(old)[0]);
        Assert.Equal(7, File.ReadAllBytes(old + ".before-omega")[0]);
    }

    [Fact]
    public void Matches_by_region_only_when_it_settles_it()
    {
        var bios = SystemInfo.BiosFor("ps1")!;
        var dir = Directory.CreateDirectory(Path.Combine(_root, "m")).FullName;
        string Make(string n) { var p = Path.Combine(dir, n); File.WriteAllBytes(p, new byte[512 * 1024]); return p; }
        Assert.Equal("scph5500.bin", BiosFiles.Match(bios, Make("PSX BIOS (Japan).bin"))?.File);
        Assert.Equal("scph5502.bin", BiosFiles.Match(bios, Make("psx_eu.bin"))?.File);
        Assert.Null(BiosFiles.Match(bios, Make("psx.bin")));
    }
}
