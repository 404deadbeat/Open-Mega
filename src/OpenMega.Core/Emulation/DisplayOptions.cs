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
    /// <summary>How sharp 3D games are drawn: 0 = the emulator's own setting, 1 = original, 2-4 = sharper.</summary>
    public int Resolution { get; set; }

    private static string Key(string systemId, string name) => $"display.{systemId}.{name}";

    public static DisplayOptions Load(ISettingsStore s, string systemId) => new()
    {
        Filter = s.Get(ISettingsStore.GlobalScope, Key(systemId, "filter")) ?? "",
        Aspect = Enum.TryParse<AspectMode>(s.Get(ISettingsStore.GlobalScope, Key(systemId, "aspect")), out var a) ? a : AspectMode.Emulator,
        PixelPerfect = s.Get(ISettingsStore.GlobalScope, Key(systemId, "integer")) == "true",
        Resolution = int.TryParse(s.Get(ISettingsStore.GlobalScope, Key(systemId, "resolution")), out var r) ? r : 0,
    };

    public void Save(ISettingsStore s, string systemId)
    {
        s.Set(ISettingsStore.GlobalScope, Key(systemId, "filter"), Filter);
        s.Set(ISettingsStore.GlobalScope, Key(systemId, "aspect"), Aspect.ToString());
        s.Set(ISettingsStore.GlobalScope, Key(systemId, "integer"), PixelPerfect ? "true" : "false");
        s.Set(ISettingsStore.GlobalScope, Key(systemId, "resolution"), Resolution.ToString());
    }

    /// <summary>
    /// RetroArch fills its whole window ("Full"); O-Mega shapes that window itself, so the screen
    /// shape and pixel-perfect size change live, without restarting the game.
    /// </summary>
    public IEnumerable<KeyValuePair<string, string>> RetroArchSettings()
    {
        yield return new("video_aspect_ratio_auto", "false");
        yield return new("aspect_ratio_index", FullAspectIndex.ToString());
        yield return new("video_scale_integer", "false");
    }

    /// <summary>RetroArch's "Full" aspect ratio (fill the window): the last entry, after Core Provided and Custom.</summary>
    public const int FullAspectIndex = 24;

    /// <summary>Each system's screen: its shape and how many lines tall its picture is.</summary>
    public static (double Aspect, int Lines) ScreenOf(string systemId) => systemId switch
    {
        "gb" or "gbc" or "gamegear" or "gg" => (10.0 / 9, 144),
        "gba" => (3.0 / 2, 160),
        "lynx" => (160.0 / 102, 102),
        "ngp" or "ngpc" => (20.0 / 19, 152),
        "sms" or "sg1000" => (4.0 / 3, 192),
        "snes" or "genesis" or "sega32x" or "segacd" or "tg16" or "tgcd" or "neogeo" or "saturn" => (4.0 / 3, 224),
        _ => (4.0 / 3, 240),
    };

    /// <summary>
    /// Where the game's picture goes in a host area of <paramref name="width"/>×<paramref name="height"/> pixels:
    /// the system's own shape (or stretched to fill), and whole-number sizes when pixel-perfect is on.
    /// <paramref name="turned"/>: the game is played with the handheld on its side (the shape turns with it).
    /// </summary>
    public (int X, int Y, int W, int H) Viewport(int width, int height, string systemId, bool turned = false)
    {
        if (width <= 0 || height <= 0) return (0, 0, Math.Max(width, 1), Math.Max(height, 1));
        var (aspect, lines) = ScreenOf(systemId);
        if (turned) (aspect, lines) = (1 / aspect, (int)Math.Round(lines * aspect));
        var stretch = Aspect == AspectMode.Widescreen;
        int w, h;
        if (PixelPerfect)
        {
            var scale = Math.Max(1, height / lines);
            while (scale > 1 && !stretch && Math.Round(scale * lines * aspect) > width) scale--;
            h = Math.Min(height, scale * lines);
            w = stretch ? width : (int)Math.Min(width, Math.Round(h * aspect));
        }
        else if (stretch) { w = width; h = height; }
        else
        {
            h = height;
            w = (int)Math.Round(h * aspect);
            if (w > width) { w = width; h = (int)Math.Round(w / aspect); }
        }
        return ((width - w) / 2, (height - h) / 2, w, h);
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

/// <summary>
/// Emulator ("core") options O-Mega sets for some systems: the drawing resolution, and N64's
/// shape (drawn 4:3; O-Mega stretches it if asked). They're read when a game starts.
/// </summary>
public static class CoreOptions
{
    /// <summary>(core file name part, RetroArch's folder/file name for its options) for systems with options.</summary>
    public static (string CoreDll, string OptionsName)? CoreFor(string systemId) => systemId switch
    {
        "n64" => ("mupen64plus_next", "Mupen64Plus-Next"),
        "ps1" => ("mednafen_psx_hw", "Beetle PSX HW"),
        "gamecube" => ("dolphin", "dolphin-emu"),
        _ => null,
    };

    /// <summary>Resolution steps offered for a system (index 1..n), or empty.</summary>
    public static string[] ResolutionNames(string systemId) => systemId switch
    {
        "n64" => ["Original (640×480)", "2× (1280×960)", "3× (1920×1440)", "4× (2880×2160)"],
        "ps1" => ["Original", "2×", "4×", "8×"],
        _ => [],
    };

    /// <summary>The options to write for a system with these display choices.</summary>
    public static Dictionary<string, string> For(string systemId, DisplayOptions d)
    {
        var o = new Dictionary<string, string>();
        switch (systemId)
        {
            case "n64":
                // The widescreen hack breaks some games (Conker crashes): draw 4:3, and let O-Mega stretch it.
                o["mupen64plus-aspect"] = "4:3";
                var level = d.Resolution > 0 ? d.Resolution : 3;
                o["mupen64plus-43screensize"] = level switch { 1 => "640x480", 2 => "1280x960", 4 => "2880x2160", _ => "1920x1440" };
                // Above the original resolution, logos and text drawn as 2D pictures come apart in strips
                // (1080°'s title: dotted lines through the logo). Draw them at the N64's own resolution, lined up.
                o["mupen64plus-EnableNativeResTexrects"] = "Optimized";
                o["mupen64plus-CorrectTexrectCoords"] = "Auto";
                break;
            case "gamecube":
                // Async UberShaders: new effects are drawn at once while their fast shader is built in the
                // background, instead of the game stopping to build it (the stutter of "Synchronous", 0).
                o["dolphin_shader_compilation_mode"] = "2";
                // Dolphin's own yellow on-screen messages ("Video Info: ...") cover the game as it starts.
                o["dolphin_osd_enabled"] = "disabled";
                break;
            case "ps1" when d.Resolution > 0:
                o["beetle_psx_hw_internal_resolution"] = d.Resolution switch { 1 => "1x(native)", 2 => "2x", 3 => "4x", _ => "8x" };
                break;
        }
        return o;
    }

    /// <summary>Sets <paramref name="values"/> in a RetroArch options file (keeping everything else; a backup is made once).</summary>
    public static void Write(string optFile, IReadOnlyDictionary<string, string> values)
    {
        if (values.Count == 0) return;
        Directory.CreateDirectory(Path.GetDirectoryName(optFile)!);
        var lines = File.Exists(optFile) ? File.ReadAllLines(optFile).ToList() : [];
        if (File.Exists(optFile) && !File.Exists(optFile + ".before-omega")) File.Copy(optFile, optFile + ".before-omega");
        var left = new Dictionary<string, string>(values);
        for (var i = 0; i < lines.Count; i++)
        {
            var key = lines[i].Split('=', 2)[0].Trim();
            if (left.Remove(key, out var v)) lines[i] = $"{key} = \"{v}\"";
        }
        lines.AddRange(left.Select(kv => $"{kv.Key} = \"{kv.Value}\""));
        File.WriteAllLines(optFile, lines);
    }
}
