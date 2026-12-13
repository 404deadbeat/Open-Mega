using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenMega.Libretro;

/// <summary>
/// One emulator core (a libretro DLL) run directly by O-Mega, without RetroArch.
/// Cores that draw with the graphics card (SET_HW_RENDER) get an OpenGL surface (GlContext); Vulkan and
/// Direct3D are refused (cores then fall back to OpenGL or say they can't run).
/// Libretro cores keep global state, so only one runs at a time in the process.
/// </summary>
public sealed unsafe class LibretroCore : IDisposable
{
    private static LibretroCore? _current;

    private readonly nint _dll;
    private readonly string _dllPath;
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string name);
    private readonly string _systemDir, _saveDir;
    private readonly Dictionary<string, string> _options = new(StringComparer.Ordinal);
    private readonly Dictionary<string, nint> _optionText = new(StringComparer.Ordinal); // handed to the core, kept alive
    private readonly List<nint> _keepAlive = [];
    private bool _optionsChanged;
    private nint _gameData, _gamePath;
    private bool _loaded, _disposed;

    // The core's functions.
    private readonly delegate* unmanaged[Cdecl]<void> _init, _deinit, _run, _reset, _unloadGame;
    private readonly delegate* unmanaged[Cdecl]<RetroSystemInfo*, void> _getSystemInfo;
    private readonly delegate* unmanaged[Cdecl]<RetroSystemAvInfo*, void> _getAvInfo;
    private readonly delegate* unmanaged[Cdecl]<RetroGameInfo*, byte> _loadGame;
    private readonly delegate* unmanaged[Cdecl]<nuint> _serializeSize;
    private readonly delegate* unmanaged[Cdecl]<void*, nuint, byte> _serialize, _unserialize;
    private readonly delegate* unmanaged[Cdecl]<uint, void*> _getMemoryData;
    private readonly delegate* unmanaged[Cdecl]<uint, nuint> _getMemorySize;
    private readonly delegate* unmanaged[Cdecl]<uint, uint, void> _setControllerPortDevice;
    private readonly delegate* unmanaged[Cdecl]<void> _cheatReset;
    private readonly delegate* unmanaged[Cdecl]<uint, byte, byte*, void> _cheatSet;
    private string? _patchedFile;
    private GlContext? _gl;
    private RetroDiskControl _disks;
    private bool _hasDisks;
    private RetroHwRenderCallback _hw;
    private uint _maxWidth, _maxHeight;

    /// <summary>The graphics card and OpenGL version, when the core draws with it; else null.</summary>
    public string? Graphics => _gl?.Description;

    public string Name { get; }
    public string Version { get; }
    public string[] Extensions { get; }
    public bool NeedsFullPath { get; }

    public PixelFormat Format { get; private set; } = PixelFormat.Rgb1555;
    public double Fps { get; private set; } = 60;
    public double SampleRate { get; private set; } = 44100;
    /// <summary>The screen shape the core asked for, turned with the picture (see <see cref="Rotation"/>).</summary>
    public float AspectRatio { get => Rotation % 2 == 1 && _aspect > 0 ? 1 / _aspect : _aspect; private set => _aspect = value; }
    private float _aspect;

    /// <summary>Quarter turns counter-clockwise the core asked for (games played with the handheld turned sideways).</summary>
    public int Rotation { get; private set; }
    private int[] _unturned = [];

    /// <summary>The newest picture as BGRA pixels (Width × Height), redrawn by each Run.</summary>
    public int[] Frame { get; private set; } = [];
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>Raised on the running thread after each new picture.</summary>
    public event Action? FrameReady;

    /// <summary>Sound from the core: interleaved stereo 16-bit samples, called on the running thread.</summary>
    public Action<ReadOnlySpan<short>>? Audio { get; set; }

    /// <summary>Buttons held on each port (0–3); set by whoever reads the controllers.</summary>
    public PadButtons[] Pads { get; } = new PadButtons[4];

    /// <summary>Sticks on each port: left X, left Y, right X, right Y (libretro range; up and left are negative).</summary>
    public short[][] Sticks { get; } = [new short[4], new short[4], new short[4], new short[4]];
    /// <summary>The motors the game wants on, per port: [strong, weak], 0..65535.</summary>
    public ushort[][] Rumble { get; } = [new ushort[2], new ushort[2], new ushort[2], new ushort[2]];
    /// <summary>The core asked for rumble (it has games that shake the controller).</summary>
    public bool RumbleAsked { get; private set; }

    /// <summary>How many times the core asked for stick values (for tests).</summary>
    public long AnalogReads { get; private set; }

    /// <summary>A message the core wants shown, or its reason for failing.</summary>
    public string? LastMessage { get; private set; }

    public LibretroCore(string dllPath, string systemDir, string saveDir, IReadOnlyDictionary<string, string>? options = null)
    {
        if (_current != null) throw new InvalidOperationException("Another core is already running.");
        _systemDir = systemDir;
        _saveDir = saveDir;
        if (options != null) foreach (var (k, v) in options) _options[k] = v;

        _dllPath = dllPath;
        _dll = NativeLibrary.Load(dllPath);
        T Get<T>(string name) where T : unmanaged
        {
            var p = NativeLibrary.GetExport(_dll, name);
            return Unsafe.As<nint, T>(ref p);
        }
        try
        {
            if (Get<nint>("retro_api_version") is var apiPtr && ((delegate* unmanaged[Cdecl]<uint>)apiPtr)() != 1)
                throw new InvalidOperationException("Not a libretro version 1 core.");
            _init = (delegate* unmanaged[Cdecl]<void>)Get<nint>("retro_init");
            _deinit = (delegate* unmanaged[Cdecl]<void>)Get<nint>("retro_deinit");
            _run = (delegate* unmanaged[Cdecl]<void>)Get<nint>("retro_run");
            _reset = (delegate* unmanaged[Cdecl]<void>)Get<nint>("retro_reset");
            _unloadGame = (delegate* unmanaged[Cdecl]<void>)Get<nint>("retro_unload_game");
            _getSystemInfo = (delegate* unmanaged[Cdecl]<RetroSystemInfo*, void>)Get<nint>("retro_get_system_info");
            _getAvInfo = (delegate* unmanaged[Cdecl]<RetroSystemAvInfo*, void>)Get<nint>("retro_get_system_av_info");
            _loadGame = (delegate* unmanaged[Cdecl]<RetroGameInfo*, byte>)Get<nint>("retro_load_game");
            _serializeSize = (delegate* unmanaged[Cdecl]<nuint>)Get<nint>("retro_serialize_size");
            _serialize = (delegate* unmanaged[Cdecl]<void*, nuint, byte>)Get<nint>("retro_serialize");
            _unserialize = (delegate* unmanaged[Cdecl]<void*, nuint, byte>)Get<nint>("retro_unserialize");
            _getMemoryData = (delegate* unmanaged[Cdecl]<uint, void*>)Get<nint>("retro_get_memory_data");
            _getMemorySize = (delegate* unmanaged[Cdecl]<uint, nuint>)Get<nint>("retro_get_memory_size");
            _setControllerPortDevice = (delegate* unmanaged[Cdecl]<uint, uint, void>)Get<nint>("retro_set_controller_port_device");
            _cheatReset = (delegate* unmanaged[Cdecl]<void>)Get<nint>("retro_cheat_reset");
            _cheatSet = (delegate* unmanaged[Cdecl]<uint, byte, byte*, void>)Get<nint>("retro_cheat_set");

            RetroSystemInfo info;
            _getSystemInfo(&info);
            Name = Text(info.LibraryName) ?? Path.GetFileNameWithoutExtension(dllPath);
            Version = Text(info.LibraryVersion) ?? "";
            Extensions = (Text(info.ValidExtensions) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
            NeedsFullPath = info.NeedFullpath != 0;

            _current = this;
            ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<uint, void*, byte>, void>)Get<nint>("retro_set_environment"))(&OnEnvironment);
            // RetroArch's order: retro_init before the other callbacks (Mesen builds its video and audio parts
            // in retro_init, and crashes if handed the callbacks first).
            if (TraceRequests) Log?.Invoke("retro_init");
            _init();
            if (TraceRequests) Log?.Invoke("retro_init done; setting callbacks");
            ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<void*, uint, uint, nuint, void>, void>)Get<nint>("retro_set_video_refresh"))(&OnVideo);
            ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<short, short, void>, void>)Get<nint>("retro_set_audio_sample"))(&OnAudioSample);
            ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<short*, nuint, nuint>, void>)Get<nint>("retro_set_audio_sample_batch"))(&OnAudioBatch);
            ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<void>, void>)Get<nint>("retro_set_input_poll"))(&OnInputPoll);
            ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<uint, uint, uint, uint, short>, void>)Get<nint>("retro_set_input_state"))(&OnInputState);
            if (TraceRequests) Log?.Invoke("callbacks set");
        }
        catch
        {
            _current = null;
            NativeLibrary.Free(_dll);
            throw;
        }
    }

    /// <summary>
    /// Loads a game file, with a patch applied (in memory, or in a temporary copy for cores that read the file
    /// themselves). False (with LastMessage) if the core refuses it.
    /// </summary>
    public bool Load(string gamePath, string? patchPath = null)
    {
        if (_loaded) throw new InvalidOperationException("A game is already loaded.");
        byte[]? patched = null;
        if (patchPath != null)
        {
            patched = Patcher.Apply(File.ReadAllBytes(gamePath), patchPath);
            if (NeedsFullPath)
            {
                var dir = Path.Combine(Path.GetTempPath(), "omega-patched-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(dir);
                _patchedFile = Path.Combine(dir, Path.GetFileName(gamePath));
                File.WriteAllBytes(_patchedFile, patched);
                gamePath = _patchedFile;
            }
        }
        _gamePath = Utf8(gamePath);
        var game = new RetroGameInfo { Path = (byte*)_gamePath };
        if (!NeedsFullPath)
        {
            var bytes = patched ?? File.ReadAllBytes(gamePath);
            _gameData = (nint)NativeMemory.Alloc((nuint)Math.Max(1, bytes.Length));
            Marshal.Copy(bytes, 0, _gameData, bytes.Length);
            game.Data = (void*)_gameData;
            game.Size = (nuint)bytes.Length;
        }
        if (_loadGame(&game) == 0)
        {
            LastMessage ??= $"{Name} couldn't load this game.";
            return false;
        }
        _loaded = true;
        RetroSystemAvInfo av;
        _getAvInfo(&av);
        ApplyAvInfo(av);
        if (_gl != null)
        {
            _gl.Resize((int)Math.Max(_maxWidth, av.Geometry.BaseWidth), (int)Math.Max(_maxHeight, av.Geometry.BaseHeight));
            if (_hw.ContextReset != 0) ((delegate* unmanaged[Cdecl]<void>)_hw.ContextReset)();
        }
        for (uint port = 0; port < 4; port++) _setControllerPortDevice(port, 1); // RETRO_DEVICE_JOYPAD
        return true;
    }

    /// <summary>Runs one frame of the game (about 1/60 s of play).</summary>
    public void Run()
    {
        if (!_loaded) return;
        _current = this;
        _run();
    }

    public void Reset() { if (_loaded) _reset(); }

    /// <summary>The core can change discs (games on several discs).</summary>
    public bool CanChangeDiscs => _hasDisks;

    /// <summary>How many disc images the core holds, and which is in the drive.</summary>
    public int DiscCount => _loaded && _hasDisks ? (int)_disks.GetNumImages() : 0;
    public int CurrentDisc => _loaded && _hasDisks && _disks.GetImageIndex != null ? (int)_disks.GetImageIndex() : 0;

    /// <summary>Hands the core another disc image (after the game is loaded). False if it can't take one.</summary>
    public bool AddDisc(string path)
    {
        if (!_loaded || !_hasDisks || _disks.AddImageIndex == null || _disks.ReplaceImageIndex == null) return false;
        // Like RetroArch: cores take a new disc only with the tray open, so open it, add, and put things back.
        var wasOpen = _disks.GetEjectState != null && _disks.GetEjectState() != 0;
        var current = CurrentDisc;
        if (!wasOpen) _disks.SetEjectState(1);
        try
        {
            if (_disks.AddImageIndex() == 0) return false;
            var p = Utf8(path);
            _keepAlive.Add(p); // the core may keep the path
            var info = new RetroGameInfo { Path = (byte*)p };
            return _disks.ReplaceImageIndex(_disks.GetNumImages() - 1, &info) != 0;
        }
        finally
        {
            _disks.SetImageIndex((uint)current);
            if (!wasOpen) _disks.SetEjectState(0);
        }
    }

    /// <summary>Opens the tray and puts in disc <paramref name="index"/> (the tray stays open: <see cref="CloseTray"/>).</summary>
    public bool OpenTrayWith(int index)
    {
        if (!_loaded || !_hasDisks || index < 0 || index >= DiscCount) return false;
        if (_disks.SetEjectState(1) == 0) return false;
        return _disks.SetImageIndex((uint)index) != 0;
    }

    public void CloseTray() { if (_loaded && _hasDisks) _disks.SetEjectState(0); }

    /// <summary>Like the real console: opens the tray, puts in disc <paramref name="index"/> and closes it.</summary>
    public bool ChangeDisc(int index)
    {
        if (!_loaded || !_hasDisks || index < 0 || index >= DiscCount) return false;
        if (_disks.SetEjectState(1) == 0) return false;
        var ok = _disks.SetImageIndex((uint)index) != 0;
        _disks.SetEjectState(0);
        return ok;
    }

    /// <summary>Turns cheats on (codes as in RetroArch's cheat lists; the core reads them). Empty turns them all off.</summary>
    public void SetCheats(IReadOnlyList<string> codes)
    {
        if (!_loaded) return;
        _cheatReset();
        for (var i = 0; i < codes.Count; i++)
        {
            var p = Utf8(codes[i]);
            try { _cheatSet((uint)i, 1, (byte*)p); }
            finally { Marshal.FreeHGlobal(p); }
        }
    }

    /// <summary>The whole running game as bytes (a save state), or null if the core can't.</summary>
    public byte[]? SaveState()
    {
        if (!_loaded) return null;
        var size = _serializeSize();
        if (size == 0) return null;
        var data = new byte[(int)size];
        fixed (byte* p = data) return _serialize(p, size) != 0 ? data : null;
    }

    public bool LoadState(byte[] data)
    {
        if (!_loaded) return false;
        fixed (byte* p = data) return _unserialize(p, (nuint)data.Length) != 0;
    }

    /// <summary>The cartridge's battery save memory (RETRO_MEMORY_SAVE_RAM), or empty.</summary>
    public Span<byte> SaveRam => Memory(0);

    /// <summary>The console's working memory (RETRO_MEMORY_SYSTEM_RAM), or empty.</summary>
    public Span<byte> SystemRam => Memory(2);

    private Span<byte> Memory(uint id)
    {
        if (!_loaded) return [];
        var p = _getMemoryData(id);
        var size = _getMemorySize(id);
        return p == null || size == 0 ? [] : new Span<byte>(p, (int)size);
    }

    /// <summary>A core option (the core's own settings); used from the next frame.</summary>
    public void SetOption(string key, string value)
    {
        _options[key] = value;
        _optionsChanged = true;
    }

    public IReadOnlyDictionary<string, string> Options => _options;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _current = this;
        if (TraceShutdown) Log?.Invoke("shutdown: graphics");
        if (_gl != null && _hw.ContextDestroy != 0) try { _gl.MakeCurrent(); ((delegate* unmanaged[Cdecl]<void>)_hw.ContextDestroy)(); } catch { }
        if (TraceShutdown) Log?.Invoke("shutdown: unload game");
        if (_loaded) _unloadGame();
        if (TraceShutdown) Log?.Invoke("shutdown: deinit");
        _deinit();
        if (TraceShutdown) Log?.Invoke("shutdown: done");
        // Only now: a core may still use its graphics while it shuts down.
        _gl?.Dispose();
        _gl = null;
        _current = null;
        if (TraceShutdown) Log?.Invoke("shutdown: graphics closed; unloading the DLL");
        NativeLibrary.Free(_dll);
        if (GetModuleHandleW(Path.GetFileName(_dllPath)) != 0) CoreStayedLoaded = true;
        if (TraceShutdown)
            Log?.Invoke($"shutdown: DLL unloaded; still in memory: {GetModuleHandleW(Path.GetFileName(_dllPath)) != 0}; " +
                        $"threads: {System.Diagnostics.Process.GetCurrentProcess().Threads.Count}");
        if (_gameData != 0) NativeMemory.Free((void*)_gameData);
        if (_gamePath != 0) Marshal.FreeHGlobal(_gamePath);
        if (_patchedFile != null) try { Directory.Delete(Path.GetDirectoryName(_patchedFile)!, true); } catch (IOException) { }
        foreach (var p in _optionText.Values) Marshal.FreeHGlobal(p);
        foreach (var p in _keepAlive) Marshal.FreeHGlobal(p);
        if (TraceShutdown) Log?.Invoke("shutdown: finished");
    }

    // ── Callbacks from the core ──────────────────────────────────────────────────────────

    private void ApplyAvInfo(RetroSystemAvInfo av)
    {
        if (av.Geometry.MaxWidth > 0) { _maxWidth = av.Geometry.MaxWidth; _maxHeight = av.Geometry.MaxHeight; }
        _gl?.Resize((int)_maxWidth, (int)_maxHeight);
        if (av.Timing.Fps > 1) Fps = av.Timing.Fps;
        if (av.Timing.SampleRate > 1) SampleRate = av.Timing.SampleRate;
        AspectRatio = av.Geometry.AspectRatio > 0 ? av.Geometry.AspectRatio
            : av.Geometry.BaseHeight > 0 ? (float)av.Geometry.BaseWidth / av.Geometry.BaseHeight : 4f / 3;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte OnEnvironment(uint cmd, void* data)
    {
        try { return _current?.Environment(cmd, data) == true ? (byte)1 : (byte)0; }
        catch { return 0; } // an exception must never cross into the core
    }

    /// <summary>
    /// A core stayed in memory after it was unloaded (Dolphin does), with threads that can stop the program from
    /// closing: O-Mega then ends its process itself once everything is saved.
    /// </summary>
    public static bool CoreStayedLoaded { get; private set; }

    /// <summary>Logs each step of shutting a core down.</summary>
    public static bool TraceShutdown { get; set; }

    /// <summary>Logs every request the core makes (for finding why a core fails).</summary>
    public static bool TraceRequests { get; set; }

    private bool Environment(uint cmd, void* data)
    {
        if (TraceRequests) Log?.Invoke($"request {cmd & ~Env.Experimental}{((cmd & Env.Experimental) != 0 ? " (experimental)" : "")}");
        switch (cmd & ~Env.Experimental)
        {
            case Env.SetRotation:
                Rotation = (int)(*(uint*)data & 3);
                return true;
            case Env.SetPerformanceLevel:
            case Env.SetInputDescriptors:
            case Env.SetSupportNoGame:
            case Env.SetSubsystemInfo:
            case Env.SetControllerInfo:
            case Env.SetMemoryMaps:
            case Env.SetSupportAchievements:
            case Env.GetInputBitmasks:
            case Env.SetContentInfoOverride: // a notice about which files it takes whole; nothing to do
                return true;
            case Env.GetOverscan:
                *(byte*)data = 0;
                return true;
            case Env.GetCanDupe:
                *(byte*)data = 1;
                return true;
            case Env.GetFastForwarding:
                *(byte*)data = 0;
                return true;
            case Env.GetAudioVideoEnable:
                *(int*)data = 3; // video and audio
                return true;
            case Env.GetLanguage:
                *(uint*)data = 0; // English
                return true;
            case Env.GetCoreOptionsVersion:
                *(uint*)data = 1; // the version 1 list (SET_CORE_OPTIONS): some cores' fallback for the plain list crashes
                return true;
            case Env.GetLogInterface:
                // retro_log_callback { log }: printf-style, but on x64 the extra arguments can simply go unread.
                *(delegate* unmanaged[Cdecl]<uint, byte*, void>*)data = &OnLog;
                return true;
            case Env.SetMessage:
                LastMessage = Text(*(byte**)data);
                return true;
            case Env.Shutdown:
                return true;
            case Env.GetSystemDirectory:
                *(byte**)data = (byte*)Keep(_systemDir);
                return true;
            case Env.GetSaveDirectory:
                *(byte**)data = (byte*)Keep(_saveDir);
                return true;
            case Env.GetCoreAssetsDirectory:
                *(byte**)data = (byte*)Keep(_systemDir);
                return true;
            case Env.GetUsername:
                *(byte**)data = (byte*)Keep("Player");
                return true;
            case Env.SetPixelFormat:
            {
                var f = *(int*)data;
                if (f is < 0 or > 2) return false;
                Format = (PixelFormat)f;
                return true;
            }
            case Env.SetSystemAvInfo:
                ApplyAvInfo(*(RetroSystemAvInfo*)data);
                return true;
            case Env.SetGeometry:
            {
                var g = *(RetroGameGeometry*)data;
                if (g.AspectRatio > 0) AspectRatio = g.AspectRatio;
                return true;
            }
            case Env.SetCoreOptionsDisplay:
                return true;
            case Env.SetCoreOptionsIntl:
                // { us, local }: the English list is enough.
                AddOptions(*(RetroCoreOptionDefinition**)data);
                return true;
            case Env.SetCoreOptions:
                AddOptions((RetroCoreOptionDefinition*)data);
                return true;
            case Env.SetVariables:
                for (var v = (RetroVariable*)data; v->Key != null; v++)
                {
                    // "Description; first|second|third": the first choice is the default.
                    var key = Text(v->Key)!;
                    var desc = Text(v->Value) ?? "";
                    var semi = desc.IndexOf(';');
                    var choices = (semi >= 0 ? desc[(semi + 1)..] : desc).Trim();
                    if (!_options.ContainsKey(key)) _options[key] = choices.Split('|')[0];
                }
                return true;
            case Env.GetVariable:
            {
                var v = (RetroVariable*)data;
                var key = Text(v->Key);
                if (key is null || !_options.TryGetValue(key, out var value)) { v->Value = null; return false; }
                if (_optionText.TryGetValue(key, out var old)) Marshal.FreeHGlobal(old);
                v->Value = (byte*)(_optionText[key] = Utf8(value));
                return true;
            }
            case Env.GetVariableUpdate:
                *(byte*)data = _optionsChanged ? (byte)1 : (byte)0;
                _optionsChanged = false;
                return true;
            case Env.SetHwRender:
                return StartGraphics((RetroHwRenderCallback*)data);
            case Env.GetPreferredHwRender:
                *(uint*)data = 1; // OpenGL
                return true;
            case Env.GetRumbleInterface:
                ((RetroRumbleInterface*)data)->SetRumbleState = &OnRumble;
                RumbleAsked = true;
                return true;
            case Env.GetDiskControlInterfaceVersion:
                *(uint*)data = 1; // the _ext interface (its first part is all O-Mega uses)
                return true;
            case Env.SetDiskControlInterface:
            case Env.SetDiskControlExtInterface:
                _disks = *(RetroDiskControl*)data;
                _hasDisks = _disks.SetEjectState != null && _disks.SetImageIndex != null && _disks.GetNumImages != null;
                return true;
            case Env.SetHwSharedContext:
                return true;
            default:
                return false;
        }
    }

    /// <summary>A core asks to draw with the graphics card: OpenGL (old style or core profile) is offered.</summary>
    private bool StartGraphics(RetroHwRenderCallback* hw)
    {
        if (hw->ContextType is not (1 or 3))
        {
            LastMessage = hw->ContextType == 6 ? "This emulator is set to Vulkan; O-Mega's player draws with OpenGL." : "This emulator wants graphics O-Mega's player doesn't offer.";
            return false;
        }
        try
        {
            _gl ??= new GlContext(16, 16, hw->Depth != 0, hw->Stencil != 0,
                hw->ContextType == 3 ? ((int)Math.Max(hw->VersionMajor, 3), (int)hw->VersionMinor) : null);
        }
        catch (InvalidOperationException e)
        {
            LastMessage = e.Message;
            return false;
        }
        hw->GetCurrentFramebuffer = (nint)(delegate* unmanaged[Cdecl]<nuint>)&OnGetFramebuffer;
        hw->GetProcAddress = (nint)(delegate* unmanaged[Cdecl]<byte*, nint>)&OnGetProcAddress;
        _hw = *hw;
        Log?.Invoke("graphics: " + _gl.Description);
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte OnRumble(uint port, int effect, ushort strength)
    {
        if (_current is not { } c || port >= 4 || effect is not (0 or 1)) return 0;
        c.Rumble[port][effect] = strength;
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint OnGetFramebuffer() => _current?._gl?.Framebuffer ?? 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint OnGetProcAddress(byte* name)
    {
        try { return _current?._gl?.Proc(Text(name) ?? "") ?? 0; } catch { return 0; }
    }

    /// <summary>The core's log lines (format text only: the values in it are left out).</summary>
    public static Action<string>? Log { get; set; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnLog(uint level, byte* format)
    {
        try { if ((level >= 2 || TraceRequests) && Log is { } log) log(Text(format)?.TrimEnd() ?? ""); } catch { }
    }

    private void AddOptions(RetroCoreOptionDefinition* d)
    {
        for (; d != null && d->Key != null; d++)
        {
            var key = Text(d->Key)!;
            if (_options.ContainsKey(key)) continue;
            var value = Text(d->DefaultValue) ?? Text((byte*)d->Values[0]);
            if (value != null) _options[key] = value;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnVideo(void* data, uint width, uint height, nuint pitch)
    {
        try { _current?.Video(data, (int)width, (int)height, (int)pitch); } catch { }
    }

    private void Video(void* data, int width, int height, int pitch)
    {
        if (data == null || width <= 0 || height <= 0) return; // "same picture as last time"
        if (data == (void*)-1)
        {
            // RETRO_HW_FRAME_BUFFER_VALID: the picture is in the framebuffer.
            if (_gl is null) return;
            var frame = Frame;
            if (!_gl.Read(ref frame, Math.Min(width, _gl.FboWidth), Math.Min(height, _gl.FboHeight),
                    _hw.BottomLeftOrigin != 0, out var w, out var h)) return;
            Frame = frame;
            Width = w;
            Height = h;
            if (Rotation != 0) Turn();
            FrameReady?.Invoke();
            return;
        }
        if (Frame.Length != width * height) Frame = new int[width * height];
        Width = width;
        Height = height;
        fixed (int* dst = Frame)
        {
            for (var y = 0; y < height; y++)
            {
                var row = (byte*)data + y * pitch;
                var o = dst + y * width;
                switch (Format)
                {
                    case PixelFormat.Xrgb8888:
                        for (var x = 0; x < width; x++) o[x] = ((int*)row)[x] | unchecked((int)0xFF000000);
                        break;
                    case PixelFormat.Rgb565:
                        for (var x = 0; x < width; x++)
                        {
                            int p = ((ushort*)row)[x];
                            int r = (p >> 11) & 31, g = (p >> 5) & 63, b = p & 31;
                            o[x] = unchecked((int)0xFF000000) | ((r << 3 | r >> 2) << 16) | ((g << 2 | g >> 4) << 8) | (b << 3 | b >> 2);
                        }
                        break;
                    default: // 0RGB1555
                        for (var x = 0; x < width; x++)
                        {
                            int p = ((ushort*)row)[x];
                            int r = (p >> 10) & 31, g = (p >> 5) & 31, b = p & 31;
                            o[x] = unchecked((int)0xFF000000) | ((r << 3 | r >> 2) << 16) | ((g << 3 | g >> 2) << 8) | (b << 3 | b >> 2);
                        }
                        break;
                }
            }
        }
        if (Rotation != 0) Turn();
        FrameReady?.Invoke();
    }

    /// <summary>Turns <see cref="Frame"/> by <see cref="Rotation"/> quarter turns counter-clockwise.</summary>
    private void Turn()
    {
        int w = Width, h = Height;
        (_unturned, Frame) = (Frame, _unturned.Length == w * h ? _unturned : new int[w * h]);
        var src = _unturned;
        var dst = Frame;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                dst[Rotation switch
                {
                    1 => (w - 1 - x) * h + y,           // 90° counter-clockwise
                    2 => (h - 1 - y) * w + (w - 1 - x), // 180°
                    _ => x * h + (h - 1 - y),           // 270° (90° clockwise)
                }] = src[y * w + x];
        if (Rotation != 2) (Width, Height) = (h, w);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnAudioSample(short left, short right)
    {
        try
        {
            Span<short> s = [left, right];
            _current?.Audio?.Invoke(s);
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint OnAudioBatch(short* data, nuint frames)
    {
        try { _current?.Audio?.Invoke(new ReadOnlySpan<short>(data, (int)frames * 2)); } catch { }
        return frames;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnInputPoll() { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static short OnInputState(uint port, uint device, uint index, uint id)
    {
        var core = _current;
        if (core is null || port >= 4) return 0;
        if ((device & 0xFF) == 5) // RETRO_DEVICE_ANALOG
        {
            core.AnalogReads++;
        }
        if ((device & 0xFF) == 5)
        {
            if (index < 2 && id < 2) return core.Sticks[port][index * 2 + id];
            // Analog buttons (GameCube triggers): fully pressed or not at all.
            if (index == 2 && id < 16) return ((int)core.Pads[port] & (1 << (int)id)) != 0 ? (short)0x7FFF : (short)0;
            return 0;
        }
        if ((device & 0xFF) != 1) return 0; // joypad
        var held = (int)core.Pads[port];
        if (id == 256) return (short)held; // RETRO_DEVICE_ID_JOYPAD_MASK: all buttons at once
        return id < 16 && (held & (1 << (int)id)) != 0 ? (short)1 : (short)0;
    }

    // ── Strings ──────────────────────────────────────────────────────────────────────────

    private static string? Text(byte* p) => p == null ? null : Marshal.PtrToStringUTF8((nint)p);

    private static nint Utf8(string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s + "\0");
        var p = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, p, bytes.Length);
        return p;
    }

    private nint Keep(string s)
    {
        var p = Utf8(s);
        _keepAlive.Add(p);
        return p;
    }
}
