using OpenMega.Core.Emulation;

namespace OpenMega.Tests;

public class DiscSetTests
{
    [Fact]
    public void Discs_in_the_same_folder_are_found_in_order()
    {
        var dir = Folder();
        try
        {
            var one = Touch(dir, "Final Fantasy VII (USA) (Disc 1).cue");
            var two = Touch(dir, "Final Fantasy VII (USA) (Disc 2).cue");
            var three = Touch(dir, "Final Fantasy VII (USA) (Disc 3).cue");
            Touch(dir, "Final Fantasy VIII (USA) (Disc 1).cue");   // another game
            Touch(dir, "Final Fantasy VII (USA) (Disc 2).bin");    // a track, not a disc
            var discs = DiscSet.For(two);
            Assert.Equal([1, 2, 3], discs.Select(d => d.Number));
            Assert.Equal([one, two, three], discs.Select(d => d.Path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void One_folder_per_disc_is_found_too()
    {
        var dir = Folder();
        try
        {
            var one = Touch(Directory.CreateDirectory(Path.Combine(dir, "Metal Gear Solid (USA) (Disc 1) (Rev 1)")).FullName, "Metal Gear Solid (USA) (Disc 1) (Rev 1).cue");
            var two = Touch(Directory.CreateDirectory(Path.Combine(dir, "Metal Gear Solid (USA) (Disc 2) (Rev 1)")).FullName, "Metal Gear Solid (USA) (Disc 2) (Rev 1).cue");
            Assert.Equal([one, two], DiscSet.For(one).Select(d => d.Path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_game_on_one_disc_is_just_itself()
    {
        Assert.Single(DiscSet.For(@"C:\none\Tomba! (USA).cue"));
        Assert.Equal(2, DiscSet.For(@"C:\none\Game (Disk 2 of 3).cue")[0].Number);
        Assert.True(DiscSet.IsDiscImage("x.CHD"));
        Assert.False(DiscSet.IsDiscImage("x.sfc"));
    }

    private static string Folder()
    {
        var d = Path.Combine(Path.GetTempPath(), $"omega-discs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(d);
        return d;
    }

    private static string Touch(string dir, string name)
    {
        var p = Path.Combine(dir, name);
        File.WriteAllText(p, "");
        return p;
    }
}
