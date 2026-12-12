using OpenMega.Core.Emulation;
using Xunit;

namespace OpenMega.Tests;

public class CheatFilesTests
{
    [Fact]
    public void Chosen_cheats_are_switched_on_and_a_users_own_file_is_kept()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var source = Path.Combine(dir, "Game (USA).cht");
            File.WriteAllText(source, "cheats = 3\n\ncheat0_desc = \"Infinite Health\"\ncheat0_code = \"8011A5FF 0050\"\ncheat0_enable = false\n\n" +
                                      "cheat1_desc = \"Moon Jump\"\ncheat1_code = \"D01C84B5 0020;8111A5A0 4300\"\ncheat1_enable = false\n\n" +
                                      "cheat2_desc = \"Empty\"\ncheat2_code = \"\"\n");
            var cheats = CheatFiles.Read(source);
            Assert.Equal(["Infinite Health", "Moon Jump"], cheats.Select(c => c.Description));

            var target = Path.Combine(dir, "Core", "game.cht");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, "the user's own");
            CheatFiles.Apply(source, target, [1]);
            var text = File.ReadAllText(target);
            Assert.StartsWith(CheatFiles.Marker, text);
            Assert.Contains("cheat0_enable = \"false\"", text);
            Assert.Contains("cheat1_enable = \"true\"", text);
            Assert.Equal("the user's own", File.ReadAllText(target + ".before-omega"));

            // None chosen: O-Mega's file goes, the user's own comes back.
            CheatFiles.Apply("", target, []);
            Assert.Equal("the user's own", File.ReadAllText(target));
            Assert.False(File.Exists(target + ".before-omega"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
