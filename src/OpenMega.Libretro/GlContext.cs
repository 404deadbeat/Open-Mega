using System.Runtime.InteropServices;

namespace OpenMega.Libretro;

/// <summary>
/// An OpenGL drawing surface for cores that draw with the graphics card (SET_HW_RENDER): a hidden window's
/// OpenGL context, and a framebuffer (picture + depth) the core draws each frame into. After a frame the
/// picture is read back as BGRA, so it is shown the same way as a 2D core's.
/// Everything here runs on the game thread, where the context is current.
/// </summary>
internal sealed unsafe class GlContext : IDisposable
{
    private readonly nint _window, _dc, _rc;
    private readonly nint _opengl32;
    private uint _fbo, _texture, _depth;
    private readonly bool _withDepth, _withStencil;
    public int FboWidth { get; private set; }
    public int FboHeight { get; private set; }
    public string Description { get; }

    // OpenGL functions (from the driver once the context is current).
    private readonly delegate* unmanaged<int, uint*, void> _genFramebuffers, _genRenderbuffers, _genTextures;
    private readonly delegate* unmanaged<int, uint*, void> _deleteFramebuffers, _deleteRenderbuffers, _deleteTextures;
    private readonly delegate* unmanaged<uint, uint, void> _bindFramebuffer, _bindRenderbuffer, _bindTexture;
    private readonly delegate* unmanaged<uint, uint, int, int, void> _renderbufferStorage;
    private readonly delegate* unmanaged<uint, uint, uint, uint, void> _framebufferRenderbuffer;
    private readonly delegate* unmanaged<uint, uint, uint, uint, int, void> _framebufferTexture2D;
    private readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> _texImage2D;
    private readonly delegate* unmanaged<uint, uint, int, void> _texParameteri;
    private readonly delegate* unmanaged<int, int, int, int, uint, uint, void*, void> _readPixels;
    private readonly delegate* unmanaged<uint, int, void> _pixelStorei;
    private readonly delegate* unmanaged<uint, uint> _checkFramebufferStatus;
    private readonly delegate* unmanaged<uint, byte*> _getString;
    private readonly delegate* unmanaged<void> _finish;
    private readonly delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void> _blitFramebuffer;
    private readonly delegate* unmanaged<int, uint*, void> _genBuffers, _deleteBuffers;
    private readonly delegate* unmanaged<uint, uint, void> _bindBuffer;
    private readonly delegate* unmanaged<uint, nint, void*, uint, void> _bufferData;
    private readonly delegate* unmanaged<uint, uint, void*> _mapBuffer;
    private readonly delegate* unmanaged<uint, byte> _unmapBuffer;
    private readonly delegate* unmanaged<uint, byte> _isEnabled;
    private readonly delegate* unmanaged<uint, void> _enable, _disable;

    // The upright copy (made on the graphics card), and two buffers it is read into in turn: each frame's picture
    // is collected the frame after, so O-Mega never waits for the graphics card.
    private uint _uprightFbo, _uprightTexture;
    private readonly uint[] _pbo = new uint[2];
    private readonly int[] _pboBytes = new int[2];
    private readonly (int W, int H)[] _pboSize = new (int, int)[2];
    private int _pboNext;
    private const uint GL_DRAW_FRAMEBUFFER = 0x8CA9, GL_COLOR_BUFFER_BIT = 0x4000, GL_PIXEL_PACK_BUFFER = 0x88EB,
        GL_STREAM_READ = 0x88E1, GL_READ_ONLY = 0x88B8, GL_SCISSOR_TEST = 0x0C11;

    private const uint GL_FRAMEBUFFER = 0x8D40, GL_READ_FRAMEBUFFER = 0x8CA8, GL_RENDERBUFFER = 0x8D41, GL_TEXTURE_2D = 0x0DE1,
        GL_COLOR_ATTACHMENT0 = 0x8CE0, GL_DEPTH_ATTACHMENT = 0x8D00, GL_DEPTH_STENCIL_ATTACHMENT = 0x821A,
        GL_DEPTH24_STENCIL8 = 0x88F0, GL_DEPTH_COMPONENT24 = 0x81A6, GL_RGBA8 = 0x8058, GL_RGBA = 0x1908, GL_BGRA = 0x80E1,
        GL_UNSIGNED_BYTE = 0x1401, GL_TEXTURE_MIN_FILTER = 0x2801, GL_TEXTURE_MAG_FILTER = 0x2800, GL_NEAREST = 0x2600,
        GL_FRAMEBUFFER_COMPLETE = 0x8CD5, GL_PACK_ALIGNMENT = 0x0D05, GL_VENDOR = 0x1F00, GL_RENDERER = 0x1F01, GL_VERSION = 0x1F02;

    /// <param name="coreProfile">A core-profile context of at least this version (major, minor), or null for compatibility.</param>
    public GlContext(int width, int height, bool depth, bool stencil, (int Major, int Minor)? coreProfile)
    {
        _withDepth = depth || stencil;
        _withStencil = stencil;
        _opengl32 = NativeLibrary.Load("opengl32.dll");

        // A plain hidden window: OpenGL needs one for its context, but it is never shown.
        var cls = "OMegaGl" + Environment.CurrentManagedThreadId;
        var wc = new WndClass { Size = (uint)sizeof(WndClass), WndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&DefWindowProcW, Instance = GetModuleHandleW(null) };
        fixed (char* name = cls)
        {
            wc.ClassName = name;
            RegisterClassExW(&wc);
            _window = CreateWindowExW(0, name, name, 0x80000000 /* WS_POPUP */, 0, 0, 16, 16, 0, 0, wc.Instance, 0);
        }
        if (_window == 0) throw new InvalidOperationException("Couldn't make a window for OpenGL.");
        _dc = GetDC(_window);
        var pfd = new PixelFormatDescriptor
        {
            Size = (ushort)sizeof(PixelFormatDescriptor), Version = 1,
            Flags = 0x4 | 0x20 | 0x1, // DRAW_TO_WINDOW | SUPPORT_OPENGL | DOUBLEBUFFER
            ColorBits = 32, AlphaBits = 8, DepthBits = 24, StencilBits = 8,
        };
        var format = ChoosePixelFormat(_dc, &pfd);
        if (format == 0 || !SetPixelFormat(_dc, format, &pfd)) throw new InvalidOperationException("OpenGL isn't available on this PC.");
        var legacy = wglCreateContext(_dc);
        if (legacy == 0 || !wglMakeCurrent(_dc, legacy)) throw new InvalidOperationException("OpenGL isn't available on this PC.");
        _rc = legacy;

        // Newer contexts: a core profile when the core asks for one, otherwise the newest compatibility profile.
        if (Proc("wglCreateContextAttribsARB") is var create and not 0)
        {
            int* attribs = stackalloc int[9];
            var i = 0;
            if (coreProfile is { } v)
            {
                attribs[i++] = 0x2091; attribs[i++] = v.Major; // WGL_CONTEXT_MAJOR_VERSION_ARB
                attribs[i++] = 0x2092; attribs[i++] = v.Minor; // WGL_CONTEXT_MINOR_VERSION_ARB
                attribs[i++] = 0x9126; attribs[i++] = 0x1;     // WGL_CONTEXT_PROFILE_MASK_ARB: core
            }
            else { attribs[i++] = 0x9126; attribs[i++] = 0x2; } // compatibility
            attribs[i] = 0;
            var modern = ((delegate* unmanaged<nint, nint, int*, nint>)create)(_dc, 0, attribs);
            if (modern != 0 && wglMakeCurrent(_dc, modern))
            {
                wglDeleteContext(legacy);
                _rc = modern;
            }
            else
            {
                wglMakeCurrent(_dc, legacy);
                if (coreProfile is { } want) throw new InvalidOperationException($"This graphics card doesn't offer OpenGL {want.Major}.{want.Minor}.");
            }
        }

        nint F(string name) => Proc(name) is var p and not 0 ? p
            : throw new InvalidOperationException($"This graphics card's OpenGL lacks {name}.");
        _genFramebuffers = (delegate* unmanaged<int, uint*, void>)F("glGenFramebuffers");
        _genRenderbuffers = (delegate* unmanaged<int, uint*, void>)F("glGenRenderbuffers");
        _genTextures = (delegate* unmanaged<int, uint*, void>)F("glGenTextures");
        _deleteFramebuffers = (delegate* unmanaged<int, uint*, void>)F("glDeleteFramebuffers");
        _deleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)F("glDeleteRenderbuffers");
        _deleteTextures = (delegate* unmanaged<int, uint*, void>)F("glDeleteTextures");
        _bindFramebuffer = (delegate* unmanaged<uint, uint, void>)F("glBindFramebuffer");
        _bindRenderbuffer = (delegate* unmanaged<uint, uint, void>)F("glBindRenderbuffer");
        _bindTexture = (delegate* unmanaged<uint, uint, void>)F("glBindTexture");
        _renderbufferStorage = (delegate* unmanaged<uint, uint, int, int, void>)F("glRenderbufferStorage");
        _framebufferRenderbuffer = (delegate* unmanaged<uint, uint, uint, uint, void>)F("glFramebufferRenderbuffer");
        _framebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)F("glFramebufferTexture2D");
        _texImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)F("glTexImage2D");
        _texParameteri = (delegate* unmanaged<uint, uint, int, void>)F("glTexParameteri");
        _readPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)F("glReadPixels");
        _pixelStorei = (delegate* unmanaged<uint, int, void>)F("glPixelStorei");
        _checkFramebufferStatus = (delegate* unmanaged<uint, uint>)F("glCheckFramebufferStatus");
        _getString = (delegate* unmanaged<uint, byte*>)F("glGetString");
        _finish = (delegate* unmanaged<void>)F("glFinish");
        _blitFramebuffer = (delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void>)F("glBlitFramebuffer");
        _genBuffers = (delegate* unmanaged<int, uint*, void>)F("glGenBuffers");
        _deleteBuffers = (delegate* unmanaged<int, uint*, void>)F("glDeleteBuffers");
        _bindBuffer = (delegate* unmanaged<uint, uint, void>)F("glBindBuffer");
        _bufferData = (delegate* unmanaged<uint, nint, void*, uint, void>)F("glBufferData");
        _mapBuffer = (delegate* unmanaged<uint, uint, void*>)F("glMapBuffer");
        _unmapBuffer = (delegate* unmanaged<uint, byte>)F("glUnmapBuffer");
        _isEnabled = (delegate* unmanaged<uint, byte>)F("glIsEnabled");
        _enable = (delegate* unmanaged<uint, void>)F("glEnable");
        _disable = (delegate* unmanaged<uint, void>)F("glDisable");
        fixed (uint* b = _pbo) _genBuffers(2, b);

        Description = $"{Marshal.PtrToStringUTF8((nint)_getString(GL_RENDERER))} · OpenGL {Marshal.PtrToStringUTF8((nint)_getString(GL_VERSION))}";
        Resize(Math.Max(width, 1), Math.Max(height, 1));
    }

    /// <summary>The framebuffer the core draws into.</summary>
    public uint Framebuffer => _fbo;

    /// <summary>Makes the framebuffer at least this big (cores say their largest size; some raise it later).</summary>
    public void Resize(int width, int height)
    {
        if (_fbo != 0 && width <= FboWidth && height <= FboHeight) return;
        width = Math.Max(width, FboWidth);
        height = Math.Max(height, FboHeight);
        DeleteFramebuffer();
        uint id;
        _genTextures(1, &id); _texture = id;
        _bindTexture(GL_TEXTURE_2D, _texture);
        _texParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
        _texParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
        _texImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, width, height, 0, GL_RGBA, GL_UNSIGNED_BYTE, null);
        _bindTexture(GL_TEXTURE_2D, 0);
        _genFramebuffers(1, &id); _fbo = id;
        _bindFramebuffer(GL_FRAMEBUFFER, _fbo);
        _framebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, _texture, 0);
        if (_withDepth)
        {
            _genRenderbuffers(1, &id); _depth = id;
            _bindRenderbuffer(GL_RENDERBUFFER, _depth);
            _renderbufferStorage(GL_RENDERBUFFER, _withStencil ? GL_DEPTH24_STENCIL8 : GL_DEPTH_COMPONENT24, width, height);
            _framebufferRenderbuffer(GL_FRAMEBUFFER, _withStencil ? GL_DEPTH_STENCIL_ATTACHMENT : GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, _depth);
            _bindRenderbuffer(GL_RENDERBUFFER, 0);
        }
        var status = _checkFramebufferStatus(GL_FRAMEBUFFER);
        _bindFramebuffer(GL_FRAMEBUFFER, 0);
        if (status != GL_FRAMEBUFFER_COMPLETE) throw new InvalidOperationException($"OpenGL framebuffer not ready ({status:X}).");

        _genTextures(1, &id); _uprightTexture = id;
        _bindTexture(GL_TEXTURE_2D, _uprightTexture);
        _texImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, width, height, 0, GL_RGBA, GL_UNSIGNED_BYTE, null);
        _bindTexture(GL_TEXTURE_2D, 0);
        _genFramebuffers(1, &id); _uprightFbo = id;
        _bindFramebuffer(GL_FRAMEBUFFER, _uprightFbo);
        _framebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, _uprightTexture, 0);
        _bindFramebuffer(GL_FRAMEBUFFER, 0);
        FboWidth = width;
        FboHeight = height;
    }

    /// <summary>
    /// Takes the picture the core just drew (width × height) and gives back the one before it, as opaque BGRA rows,
    /// top row first (the very first picture is waited for). False if there's none to give.
    /// </summary>
    public bool Read(ref int[] frame, int width, int height, bool bottomLeftOrigin, out int outWidth, out int outHeight)
    {
        // Upright, on the graphics card (OpenGL counts rows from the bottom). A scissor the core left on
        // would cut the copy short.
        var scissor = _isEnabled(GL_SCISSOR_TEST) != 0;
        if (scissor) _disable(GL_SCISSOR_TEST);
        _bindFramebuffer(GL_READ_FRAMEBUFFER, _fbo);
        _bindFramebuffer(GL_DRAW_FRAMEBUFFER, _uprightFbo);
        if (bottomLeftOrigin) _blitFramebuffer(0, 0, width, height, 0, height, width, 0, GL_COLOR_BUFFER_BIT, GL_NEAREST);
        else _blitFramebuffer(0, 0, width, height, 0, 0, width, height, GL_COLOR_BUFFER_BIT, GL_NEAREST);
        if (scissor) _enable(GL_SCISSOR_TEST);

        // Into this frame's buffer, in the background.
        var now = _pboNext;
        _bindFramebuffer(GL_READ_FRAMEBUFFER, _uprightFbo);
        _bindBuffer(GL_PIXEL_PACK_BUFFER, _pbo[now]);
        var bytes = width * height * 4;
        if (_pboBytes[now] < bytes) { _bufferData(GL_PIXEL_PACK_BUFFER, bytes, null, GL_STREAM_READ); _pboBytes[now] = bytes; }
        _pixelStorei(GL_PACK_ALIGNMENT, 4);
        _readPixels(0, 0, width, height, GL_BGRA, GL_UNSIGNED_BYTE, null);
        _pboSize[now] = (width, height);
        _bindFramebuffer(GL_READ_FRAMEBUFFER, 0);
        _bindFramebuffer(GL_DRAW_FRAMEBUFFER, 0);

        // The frame before's picture is ready by now.
        var before = 1 - now;
        var take = _pboSize[before].W > 0 ? before : now;
        _pboNext = before;
        (outWidth, outHeight) = _pboSize[take];
        var count = outWidth * outHeight;
        var ok = false;
        _bindBuffer(GL_PIXEL_PACK_BUFFER, _pbo[take]);
        var src = (int*)_mapBuffer(GL_PIXEL_PACK_BUFFER, GL_READ_ONLY);
        if (src != null && count > 0)
        {
            if (frame.Length != count) frame = new int[count];
            // Opaque: the cores leave the see-through value as it falls.
            var dst = frame.AsSpan();
            var from = new ReadOnlySpan<int>(src, count);
            var opaque = new System.Numerics.Vector<int>(unchecked((int)0xFF000000));
            var step = System.Numerics.Vector<int>.Count;
            var i = 0;
            for (; i <= count - step; i += step)
                (new System.Numerics.Vector<int>(from[i..]) | opaque).CopyTo(dst[i..]);
            for (; i < count; i++) dst[i] = from[i] | unchecked((int)0xFF000000);
            ok = true;
        }
        _unmapBuffer(GL_PIXEL_PACK_BUFFER);
        _bindBuffer(GL_PIXEL_PACK_BUFFER, 0);
        return ok;
    }

    /// <summary>An OpenGL function for the core (or for O-Mega): from the driver, or opengl32 for the oldest ones.</summary>
    public nint Proc(string name)
    {
        var p = wglGetProcAddress(name);
        if (p is 0 or 1 or 2 or 3 or -1) p = NativeLibrary.TryGetExport(_opengl32, name, out var q) ? q : 0;
        return p;
    }

    public void MakeCurrent() => wglMakeCurrent(_dc, _rc);

    private void DeleteFramebuffer()
    {
        uint id;
        if (_fbo != 0) { id = _fbo; _deleteFramebuffers(1, &id); _fbo = 0; }
        if (_texture != 0) { id = _texture; _deleteTextures(1, &id); _texture = 0; }
        if (_depth != 0) { id = _depth; _deleteRenderbuffers(1, &id); _depth = 0; }
        if (_uprightFbo != 0) { id = _uprightFbo; _deleteFramebuffers(1, &id); _uprightFbo = 0; }
        if (_uprightTexture != 0) { id = _uprightTexture; _deleteTextures(1, &id); _uprightTexture = 0; }
    }

    public void Dispose()
    {
        try
        {
            DeleteFramebuffer();
            fixed (uint* b = _pbo) _deleteBuffers(2, b);
        }
        catch { }
        wglMakeCurrent(0, 0);
        wglDeleteContext(_rc);
        ReleaseDC(_window, _dc);
        DestroyWindow(_window);
    }

    // ── Windows ──

    [StructLayout(LayoutKind.Sequential)]
    private struct WndClass
    {
        public uint Size, Style;
        public nint WndProc;
        public int ClsExtra, WndExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* MenuName, ClassName;
        public nint IconSmall;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelFormatDescriptor
    {
        public ushort Size, Version;
        public uint Flags;
        public byte PixelType, ColorBits, RedBits, RedShift, GreenBits, GreenShift, BlueBits, BlueShift, AlphaBits, AlphaShift;
        public byte AccumBits, AccumRedBits, AccumGreenBits, AccumBlueBits, AccumAlphaBits, DepthBits, StencilBits, AuxBuffers, LayerType, Reserved;
        public uint LayerMask, VisibleMask, DamageMask;
    }

    [DllImport("user32")] private static extern ushort RegisterClassExW(WndClass* wc);
    [DllImport("user32")] private static extern nint CreateWindowExW(uint exStyle, char* cls, char* name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [UnmanagedCallersOnly] private static nint DefWindowProcW(nint h, uint m, nint w, nint l) => DefWindowProc(h, m, w, l);
    [DllImport("user32", EntryPoint = "DefWindowProcW")] private static extern nint DefWindowProc(nint h, uint m, nint w, nint l);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("gdi32")] private static extern int ChoosePixelFormat(nint dc, PixelFormatDescriptor* pfd);
    [DllImport("gdi32")] private static extern bool SetPixelFormat(nint dc, int format, PixelFormatDescriptor* pfd);
    [DllImport("opengl32")] private static extern nint wglCreateContext(nint dc);
    [DllImport("opengl32")] private static extern bool wglDeleteContext(nint rc);
    [DllImport("opengl32")] private static extern bool wglMakeCurrent(nint dc, nint rc);
    [DllImport("opengl32", CharSet = CharSet.Ansi)] private static extern nint wglGetProcAddress(string name);
}
