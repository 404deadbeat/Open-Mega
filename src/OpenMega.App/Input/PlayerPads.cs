using OpenMega.Libretro;
using B = OpenMega.App.Input.GamepadInput.Buttons;

namespace OpenMega.App.Input;

/// <summary>Controllers → the buttons a game sees in O-Mega's own player (the libretro pad, laid out like a SNES pad).</summary>
public static class PlayerPads
{
    public static PadButtons[] From(IReadOnlyList<GamepadInput.GamePad> pads)
    {
        var result = new PadButtons[Math.Min(4, pads.Count)];
        for (var i = 0; i < result.Length; i++) result[i] = From(pads[i]);
        return result;
    }

    public static PadButtons From(GamepadInput.GamePad pad)
    {
        var b = pad.Buttons;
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
        return o;
    }
}
