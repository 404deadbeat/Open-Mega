using OpenMega.Core.Emulation;
using Xunit;

namespace OpenMega.Tests;

public class DisplayOptionsTests
{
    [Fact]
    public void RetroArch_fills_its_window_and_OMega_shapes_it()
    {
        var s = new DisplayOptions { PixelPerfect = true }.RetroArchSettings().ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Equal(DisplayOptions.FullAspectIndex.ToString(), s["aspect_ratio_index"]);
        Assert.Equal("false", s["video_scale_integer"]);

        // 4:3 in a 1920x1080 spot: 1440 wide, centred.
        Assert.Equal((240, 0, 1440, 1080), new DisplayOptions().Viewport(1920, 1080, "snes"));
        // Stretched fills it.
        Assert.Equal((0, 0, 1920, 1080), new DisplayOptions { Aspect = AspectMode.Widescreen }.Viewport(1920, 1080, "snes"));
        // Pixel-perfect SNES (224 lines): 4x = 896 tall.
        var (_, y, w, h) = new DisplayOptions { PixelPerfect = true }.Viewport(1920, 1080, "snes");
        Assert.Equal(896, h);
        Assert.Equal(1195, w);
        Assert.Equal(92, y);
        // Game Boy Advance is 3:2.
        Assert.Equal(1620, new DisplayOptions().Viewport(1920, 1080, "gba").W);
    }

    [Fact]
    public void Filter_presets_are_found_by_video_driver()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var exe = Path.Combine(dir, "retroarch.exe");
            Directory.CreateDirectory(Path.Combine(dir, "shaders", "shaders_glsl", "crt"));
            File.WriteAllText(Path.Combine(dir, "shaders", "shaders_glsl", "crt", "GritsScanlines.glslp"), "");
            var scan = DisplayOptions.Filters.Single(f => f.Id == "scanlines");
            Assert.EndsWith(Path.Combine("crt", "GritsScanlines.glslp"), DisplayOptions.PresetPath(exe, "gl", scan));
            Assert.Null(DisplayOptions.PresetPath(exe, "vulkan", scan)); // needs the .slangp version
            Assert.Null(DisplayOptions.PresetPath(exe, "gl", DisplayOptions.Filters.Single(f => f.Id == "lcd")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
