using OpenMega.Libretro;
using B = OpenMega.App.Input.GamepadInput.Buttons;

namespace OpenMega.App.Input;

/// <summary>Controllers → what a game sees in O-Mega's own player (the libretro pad, laid out like a SNES pad, and sticks).</summary>
public static class PlayerPads
{
    /// <param name="stickAsDpad">The left stick also works the d-pad (systems whose games mostly use the d-pad).</param>
    public static PadState[] From(IReadOnlyList<GamepadInput.GamePad> pads, bool stickAsDpad = true)
    {
        var result = new PadState[Math.Min(4, pads.Count)];
        for (var i = 0; i < result.Length; i++) result[i] = From(pads[i], stickAsDpad);
        return result;
    }

    public static PadState From(GamepadInput.GamePad pad, bool stickAsDpad = true)
    {
        var b = (ushort)(pad.Buttons | (stickAsDpad ? pad.StickDpad : 0));
        var o = PadButtons.None;
        void Map(ushort bit, PadButtons to) { if ((b & bit) != 0) o |= to; }
        Map(B.Up, PadButtons.Up);
        Map(B.Down, PadButtons.Down);
        Map(B.Left, PadButtons.Left);
        Map(B.Right, PadButtons.Right);
        Map(B.Start, PadButtons.Start);
        Map(B.View, PadButtons.Select);
        Map(B.LB, PadButtons.L);
        Map(B.RB, PadButtons.R);
        if (pad.ByName)
        {
            // Remix pads: a SNES pad's A is the game's A.
            Map(B.A, PadButtons.A);
            Map(B.B, PadButtons.B);
            Map(B.X, PadButtons.X);
            Map(B.Y, PadButtons.Y);
        }
        else
        {
            // Xbox-style pads by position, as RetroArch does: bottom = B, right = A, left = Y, top = X.
            Map(B.A, PadButtons.B);
            Map(B.B, PadButtons.A);
            Map(B.X, PadButtons.Y);
            Map(B.Y, PadButtons.X);
            Map(0x0040, PadButtons.L3); // left stick click
            Map(0x0080, PadButtons.R3); // right stick click
        }
        if (pad.LeftTrigger) o |= PadButtons.L2;
        if (pad.RightTrigger) o |= PadButtons.R2;
        // libretro counts up as negative; XInput as positive.
        return new PadState(o, Axis(pad.LeftX), Axis(Flip(pad.LeftY)), Axis(pad.RightX), Axis(Flip(pad.RightY)), pad.Slot);
    }

    private static short Flip(short v) => v == short.MinValue ? short.MaxValue : (short)-v;

    /// <summary>A small dead zone, so a resting stick doesn't drift the game.</summary>
    private static short Axis(short v) => Math.Abs((int)v) < 4000 ? (short)0 : v;
}
