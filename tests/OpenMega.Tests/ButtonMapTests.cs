using OpenMega.App.Input;

namespace OpenMega.Tests;

public class ButtonMapTests
{
    private const int A = 0x1000, B = 0x2000, Guide = 0x0400;

    [Fact]
    public void No_map_leaves_the_buttons_alone() => Assert.Equal(A | Guide, ButtonMaps.Remap(A | Guide, ButtonMaps.Xbox, null));

    [Fact]
    public void A_mapped_button_acts_as_its_target_and_unlisted_buttons_pass_through()
    {
        var map = new Dictionary<int, int> { [A] = B, [B] = A };
        Assert.Equal(B | Guide, ButtonMaps.Remap(A | Guide, ButtonMaps.Xbox, map));
        Assert.Equal(A, ButtonMaps.Remap(B, ButtonMaps.Xbox, map));
    }

    [Fact]
    public void A_button_set_to_nothing_does_nothing() =>
        Assert.Equal(0, ButtonMaps.Remap(A, ButtonMaps.Xbox, new Dictionary<int, int> { [A] = 0 }));

    [Fact]
    public void Triggers_can_be_mapped_too()
    {
        var pad = new GamepadInput.GamePad(0, true, false, false);
        var bits = ButtonMaps.Remap(ButtonMaps.Bits(pad), ButtonMaps.Xbox, new Dictionary<int, int> { [ButtonMaps.LeftTrigger] = A });
        var after = ButtonMaps.Apply(pad, bits);
        Assert.False(after.LeftTrigger);
        Assert.Equal(A, after.Buttons);
    }

    [Fact]
    public void Maps_are_saved_and_read_back() =>
        Assert.Equal(new Dictionary<int, int> { [A] = B, [B] = 0 }, ButtonMaps.Load(ButtonMaps.Save(new Dictionary<int, int> { [A] = B, [B] = 0 })));
}
