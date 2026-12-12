using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenMega.App.Services;

/// <summary>Win32 helpers for showing an emulator's window inside OpenMega's window.</summary>
[SupportedOSPlatform("windows")]
internal static partial class NativeWindows
{
    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const long WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPSIBLINGS = 0x04000000, WS_CLIPCHILDREN = 0x02000000;
    private const long WS_EX_APPWINDOW = 0x00040000, WS_EX_TOOLWINDOW = 0x00000080;
    private const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020, SWP_SHOWWINDOW = 0x0040;

    /// <summary>The visible top-level window of process <paramref name="pid"/>, or 0.</summary>
    public static nint FindProcessWindow(int pid)
    {
        nint found = 0;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var owner);
            if (owner != pid || !IsWindowVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != 0) return true;
            GetWindowRect(h, out var r);
            if (r.Right - r.Left < 100 || r.Bottom - r.Top < 100) return true;
            found = h;
            return false;
        }, 0);
        return found;
    }

    /// <summary>
    /// Keeps the emulator's own windows off the taskbar, so only OpenMega's button shows.
    /// Marks each of its top-level windows as a tool window and removes any button already there.
    /// </summary>
    public static void HideFromTaskbar(int pid)
    {
        var windows = new List<nint>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var owner);
            if (owner == pid) windows.Add(h);
            return true;
        }, 0);
        foreach (var h in windows)
        {
            var ex = (long)GetWindowLongPtr(h, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) == 0 || (ex & WS_EX_APPWINDOW) != 0)
                SetWindowLongPtr(h, GWL_EXSTYLE, (nint)((ex & ~WS_EX_APPWINDOW) | WS_EX_TOOLWINDOW));
            try { Taskbar?.DeleteTab(h); } catch (COMException) { }
        }
    }

    private static readonly ITaskbarList? Taskbar = CreateTaskbar();

    private static ITaskbarList? CreateTaskbar()
    {
        try
        {
            var t = (ITaskbarList?)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090"))!);
            t?.HrInit();
            return t;
        }
        catch (Exception) { return null; }
    }

    [ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList
    {
        void HrInit();
        void AddTab(nint hwnd);
        void DeleteTab(nint hwnd);
        void ActivateTab(nint hwnd);
        void SetActiveAlt(nint hwnd);
    }

    /// <summary>Makes <paramref name="child"/> a borderless child of <paramref name="parent"/>.</summary>
    public static void Embed(nint child, nint parent, int width, int height)
    {
        SetWindowLongPtr(child, GWL_STYLE, (nint)(WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS | WS_CLIPCHILDREN));
        var ex = (long)GetWindowLongPtr(child, GWL_EXSTYLE);
        SetWindowLongPtr(child, GWL_EXSTYLE, (nint)((ex & ~WS_EX_APPWINDOW) | WS_EX_TOOLWINDOW));
        SetParent(child, parent);
        SetWindowPos(child, 0, 0, 0, width, height, SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
    }

    public static void Resize(nint child, int width, int height) =>
        SetWindowPos(child, 0, 0, 0, width, height, SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>Puts the embedded window at a spot inside its host (the rest of the host shows black).</summary>
    public static void Place(nint child, int x, int y, int width, int height) =>
        SetWindowPos(child, 0, x, y, Math.Max(width, 1), Math.Max(height, 1), SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>Gives keyboard focus to the game window (so keyboard play works too).</summary>
    public static void Focus(nint window)
    {
        if (window != 0) SetFocus(window);
    }

    public static bool Exists(nint window) => window != 0 && IsWindow(window);

    /// <summary>Asks a window to close, like its close button: the program saves and exits.</summary>
    public static bool Close(nint window) => window != 0 && IsWindow(window) && PostMessage(window, 0x0010 /* WM_CLOSE */, 0, 0);

    /// <summary>A plain child window to hold the emulator's window.</summary>
    private const int SS_BLACKRECT = 0x4; // the host shows black around the game

    public static nint CreateHost(nint parent) =>
        CreateWindowExW(0, "STATIC", "", (uint)(WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | SS_BLACKRECT), 0, 0, 1, 1, parent, 0, 0, 0);

    public static void Destroy(nint window)
    {
        if (window != 0) DestroyWindow(window);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    private delegate bool EnumProc(nint hwnd, nint lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, nint lParam);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindow(nint hwnd);
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint hwnd, uint cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint hwnd, out Rect rect);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint hwnd, int index);
    [LibraryImport("user32.dll")] private static partial nint SetParent(nint child, nint parent);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] private static partial nint SetFocus(nint hwnd);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string className, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
}
