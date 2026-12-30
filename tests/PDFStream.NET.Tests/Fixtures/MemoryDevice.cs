using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Xunit;

namespace PDFStream.NET.Tests.Fixtures;

/// <summary>
/// A memory device context with a white bitmap in it: a sheet of paper for GDI drawing. The device context of
/// <see cref="Graphics.GetHdc"/> on a bitmap will not do for pages PDFium blends with the paper, because GDI+ hands out
/// a nearly black buffer there.
/// </summary>
internal sealed class MemoryDevice : IDisposable
{
    private readonly IntPtr _bitmap;
    private readonly IntPtr _previous;

    public MemoryDevice(int width, int height)
    {
        using var white = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(white))
        {
            graphics.Clear(Color.White);
        }

        _bitmap = white.GetHbitmap();
        Hdc = CreateCompatibleDC(IntPtr.Zero);
        _previous = SelectObject(Hdc, _bitmap);
        Assert.NotEqual(IntPtr.Zero, _previous);
    }

    /// <summary>The device context to draw on.</summary>
    public IntPtr Hdc { get; }

    /// <summary>Everything about the device context that drawing on it could leave changed.</summary>
    public string State()
    {
        var points = new Point[4];
        GetViewportOrgEx(Hdc, out points[0]);
        GetWindowOrgEx(Hdc, out points[1]);
        GetViewportExtEx(Hdc, out points[2]);
        GetWindowExtEx(Hdc, out points[3]);
        int clip = GetClipBox(Hdc, out Rectangle box);
        string objects = string.Join(",", new uint[] { 1, 2, 5, 6, 7 }.Select(kind => GetCurrentObject(Hdc, kind)));
        return $"{string.Join(" ", points)} clip {clip} {box} objects {objects} map {GetMapMode(Hdc)} graphics {GetGraphicsMode(Hdc)} stretch {GetStretchBltMode(Hdc)} "
            + $"fill {GetPolyFillMode(Hdc)} text {GetTextColor(Hdc)} {GetTextAlign(Hdc)} back {GetBkMode(Hdc)} {GetBkColor(Hdc)} operation {GetROP2(Hdc)}";
    }

    /// <summary>Moves the origin, as a caller that has already set the device context up would.</summary>
    public void SetOrigin(int x, int y) => SetViewportOrgEx(Hdc, x, y, IntPtr.Zero);

    /// <summary>The pixels as 0xRRGGBB, row by row.</summary>
    public int[] Read()
    {
        SelectObject(Hdc, _previous);
        try
        {
            using Bitmap copy = Image.FromHbitmap(_bitmap);
            return Pixels.Read(copy);
        }
        finally
        {
            SelectObject(Hdc, _bitmap);
        }
    }

    public void Dispose()
    {
        SelectObject(Hdc, _previous);
        DeleteDC(Hdc);
        DeleteObject(_bitmap);
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern bool SetViewportOrgEx(IntPtr hdc, int x, int y, IntPtr previous);

    [DllImport("gdi32.dll")]
    private static extern bool GetViewportOrgEx(IntPtr hdc, out Point point);

    [DllImport("gdi32.dll")]
    private static extern bool GetWindowOrgEx(IntPtr hdc, out Point point);

    [DllImport("gdi32.dll")]
    private static extern bool GetViewportExtEx(IntPtr hdc, out Point size);

    [DllImport("gdi32.dll")]
    private static extern bool GetWindowExtEx(IntPtr hdc, out Point size);

    [DllImport("gdi32.dll")]
    private static extern int GetClipBox(IntPtr hdc, out Rectangle box);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetCurrentObject(IntPtr hdc, uint kind);

    [DllImport("gdi32.dll")]
    private static extern int GetMapMode(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetGraphicsMode(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetStretchBltMode(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetPolyFillMode(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern uint GetTextColor(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern uint GetTextAlign(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetBkMode(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern uint GetBkColor(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetROP2(IntPtr hdc);
}
