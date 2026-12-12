using System.Runtime.Versioning;
using System.Text;
using OpenMega.Hardware;
using Xunit;

namespace OpenMega.Tests;

/// <summary>Bytes taken from real Remix traffic (EM05 N64 module, one controller).</summary>
[SupportedOSPlatform("windows")]
public class RemixLinkTests
{
    private static byte[] Text(string s) => [0x00, (byte)s.Length, .. Encoding.ASCII.GetBytes(s)];

    [Fact]
    public void Boot_text_reports_module_and_cartridge()
    {
        using var link = new RemixLink();
        link.Feed([0x3E, .. Text("Initializing Hardware."), .. Text("N6455D1093"), .. Text("EM Type: N64"), .. Text("EM Ready.")]);
        Assert.Equal("N64", link.ModuleType);
        Assert.False(link.CartridgeInserted);
        link.Feed(Text("Game Inserted"));
        Assert.True(link.CartridgeInserted);
        Assert.Equal(("n64", "EM05"), RemixLink.DescribeModule(link.ModuleType));
    }

    [Fact]
    public void Info_reply_lists_controller_ports()
    {
        using var link = new RemixLink();
        link.Feed(0x19, 0x0D, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x05, 0x00, 0x00, 0x30);
        Assert.Equal([4], link.ConnectedPorts);
    }

    [Fact]
    public void Controller_reply_split_across_reads_is_decoded()
    {
        using var link = new RemixLink();
        link.Feed(0x19, 0x0D, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x05, 0x00, 0x00, 0x30);
        var states = new List<RemixPadState>();
        link.PadState += states.Add;

        link.Feed(0x19, 0x05, 0x04, 0x00, 0x00);  // D-down, cut off mid-reply…
        Assert.Empty(states);
        link.Feed(0x00, 0x30, 0x19, 0x05, 0x80, 0x10, 0xFC, 0xE4, 0x30); // …then A + R with the stick moved

        Assert.Equal(2, states.Count);
        Assert.True(states[0].DDown);
        Assert.Equal(4, states[0].Port);
        Assert.True(states[1].A);
        Assert.True(states[1].R);
        Assert.Equal(-4, states[1].StickX);
        Assert.Equal(-28, states[1].StickY);
    }

    [Fact]
    public void Readings_that_dont_match_the_known_ports_are_dropped()
    {
        using var link = new RemixLink();
        // Ports 1 and 2 have controllers…
        link.Feed(0x19, 0x0D, 0x05, 0x00, 0x00, 0x05, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x30);
        var states = new List<RemixPadState>();
        link.PadState += states.Add;

        // …port 1 is pulled out: one reading arrives before the next port check. Whose is it? Unknown.
        link.Feed(0x19, 0x05, 0x80, 0x00, 0x50, 0x50, 0x30);
        Assert.Empty(states);

        // The port check catches up: the reading is port 2's.
        link.Feed(0x19, 0x0D, 0xFF, 0xFF, 0xFF, 0x05, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x30);
        link.Feed(0x19, 0x05, 0x80, 0x00, 0x00, 0x00, 0x30);
        Assert.Equal(2, Assert.Single(states).Port);
    }
}
