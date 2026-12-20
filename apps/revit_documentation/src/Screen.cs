using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GordiumDocs;

/// <summary>Revit's own window as a picture, plan and pane together (trial runs).</summary>
internal static class Screen
{
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box box);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint on, uint how);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint what);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint what);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);

    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint a, nint b);
    internal static void Wake(nint window) => PostMessage(window, 0, 0, 0);

    internal static void Shot(nint window, string file)
    {
        GetWindowRect(window, out var r);
        var screen = GetDC(0);
        var dc = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, r.Right - r.Left, r.Bottom - r.Top);
        var was = SelectObject(dc, bitmap);
        try
        {
            if (!PrintWindow(window, dc, 2))                             // 2: what the graphics card drew too
                throw new InvalidOperationException("Revit's window gave no picture");
            SelectObject(dc, was);
            var picture = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0)) } };
            using var f = File.Create(file);
            png.Save(f);
        }
        finally
        {
            DeleteDC(dc);
            DeleteObject(bitmap);
            ReleaseDC(0, screen);
        }
    }
}
