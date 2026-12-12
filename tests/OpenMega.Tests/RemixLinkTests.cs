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
    public void N64_readings_belong_to_the_port_that_was_asked()
    {
        // From remix-n64-pads-20261212-110331.pcap: 17 0C reads port 1, 17 0F port 4.
        Assert.Equal(new byte[] { 0x17, 0x0C }, RemixLink.PollCommandFor(1));
        Assert.Equal(new byte[] { 0x17, 0x0F }, RemixLink.PollCommandFor(4));
        using var link = new RemixLink();
        // A controller in port 1 only (the case that didn't work: 17 0F read empty port 4).
        link.Feed(0x19, 0x0D, 0x05, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x70);
        var states = new List<RemixPadState>();
        link.PadState += states.Add;
        link.AskedPort(1);
        link.Feed(0x19, 0x05, 0x80, 0x00, 0x00, 0x00, 0x70);   // A
        Assert.Equal(1, Assert.Single(states).Port);
        Assert.Equal(0x80, states[0].Buttons1);
    }

    [Fact]
    public void N64_reading_for_a_port_without_a_controller_is_dropped()
    {
        using var link = new RemixLink();
        link.Feed(0x19, 0x0D, 0x05, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x70);
        var states = new List<RemixPadState>();
        link.PadState += states.Add;
        link.AskedPort(4);
        link.Feed(0x19, 0x05, 0xFF, 0xFF, 0xFF, 0xFF, 0x70);   // empty port 4: what beta67 saw
        Assert.Empty(states);
    }

    [Fact]
    public void Snes_pad_replies_follow_the_recording()
    {
        // From remix-snes-pads-20261212-094212.pcap: the answers to 11 while each button was pressed in turn.
        Assert.Equal(SnesButtons.None, RemixLink.SnesPressed(0xFF, 0xFF));
        Assert.Equal(SnesButtons.Up, RemixLink.SnesPressed(0xFF, 0xF7));
        Assert.Equal(SnesButtons.Down, RemixLink.SnesPressed(0xFF, 0xFB));
        Assert.Equal(SnesButtons.Left, RemixLink.SnesPressed(0xFF, 0xFD));
        Assert.Equal(SnesButtons.Right, RemixLink.SnesPressed(0xFF, 0xFE));
        Assert.Equal(SnesButtons.Start, RemixLink.SnesPressed(0xFF, 0xEF));
        Assert.Equal(SnesButtons.Select, RemixLink.SnesPressed(0xFF, 0xDF));
        Assert.Equal(SnesButtons.Y, RemixLink.SnesPressed(0xFF, 0xBF));
        Assert.Equal(SnesButtons.B, RemixLink.SnesPressed(0xFF, 0x7F));
        Assert.Equal(SnesButtons.A, RemixLink.SnesPressed(0x7F, 0xFF));
        Assert.Equal(SnesButtons.X, RemixLink.SnesPressed(0xBF, 0xFF));
        Assert.Equal(SnesButtons.L, RemixLink.SnesPressed(0xDF, 0xFF));
        Assert.Equal(SnesButtons.R, RemixLink.SnesPressed(0xEF, 0xFF));
        Assert.Equal(SnesButtons.L | SnesButtons.R, RemixLink.SnesPressed(0xCF, 0xFF));
    }

    [Fact]
    public void Garbled_unplug_reading_is_not_a_real_press()
    {
        // Logged on beta61 as the pad was pulled out: Select+Down+Left+Right+A+X+L+R.
        var b = RemixLink.SnesPressed(0x0F, 0b1101_1000);
        Assert.Equal(SnesButtons.Select | SnesButtons.Down | SnesButtons.Left | SnesButtons.Right | SnesButtons.A | SnesButtons.X | SnesButtons.L | SnesButtons.R, b);
        Assert.True(RemixLink.Impossible(b));
        Assert.False(RemixLink.Impossible(SnesButtons.Down | SnesButtons.Left | SnesButtons.A));
    }

    [Fact]
    public void Snes_reply_gives_port_one_and_skips_the_empty_port()
    {
        using var link = new RemixLink();
        var states = new List<RemixPadState>();
        link.PadState += states.Add;
        link.Feed(0xAB, 0x21, 0xFF, 0xFF);        // cut off mid-reply…
        Assert.Empty(states);
        link.Feed(0x00, 0x00, 0xAB, 0x21, 0x7F, 0xFE, 0x00, 0x00); // …then A + Right
        Assert.Equal([1], link.ConnectedPorts);
        Assert.Equal(2, states.Count);
        Assert.True(states.All(s => s.IsSnes && s.Port == 1));
        Assert.Equal(SnesButtons.None, states[0].Snes);
        Assert.Equal(SnesButtons.A | SnesButtons.Right, states[1].Snes);
        Assert.Null(link.ModuleType); // the 00 00 of the empty port isn't read as text
    }
}
