using OpenMega.App.Input;
using OpenMega.Libretro;

namespace OpenMega.Tests;

public class ControllerProfileTests
{
    private static readonly PadState Pad = new(PadButtons.A | PadButtons.Y | PadButtons.Start, 100, 200, 300, -400);

    [Fact]
    public void Standard_leaves_the_pad_alone() => Assert.Equal(Pad, ControllerProfiles.Apply(Pad, PadProfile.Standard));

    [Fact]
    public void By_letter_swaps_the_face_buttons()
    {
        var p = ControllerProfiles.Apply(Pad, PadProfile.ByLetter);
        Assert.Equal(PadButtons.B | PadButtons.X | PadButtons.Start, p.Buttons);
    }

    [Fact]
    public void Left_handed_swaps_the_sticks()
    {
        var p = ControllerProfiles.Apply(Pad, PadProfile.LeftHanded);
        Assert.Equal((300, -400, 100, 200), ((int)p.LeftX, (int)p.LeftY, (int)p.RightX, (int)p.RightY));
    }

    [Fact]
    public void Inverted_camera_flips_only_the_right_stick_up_and_down()
    {
        var p = ControllerProfiles.Apply(Pad, PadProfile.InvertedCamera);
        Assert.Equal((100, 200, 300, 400), ((int)p.LeftX, (int)p.LeftY, (int)p.RightX, (int)p.RightY));
        Assert.Equal(short.MaxValue, ControllerProfiles.Apply(Pad with { RightY = short.MinValue }, PadProfile.InvertedCamera).RightY);
    }

    [Fact]
    public void Remix_pads_have_no_by_letter_profile() =>
        Assert.DoesNotContain(PadProfile.ByLetter, ControllerProfiles.For(remix: true));
}
