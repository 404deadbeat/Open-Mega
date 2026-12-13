using System.Diagnostics;
using System.Text.Json;
using OpenMega.Core.Services;

namespace OpenMega.Core.Emulation;

/// <summary>
/// An emulator the user added: any program that can be started with a game file.
/// <see cref="Arguments"/> is a template; see <see cref="EmulatorLaunch.Expand"/> for the {tokens}.
/// </summary>
public sealed class EmulatorConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Program { get; set; } = "";
    public string Arguments { get; set; } = "\"{rom}\"";
    /// <summary>Folder to start in. Empty = the program's own folder.</summary>
    public string WorkingFolder { get; set; } = "";
    public List<string> Systems { get; set; } = [];

    /// <summary>True for RetroArch: OpenMega can forward Remix controllers to it.</summary>
    public bool IsRetroArch => Path.GetFileName(Program).Equals("retroarch.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>True for O-Mega's own player: Program is a libretro core (…_libretro.dll) that O-Mega runs itself.</summary>
    public bool IsBuiltIn => Program.EndsWith("_libretro.dll", StringComparison.OrdinalIgnoreCase);

    public EmulatorConfig Clone() => new()
    {
        Id = Id, Name = Name, Program = Program, Arguments = Arguments, WorkingFolder = WorkingFolder, Systems = [.. Systems],
    };
}

/// <summary>The user's emulators, stored in settings. The first one that handles a system is used for it.</summary>
public sealed class EmulatorRegistry(ISettingsStore settings)
{
    public const string SettingsKey = "emulators";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public List<EmulatorConfig> Load()
    {
        var raw = settings.Get(ISettingsStore.GlobalScope, SettingsKey);
        if (string.IsNullOrWhiteSpace(raw)) return [];
        try { return JsonSerializer.Deserialize<List<EmulatorConfig>>(raw, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    public void Save(IEnumerable<EmulatorConfig> list) =>
        settings.Set(ISettingsStore.GlobalScope, SettingsKey, JsonSerializer.Serialize(list.ToList(), Json));

    public EmulatorConfig? For(string systemId) =>
        Load().FirstOrDefault(e => e.Systems.Contains(systemId, StringComparer.OrdinalIgnoreCase) && File.Exists(e.Program));
}

/// <summary>Builds and starts an emulator process.</summary>
public static class EmulatorLaunch
{
    /// <summary>
    /// Fills in the argument template:
    /// {rom} full game path · {romdir} its folder · {romname} file name without extension ·
    /// {emudir} the emulator's folder · {system} OpenMega system id.
    /// </summary>
    public static string Expand(string template, string romPath, string programPath, string systemId) => template
        .Replace("{rom}", romPath)
        .Replace("{romdir}", Path.GetDirectoryName(romPath) ?? "")
        .Replace("{romname}", Path.GetFileNameWithoutExtension(romPath))
        .Replace("{emudir}", Path.GetDirectoryName(programPath) ?? "")
        .Replace("{system}", systemId);

    public static ProcessStartInfo StartInfo(EmulatorConfig emu, string romPath, string systemId, string? extraArguments = null)
    {
        var args = Expand(emu.Arguments, romPath, emu.Program, systemId);
        if (!string.IsNullOrWhiteSpace(extraArguments)) args = extraArguments + " " + args;
        return new ProcessStartInfo(emu.Program, args)
        {
            UseShellExecute = false,
            WorkingDirectory = string.IsNullOrWhiteSpace(emu.WorkingFolder) ? Path.GetDirectoryName(emu.Program)! : emu.WorkingFolder,
        };
    }
}

/// <summary>Ready-made settings for well-known emulators, picked by program name.</summary>
public static class EmulatorPresets
{
    private sealed record Preset(string Exe, string Name, string Arguments, string[] Systems);

    private static readonly Preset[] Known =
    [
        new("duckstation", "DuckStation", "-batch \"{rom}\"", ["ps1"]),
        new("pcsx2", "PCSX2", "-batch -- \"{rom}\"", ["ps2"]),
        new("dolphin", "Dolphin", "-b -e \"{rom}\"", ["gamecube"]),
        new("project64", "Project64", "\"{rom}\"", ["n64"]),
        new("simple64", "simple64", "\"{rom}\"", ["n64"]),
        new("ares", "ares", "\"{rom}\"", ["nes", "snes", "n64", "gb", "gbc", "gba", "genesis", "segacd", "sega32x", "sms", "sg1000", "tg16", "tgcd", "neogeo"]),
        new("mesen", "Mesen", "\"{rom}\"", ["nes", "snes", "gb", "gbc", "tg16"]),
        new("snes9x", "Snes9x", "\"{rom}\"", ["snes"]),
        new("bsnes", "bsnes", "\"{rom}\"", ["snes"]),
        new("mgba", "mGBA", "\"{rom}\"", ["gb", "gbc", "gba"]),
        new("mednafen", "Mednafen", "\"{rom}\"", ["nes", "snes", "gb", "gbc", "gba", "genesis", "saturn", "tg16", "tgcd", "ps1"]),
        new("kega", "Kega Fusion", "\"{rom}\"", ["genesis", "segacd", "sega32x", "sms", "sg1000"]),
        new("ppsspp", "PPSSPP", "\"{rom}\"", []),
        new("stella", "Stella", "\"{rom}\"", ["atari2600"]),
        new("flycast", "Flycast", "\"{rom}\"", ["dreamcast"]),
        new("redream", "Redream", "\"{rom}\"", ["dreamcast"]),
        new("xemu", "xemu", "-dvd_path \"{rom}\"", ["xbox"]),
    ];

    /// <summary>A new emulator entry for <paramref name="program"/>, with known arguments when we recognise it.</summary>
    public static EmulatorConfig For(string program)
    {
        var exe = Path.GetFileNameWithoutExtension(program).ToLowerInvariant();
        var p = Known.FirstOrDefault(k => exe.Contains(k.Exe));
        return new EmulatorConfig
        {
            Name = p?.Name ?? Path.GetFileNameWithoutExtension(program),
            Program = program,
            Arguments = p?.Arguments ?? "\"{rom}\"",
            Systems = [.. p?.Systems ?? []],
        };
    }
}
