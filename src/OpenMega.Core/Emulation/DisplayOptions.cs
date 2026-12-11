using OpenMega.Core.Services;

namespace OpenMega.Core.Emulation;

/// <summary>A video filter: a RetroArch shader preset, by name without the .glslp/.slangp extension.</summary>
public sealed record VideoFilter(string Id, string Name, string Description, string Preset);

public enum AspectMode { Emulator, Original, Widescreen }

/// <summary>Display choices for one system, saved in OpenMega's settings.</summary>
public sealed class DisplayOptions
{
    public static readonly IReadOnlyList<VideoFilter> Filters =
    [
        new("none", "Original", "Sharp pixels, nothing added", "nearest"),
        new("smooth", "Smooth", "Softened pixels", "bilinear"),
        new("crisp", "Crisp", "Sharp, even pixels at any size", "interpolation/sharp-bilinear-simple"),
        new("hd", "HD smoothing", "Rounds off jagged edges", "xbrz/xbrz-freescale"),
        new("scanlines", "Scanlines", "Dark lines like an RGB monitor", "crt/GritsScanlines"),
        new("crt", "CRT TV", "Curved glow of a tube TV", "crt/crt-easymode"),
        new("composite", "Composite", "Soft colour bleed of a composite cable", "ntsc/ntsc-adaptive"),
        new("lcd", "Handheld LCD", "Pixel grid of a handheld screen", "handheld/lcd3x"),
    ];

    public string Filter { get; set; } = "";
    public AspectMode Aspect { get; set; } = AspectMode.Emulator;
    public bool PixelPerfect { get; set; }

    private static string Key(string systemId, string name) => $"display.{systemId}.{name}";

    public static DisplayOptions Load(ISettingsStore s, string systemId) => new()
    {
        Filter = s.Get(ISettingsStore.GlobalScope, Key(systemId, "filter")) ?? "",
        Aspect = Enum.TryParse<AspectMode>(s.Get(ISettingsStore.GlobalScope, Key(systemId, "aspect")), out var a) ? a : AspectMode.Emulator,
        PixelPerfect = s.Get(ISettingsStore.GlobalScope, Key(systemId, "integer")) == "true",
    };

    public void Save(ISettingsStore s, string systemId)
    {
        s.Set(ISettingsStore.GlobalScope, Key(systemId, "filter"), Filter);
        s.Set(ISettingsStore.GlobalScope, Key(systemId, "aspect"), Aspect.ToString());
        s.Set(ISettingsStore.GlobalScope, Key(systemId, "integer"), PixelPerfect ? "true" : "false");
    }

    /// <summary>RetroArch settings for the aspect ratio and scaling (they take effect when a game starts).</summary>
    public IEnumerable<KeyValuePair<string, string>> RetroArchSettings()
    {
        switch (Aspect)
        {
            case AspectMode.Original:
                yield return new("video_aspect_ratio_auto", "true");
                break;
            case AspectMode.Widescreen:
                yield return new("video_aspect_ratio_auto", "false");
                yield return new("aspect_ratio_index", "1"); // 16:9
                break;
        }
        yield return new("video_scale_integer", PixelPerfect ? "true" : "false");
    }

    /// <summary>Full path of a filter's preset in this RetroArch, or null if it isn't installed.</summary>
    public static string? PresetPath(string retroarchExe, string videoDriver, VideoFilter filter)
    {
        var slang = videoDriver is "vulkan" or "d3d11" or "d3d12" or "glcore" or "metal";
        var dir = Path.Combine(Path.GetDirectoryName(retroarchExe)!, "shaders", slang ? "shaders_slang" : "shaders_glsl");
        var path = Path.Combine(dir, filter.Preset.Replace('/', Path.DirectorySeparatorChar) + (slang ? ".slangp" : ".glslp"));
        if (File.Exists(path)) return path;
        if (filter.Id == "none" && slang && File.Exists(Path.Combine(dir, "stock.slangp"))) return Path.Combine(dir, "stock.slangp");
        return null;
    }
}
