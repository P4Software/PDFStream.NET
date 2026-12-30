using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PDFStream.NET.Diagnostics;

namespace PDFStream.NET.Engine;

/// <summary>
/// The few GDI functions (<c>wingdi.h</c>, gdi32.dll) needed to place a page on a device context: moving its origin
/// before PDFium draws on it, and putting a picture on exact device pixels.
/// </summary>
internal static class GdiNative
{
    /// <summary>COLORONCOLOR: every source pixel is repeated or left out, never blended with its neighbours.</summary>
    private const int ColorOnColor = 3;

    /// <summary>DIB_RGB_COLORS: the bitmap has no palette of the device context's.</summary>
    private const uint RgbColors = 0;

    /// <summary>SRCCOPY: the picture replaces what is there.</summary>
    private const uint SourceCopy = 0x00CC0020;

    /// <summary>
    /// Runs <paramref name="draw"/> with the origin of the device context moved to <paramref name="origin"/>, and puts
    /// the device context back into the state it was found in, whatever the drawing did to it.
    /// </summary>
    /// <param name="hdc">The device context.</param>
    /// <param name="origin">The device pixel, counted from the present origin, that becomes (0, 0).</param>
    /// <param name="draw">Draws, and says whether it could.</param>
    /// <param name="failure">The Windows function with which the device context refused to be prepared; otherwise
    /// <see langword="null"/>.</param>
    /// <returns>What <paramref name="draw"/> returned, or <see langword="false"/> when the device context refused to be
    /// prepared; nothing was drawn then.</returns>
    public static bool WithOrigin(IntPtr hdc, Point origin, Func<bool> draw, out WindowsCallFailure? failure)
    {
        failure = null;
        int saved = SaveDC(hdc);
        if (saved == 0)
        {
            failure = new WindowsCallFailure(nameof(SaveDC), Marshal.GetLastPInvokeError());
            return false;
        }

        try
        {
            if (!OffsetViewportOrgEx(hdc, origin.X, origin.Y, IntPtr.Zero))
            {
                failure = new WindowsCallFailure(nameof(OffsetViewportOrgEx), Marshal.GetLastPInvokeError());
                return false;
            }

            return draw();
        }
        finally
        {
            RestoreDC(hdc, saved);
        }
    }

    /// <summary>
    /// Puts a picture on the device context, stretched to exactly <paramref name="destination"/>. When that is a whole
    /// multiple of the picture's size, every pixel of the picture becomes a block of equal device pixels, so pictures
    /// put side by side join without a gap or a blended edge.
    /// </summary>
    /// <param name="hdc">The device context.</param>
    /// <param name="picture">A 32-bit picture without see-through pixels (their alpha is not looked at).</param>
    /// <param name="destination">Where it goes, in device pixels.</param>
    /// <param name="report">The report of the job, or <see langword="null"/> when nobody listens to its events.</param>
    /// <exception cref="InvalidOperationException">The device context did not take the picture.</exception>
    public static void DrawPicture(IntPtr hdc, Bitmap picture, Rectangle destination, JobReport? report = null)
    {
        BitmapData pixels = picture.LockBits(new Rectangle(Point.Empty, picture.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int previousMode = SetStretchBltMode(hdc, ColorOnColor);
        try
        {
            // A negative height says that the first row in memory is the top one.
            var header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = pixels.Width,
                Height = -pixels.Height,
                Planes = 1,
                BitCount = 32,
            };
            int rows = StretchDIBits(
                hdc,
                destination.X,
                destination.Y,
                destination.Width,
                destination.Height,
                0,
                0,
                pixels.Width,
                pixels.Height,
                pixels.Scan0,
                in header,
                RgbColors,
                SourceCopy);

            // 0 means that nothing was drawn, and GDI_ERROR is -1. Going on would print a sheet with a hole in it.
            if (rows is 0 or -1)
            {
                int errorCode = Marshal.GetLastPInvokeError();
                report?.WindowsCallFailed(new WindowsCallFailure(nameof(StretchDIBits), errorCode));
                throw new InvalidOperationException($"The device context did not accept a picture of {pixels.Width} x {pixels.Height} pixels (Windows error {errorCode}).");
            }
        }
        finally
        {
            if (previousMode != 0)
            {
                SetStretchBltMode(hdc, previousMode);
            }

            picture.UnlockBits(pixels);
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int SaveDC(IntPtr hdc);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern bool RestoreDC(IntPtr hdc, int saved);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool OffsetViewportOrgEx(IntPtr hdc, int x, int y, IntPtr previous);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int StretchDIBits(
        IntPtr hdc,
        int destinationX,
        int destinationY,
        int destinationWidth,
        int destinationHeight,
        int sourceX,
        int sourceY,
        int sourceWidth,
        int sourceHeight,
        IntPtr bits,
        in BitmapInfoHeader info,
        uint usage,
        uint operation);

    /// <summary>BITMAPINFOHEADER, for an uncompressed bitmap without a colour table.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int PixelsPerMetreX;
        public int PixelsPerMetreY;
        public uint ColoursUsed;
        public uint ColoursImportant;
    }
}
