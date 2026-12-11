using OpenMega.Core.Emulation;
using Xunit;

namespace OpenMega.Tests;

public class DisplayOptionsTests
{
    [Fact]
    public void Aspect_and_pixel_perfect_become_retroarch_settings()
    {
        var o = new DisplayOptions { Aspect = AspectMode.Original, PixelPerfect = true };
        var s = o.RetroArchSettings().ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Equal("true", s["video_aspect_ratio_auto"]);
        Assert.Equal("true", s["video_scale_integer"]);

        o = new DisplayOptions { Aspect = AspectMode.Widescreen };
        s = o.RetroArchSettings().ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Equal("1", s["aspect_ratio_index"]);
        Assert.Equal("false", s["video_scale_integer"]);

        // "Emulator's setting" leaves the aspect alone.
        Assert.DoesNotContain(new DisplayOptions().RetroArchSettings(), kv => kv.Key.StartsWith("aspect") || kv.Key == "video_aspect_ratio_auto");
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
