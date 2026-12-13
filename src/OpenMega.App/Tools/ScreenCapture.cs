using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace OpenMega.App.Tools;

/// <summary>Copies real on-screen pixels (Windows GDI) into a PNG. Used by --screenshot for UI checks.</summary>
public static class ScreenCapture
{
    public static void SaveRegion(PixelPoint origin, PixelSize size, string path) => Save(size, path, (mem, screen) =>
        BitBlt(mem, 0, 0, size.Width, size.Height, screen, origin.X, origin.Y, 0x00CC0020 | 0x40000000));

    /// <summary>
    /// A window as Windows composes it, child windows included (an embedded emulator, say), even when it's
    /// off-screen: what someone would see if it were on screen.
    /// </summary>
    public static void SaveWindow(IntPtr hwnd, PixelSize size, string path) => Save(size, path, (mem, _) =>
        PrintWindow(hwnd, mem, 3 /* PW_CLIENTONLY | PW_RENDERFULLCONTENT */));

    private static void Save(PixelSize size, string path, Action<IntPtr, IntPtr> draw)
    {
        var screen = GetDC(IntPtr.Zero);
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, size.Width, size.Height);
        var old = SelectObject(mem, bmp);
        try
        {
            draw(mem, screen);
            var info = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = size.Width, biHeight = -size.Height, biPlanes = 1, biBitCount = 32,
            };
            var pixels = new byte[size.Width * size.Height * 4];
            GetDIBits(mem, bmp, 0, (uint)size.Height, pixels, ref info, 0);

            using var wb = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (var fb = wb.Lock())
            {
                for (var y = 0; y < size.Height; y++)
                    Marshal.Copy(pixels, y * size.Width * 4, fb.Address + y * fb.RowBytes, size.Width * 4);
            }
            wb.Save(path);
        }
        finally
        {
            SelectObject(mem, old);
            DeleteObject(bmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
}
