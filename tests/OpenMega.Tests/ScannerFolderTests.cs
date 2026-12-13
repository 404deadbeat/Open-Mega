using OpenMega.Core.Library;

namespace OpenMega.Tests;

public class ScannerFolderTests
{
    [Fact]
    public void Disc_images_take_their_system_from_the_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"omega-scan-{Guid.NewGuid():N}");
        try
        {
            string Make(string rel, int size = 64)
            {
                var p = Path.Combine(root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllBytes(p, new byte[size]);
                return p;
            }
            Make(@"PS2\Grand Theft Auto (USA).iso");
            Make(@"Sega Saturn\Shining Force III (USA)\Shining Force III (USA).cue");
            Make(@"Sega Saturn\Shining Force III (USA)\Shining Force III (USA) (Track 1).bin"); // a track, not a game
            Make(@"3DO\Alone in the Dark (USA).chd");
            Make(@"Dreamcast Games\PSO\PSO.gdi");
            Make(@"Xbox 360 files\nanddump.iso");   // not the original Xbox
            Make(@"Downloads\windows.iso");         // a PC disc
            var found = LibraryScanner.Scan(root).Games.ToDictionary(g => Path.GetFileName(g.FilePath!), g => g.SystemId);
            Assert.Equal("ps2", found["Grand Theft Auto (USA).iso"]);
            Assert.Equal("saturn", found["Shining Force III (USA).cue"]);
            Assert.Equal("3do", found["Alone in the Dark (USA).chd"]);
            Assert.Equal("dreamcast", found["PSO.gdi"]);
            Assert.Equal(4, found.Count);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Folder_names_match_whole_words()
    {
        Assert.Equal("ps2", LibraryScanner.SystemFromFolders(@"F:\Games\PlayStation 2\x.iso", @"F:\Games"));
        Assert.Equal("ps1", LibraryScanner.SystemFromFolders(@"F:\Disc Backups\PlayStation\x.cue", @"F:\"));
        Assert.Equal("gamecube", LibraryScanner.SystemFromFolders(@"F:\All Retro Games\Gcube Games\x.iso", @"F:\All Retro Games"));
        Assert.Null(LibraryScanner.SystemFromFolders(@"F:\Saturnalia\x.cue", @"F:\"));
    }
}
