using OpenMega.Core.Emulation;
using OpenMega.Hardware;

namespace OpenMega.Tests;

public class RetroArchRemoteTests
{
    [Fact]
    public void Sends_at_most_one_message_per_frame_with_buttons_first()
    {
        double now = 1000;
        var sent = new List<(double At, int Device, int Id, ushort State)>();
        using var remote = new RetroArchRemote(1, () => now, (_, device, _, id, state) => sent.Add((now, device, id, state)));

        // B + Right pressed and the stick moved, all in one reading.
        remote.Update(0, (1 << RetroArchRemote.B) | (1 << RetroArchRemote.Right), [5000, 0, 0, 0]);
        Assert.Single(sent);
        Assert.Equal((1, RetroArchRemote.B, (ushort)1), (sent[0].Device, sent[0].Id, sent[0].State));

        // Readings keep coming every 3 ms: nothing more until a frame has passed.
        for (var t = 0; t < 5; t++) { now += 3; remote.Update(0, (1 << RetroArchRemote.B) | (1 << RetroArchRemote.Right), [5000, 0, 0, 0]); }
        Assert.Single(sent);

        now = 1000 + RetroArchRemote.MinGapMs; remote.Pump();
        Assert.Equal((1, RetroArchRemote.Right, (ushort)1), (sent[1].Device, sent[1].Id, sent[1].State));
        now += RetroArchRemote.MinGapMs; remote.Pump();
        Assert.Equal(5, sent[2].Device); // then the stick
        Assert.Equal(3, sent.Count);
    }

    [Fact]
    public void Buttons_are_let_go_when_readings_stop()
    {
        double now = 1000;
        var sent = new List<(int Id, ushort State)>();
        using var remote = new RetroArchRemote(1, () => now, (_, _, _, id, state) => sent.Add((id, state)));
        remote.Update(0, (ushort)((1 << RetroArchRemote.Left) | (1 << RetroArchRemote.Right)), [0, 0, 0, 0]);
        // The pad is unplugged: no more readings. The timer keeps pumping.
        for (var t = 0; t < 200; t++) { now += 5; remote.Pump(); }
        Assert.Contains((RetroArchRemote.Left, (ushort)0), sent);
        Assert.Contains((RetroArchRemote.Right, (ushort)0), sent);
        var last = sent.Count;
        for (var t = 0; t < 200; t++) { now += 5; remote.Pump(); }
        Assert.All(sent.Skip(last), s => Assert.Equal((ushort)0, s.State)); // never held again
    }

    [Fact]
    public void A_held_button_is_sent_again_every_frame()
    {
        double now = 1000;
        var sent = new List<(double At, int Id, ushort State)>();
        using var remote = new RetroArchRemote(1, () => now, (_, _, _, id, state) => sent.Add((now, id, state)));
        // Right held for one second, readings every 3 ms.
        for (var t = 0; t < 334; t++) { remote.Update(0, 1 << RetroArchRemote.Right, [0, 0, 0, 0]); now += 3; }
        Assert.InRange(sent.Count, 59, 61);                       // one a frame: never a gap, never a queue
        Assert.All(sent, s => Assert.Equal((RetroArchRemote.Right, (ushort)1), (s.Id, s.State)));
        Assert.All(sent.Zip(sent.Skip(1)), pair => Assert.InRange(pair.Second.At - pair.First.At, 14, 19));
    }

    [Fact]
    public void Refreshes_one_message_at_a_time_when_nothing_changes()
    {
        double now = 1000;
        var sent = 0;
        using var remote = new RetroArchRemote(1, () => now, (_, _, _, _, _) => sent++);
        for (var t = 0; t < 1000; t++) { now += 3; remote.Pump(); } // 3 seconds, nothing pressed
        Assert.InRange(sent, 10, 13); // about 4 a second, never a burst
    }
}

public class PolymegaButtonTests
{
    [Fact]
    public void Start_and_up_in_one_reading_is_the_polymega_button()
    {
        using var link = new RemixLink();
        Assert.Equal(SnesButtons.Polymega, link.PolymegaButton(0, SnesButtons.Start | SnesButtons.Up));
        Assert.Equal(SnesButtons.Polymega, link.PolymegaButton(0, SnesButtons.Start | SnesButtons.Up)); // still held
        Assert.Equal(SnesButtons.None, link.PolymegaButton(0, SnesButtons.None));
        // Held Right, then the Polymega button: Right stays.
        link.PolymegaButton(0, SnesButtons.Right);
        Assert.Equal(SnesButtons.Right | SnesButtons.Polymega, link.PolymegaButton(0, SnesButtons.Right | SnesButtons.Start | SnesButtons.Up));
    }

    [Fact]
    public void Start_then_up_pressed_by_hand_stays_start_and_up()
    {
        using var link = new RemixLink();
        Assert.Equal(SnesButtons.Start, link.PolymegaButton(1, SnesButtons.Start));
        Assert.Equal(SnesButtons.Start | SnesButtons.Up, link.PolymegaButton(1, SnesButtons.Start | SnesButtons.Up));
    }
}
