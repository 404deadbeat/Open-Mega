using System.Runtime.InteropServices;

namespace OpenMega.Libretro;

// The libretro API (libretro.h), as plain structs. C's bool is one byte.

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroSystemInfo
{
    public byte* LibraryName;
    public byte* LibraryVersion;
    public byte* ValidExtensions;
    public byte NeedFullpath;
    public byte BlockExtract;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroGameInfo
{
    public byte* Path;
    public void* Data;
    public nuint Size;
    public byte* Meta;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RetroGameGeometry
{
    public uint BaseWidth, BaseHeight, MaxWidth, MaxHeight;
    public float AspectRatio;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RetroSystemTiming
{
    public double Fps, SampleRate;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RetroSystemAvInfo
{
    public RetroGameGeometry Geometry;
    public RetroSystemTiming Timing;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroVariable
{
    public byte* Key;
    public byte* Value;
}

/// <summary>Environment commands O-Mega answers (the rest are refused, which every core must cope with).</summary>
internal static class Env
{
    public const uint Experimental = 0x10000;
    public const uint SetRotation = 1, GetOverscan = 2, GetCanDupe = 3, SetMessage = 6, Shutdown = 7,
        SetPerformanceLevel = 8, GetSystemDirectory = 9, SetPixelFormat = 10, SetInputDescriptors = 11,
        SetHwRender = 14, GetVariable = 15, SetVariables = 16, GetVariableUpdate = 17, SetSupportNoGame = 18,
        GetLogInterface = 27, GetCoreAssetsDirectory = 30, GetSaveDirectory = 31, SetSystemAvInfo = 32,
        SetSubsystemInfo = 34, SetControllerInfo = 35, SetMemoryMaps = 36, SetGeometry = 37, GetUsername = 38,
        GetLanguage = 39, SetSupportAchievements = 42, GetAudioVideoEnable = 47, GetFastForwarding = 49,
        GetInputBitmasks = 51, GetCoreOptionsVersion = 52, SetContentInfoOverride = 65,
        SetCoreOptions = 53, SetCoreOptionsIntl = 54, SetCoreOptionsDisplay = 55,
        SetHwSharedContext = 44, GetPreferredHwRender = 56,
        SetDiskControlInterface = 13, GetDiskControlInterfaceVersion = 57, SetDiskControlExtInterface = 58,
        GetRumbleInterface = 23;
}

public enum PixelFormat { Rgb1555 = 0, Xrgb8888 = 1, Rgb565 = 2 }

/// <summary>Buttons of the libretro joypad (RETRO_DEVICE_ID_JOYPAD_*), as bits.</summary>
[Flags]
public enum PadButtons : ushort
{
    None = 0,
    B = 1 << 0, Y = 1 << 1, Select = 1 << 2, Start = 1 << 3,
    Up = 1 << 4, Down = 1 << 5, Left = 1 << 6, Right = 1 << 7,
    A = 1 << 8, X = 1 << 9, L = 1 << 10, R = 1 << 11,
    L2 = 1 << 12, R2 = 1 << 13, L3 = 1 << 14, R3 = 1 << 15,
}

/// <summary>retro_core_option_definition (core options version 1): key, texts, up to 128 choices, default.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroCoreOptionDefinition
{
    public byte* Key;
    public byte* Desc;
    public byte* Info;
    public fixed ulong Values[128 * 2]; // { value, label } pointer pairs
    public byte* DefaultValue;
}

/// <summary>retro_hw_render_callback: what kind of graphics a core wants, and the frontend's answers.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroHwRenderCallback
{
    public int ContextType;                 // RETRO_HW_CONTEXT_*: 1 OpenGL, 3 OpenGL core, 6 Vulkan…
    public nint ContextReset;               // core: (void) after the context is made
    public nint GetCurrentFramebuffer;      // frontend: uintptr_t (void)
    public nint GetProcAddress;             // frontend: void* (const char*)
    public byte Depth, Stencil, BottomLeftOrigin;
    public uint VersionMajor, VersionMinor;
    public byte CacheContext;
    public nint ContextDestroy;             // core: (void) before the context goes
    public byte DebugContext;
}

/// <summary>One controller as a game sees it: buttons, and the sticks (libretro range; up and left are negative).</summary>
/// <param name="RumbleSlot">Which PC controller (XInput user index) shakes for this player; -1 when it can't.</param>
public readonly record struct PadState(PadButtons Buttons, short LeftX = 0, short LeftY = 0, short RightX = 0, short RightY = 0, int RumbleSlot = -1);

/// <summary>
/// retro_disk_control_callback (and the start of the _ext version, which adds three more after these):
/// how a core lets the frontend open the tray, change discs and add disc images.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroDiskControl
{
    public delegate* unmanaged[Cdecl]<byte, byte> SetEjectState;
    public delegate* unmanaged[Cdecl]<byte> GetEjectState;
    public delegate* unmanaged[Cdecl]<uint> GetImageIndex;
    public delegate* unmanaged[Cdecl]<uint, byte> SetImageIndex;
    public delegate* unmanaged[Cdecl]<uint> GetNumImages;
    public delegate* unmanaged[Cdecl]<uint, RetroGameInfo*, byte> ReplaceImageIndex;
    public delegate* unmanaged[Cdecl]<byte> AddImageIndex;
}

/// <summary>retro_rumble_interface: the core sets a pad's motors (effect 0 = strong, 1 = weak; strength 0..65535).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RetroRumbleInterface
{
    public delegate* unmanaged[Cdecl]<uint, int, ushort, byte> SetRumbleState;
}
