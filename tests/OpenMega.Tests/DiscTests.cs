using OpenMega.Core.Artwork;
using OpenMega.Hardware;

namespace OpenMega.Tests;

public class DiscTests
{
    private const string Dat = """
        clrmamepro (
        	name "Sony - PlayStation"
        )

        game (
        	name "Jade Cocoon - Story of the Tamamayu (USA)"
        	region "USA"
        	serial "SLUS-00854"
        	rom ( name "Jade Cocoon - Story of the Tamamayu (USA).bin" size 656913600 crc F5701480 md5 BA04169C79F16BA75887E2EAD699D977 serial "SLUS-00854" )
        )
        game (
        	name "Some Game (Europe) (En,Fr)"
        	region "Europe"
        	serial "SLES-01234, SLES-11234"
        	rom ( name "Some Game (Europe) (En,Fr) (Track 1).bin" size 100 crc 0000000A )
        	rom ( name "Some Game (Europe) (En,Fr) (Track 2).bin" size 50 crc 0000000B )
        	rom ( name "Some Game (Europe) (En,Fr).cue" size 10 crc 0000000C )
        )
        """;

    [Fact]
    public void Product_codes_name_the_disc()
    {
        var map = DiscDatabase.Parse(Dat.Replace("\r\n", "\n"));
        var jc = map[DiscDatabase.Normalize("SLUS_008.54")];
        Assert.Equal("Jade Cocoon - Story of the Tamamayu (USA)", jc.Name);
        Assert.Equal(0xF5701480u, jc.Tracks.Single().Crc);
        Assert.Equal(656913600, jc.TotalSize);

        var both = map["SLES-11234"];
        Assert.Same(map["SLES-01234"], both);
        Assert.Equal(150, both.TotalSize); // the .cue isn't part of the image
    }

    [Fact]
    public void Cue_lists_every_track_in_one_bin()
    {
        var layout = new DiscLayout([new DiscTrack(1, true, 0), new DiscTrack(2, false, 4500 + 75 * 60)], 9000 + 75 * 60);
        var cue = DiscReader.Cue("Game (SLUS-00001).bin", layout);
        Assert.Equal(
            "FILE \"Game (SLUS-00001).bin\" BINARY\r\n" +
            "  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n" +
            "  TRACK 02 AUDIO\r\n    INDEX 01 02:00:00\r\n", cue);
    }

    [Fact]
    public void Crc32_matches_the_standard_check_value()
    {
        var crc = Crc32.Finish(Crc32.Update(Crc32.Start, "123456789"u8));
        Assert.Equal(0xCBF43926u, crc);
    }
}
