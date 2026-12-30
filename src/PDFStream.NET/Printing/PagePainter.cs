using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;

namespace PDFStream.NET.Printing;

/// <summary>
/// Puts one PDF page on one printer sheet. First it decides where the page goes, how large it is and
/// whether it is turned (<see cref="ComputeDestination"/>, pure layout math). Then it draws the page:
/// straight onto the printer's device context, or, when the driver refuses that or the page is far larger than the
/// sheet, as pictures of the part that can be printed.
/// </summary>
/// <remarks>
/// <para>
/// Units: page sizes are in points (1/72 inch), as PDF measures them. Printable areas and destinations
/// are in hundredths of an inch, as the Windows print system measures them. Device rectangles are in
/// printer pixels. All PDFium work goes through <see cref="IPdfDocument"/>, which holds the engine lock.
/// </para>
/// <para>
/// Memory. What a page costs here is bounded by the sheet and the printer, not by the size the PDF gives the page.
/// Straight on the device context, PDFium needs up to <see cref="MaxDirectBytesPerPixel"/> bytes for every device pixel
/// the page covers, inside the sheet or not: it draws a page with an image mask, or with a blend mode other than Normal
/// and Multiply, into a bitmap of the page's size and makes a second one for the printer (read in fpdf_view.cpp and
/// measured, PDFium 162.0.8244). So only a page of at most <see cref="MaxDirectAreaFactor"/> times the printable area
/// goes that way, which makes the worst case 12 bytes for every device pixel of the printable area: about 420 MB for A4
/// at 600 dpi and 1.7 GB at 1200 dpi (8 bytes, 280 MB and 1.1 GB, for a page that fits the sheet). As pictures, a page
/// costs one band at a time, at most <see cref="MaxBandBytes"/>, whatever its size and the sheet's.
/// Such a page needs about twice that for a moment, because GDI records the picture as well, and when it is not there
/// the sheet stays blank without an error. So for a page that can take that way the engine first checks that the memory
/// can be had (<see cref="DrawingMemory"/>), and if not the page is drawn as pictures. That leaves only a race: another
/// thread of the program can take the memory between the check and PDFium's own allocation.
/// What the content itself needs comes on top, on either path: PDFium decodes the images it draws, and holds one more
/// bitmap, no larger than the visible part, for every level of nested transparency groups.
/// </para>
/// </remarks>
internal static class PagePainter
{
    /// <summary>
    /// The resolution, in dots per inch on paper, that pictures of a page are rendered at, or a little more: the
    /// printer's own resolution divided by the largest whole number that keeps it at 300 dpi or above (300 for a printer
    /// of 300, 600 or 1200 dpi, 360 for one of 720 dpi), or the printer's own when it is lower. 300 dpi keeps text and
    /// barcodes sharp on paper, and a whole number of device pixels per picture pixel lets the bands of a page join
    /// exactly. Only a page of about 200 inches or more can be rendered more coarsely
    /// (<see cref="MaxCellsFromBand"/>).
    /// </summary>
    internal const int PictureDpi = 300;

    /// <summary>
    /// The most memory one band of a page may take as a 32-bit bitmap: 16 MB. A 32-bit process still finds that much in
    /// one block when it is short of memory, and an A4 or US Letter page needs only three bands at 300 dpi. More bands
    /// would cost time, because PDFium goes through the whole page for each one.
    /// </summary>
    internal const long MaxBandBytes = 16L * 1024 * 1024;

    /// <summary>
    /// How many times the printable area a page may cover, as placed, and still be drawn straight onto the device
    /// context. A page of the paper's own size is only a little larger than the printable area (1.25 times with margins
    /// of half an inch on A4 or US Letter), and US Legal at actual size on US Letter paper is 1.4 times with quarter-inch
    /// margins, so ordinary printing never gets here. The next paper size up is twice the area. PDFium's memory grows
    /// with this factor, and a 32-bit process has little to spare.
    /// </summary>
    internal const double MaxDirectAreaFactor = 1.5;

    /// <summary>
    /// What PDFium's own drawing on a printer costs at most, in bytes for every device pixel the page covers: two 32-bit
    /// bitmaps.
    /// </summary>
    internal const int MaxDirectBytesPerPixel = 8;

    /// <summary>
    /// How far from a band, in picture pixels, any part of the page may lie. PDFium moves every point of a path that is
    /// more than 32,000 pixels away from the bitmap's corner to that distance, so a long slanted line would be drawn in
    /// another place (measured with PDFium 162.0.8244: right at 32,000, wrong at 32,100). A page of 200 inches, the most
    /// the PDF format allows for, still fits at 300 dpi on A4 or US Letter paper; when a page does not, it gets larger
    /// picture pixels instead of misplaced lines.
    /// </summary>
    internal const int MaxCellsFromBand = 31_900;

    /// <summary>Bytes per pixel of the pictures.</summary>
    private const int PictureBytesPerPixel = 4;

    /// <summary>Hundredths of an inch per point (a point is 1/72 inch).</summary>
    private const double HundredthsPerPoint = 100.0 / 72.0;

    /// <summary>
    /// How much bigger the turned page must come out before it is turned. Without this margin, rounding
    /// noise could turn a page whose two orientations fit equally well, such as a square page.
    /// </summary>
    private const double TurnGainThreshold = 1e-6;

    /// <summary>
    /// The largest device coordinate passed on. It keeps the arithmetic for a huge page printed at
    /// actual size, its width and height included, clear of integer overflow; everything beyond the sheet is cut off
    /// anyway. At 1200 dpi it is a page of about 14 miles.
    /// </summary>
    private const double MaxDeviceCoordinate = 1 << 29;

    /// <summary>
    /// Works out where a page goes on the sheet. Fit to page scales the page to the largest size that
    /// fits the printable area while keeping its proportions, and centres it. Actual size keeps the
    /// page at 100% and centres it, so a page larger than the area loses the same amount on each side.
    /// In both modes a page is turned a quarter onto the sheet (landscape onto portrait or the reverse)
    /// when that makes it larger (fit) or keeps more of it on the paper (actual size).
    /// </summary>
    /// <param name="pageSizePoints">The page size as displayed, in points (any /Rotate already applied).</param>
    /// <param name="printableArea">The part of the sheet the printer can reach, in hundredths of an inch.</param>
    /// <param name="scale">Fit to page or actual size.</param>
    /// <param name="rotate"><see langword="true"/> when the page must be drawn turned a quarter. The
    /// returned rectangle is then the turned page's footprint (its width comes from the page height).</param>
    /// <returns>The rectangle the page fills on the sheet, in hundredths of an inch. With actual size it
    /// may reach beyond the printable area.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The page or the area has no positive, finite size,
    /// or <paramref name="scale"/> is not a known mode.</exception>
    internal static RectangleF ComputeDestination(SizeF pageSizePoints, RectangleF printableArea, ScaleMode scale, out bool rotate)
    {
        RequireUsableSize(pageSizePoints.Width, pageSizePoints.Height, nameof(pageSizePoints));
        RequireUsableSize(printableArea.Width, printableArea.Height, nameof(printableArea));

        // Doubles throughout: a 200-inch page at actual size is 20000 hundredths of an inch, where
        // single-precision rounding would already show in the position.
        double pageWidth = pageSizePoints.Width;
        double pageHeight = pageSizePoints.Height;
        double areaWidth = printableArea.Width;
        double areaHeight = printableArea.Height;
        double width;
        double height;

        switch (scale)
        {
            case ScaleMode.FitToPage:
                // Units cancel out here: only the proportions of the page and the area matter.
                double upright = Math.Min(areaWidth / pageWidth, areaHeight / pageHeight);
                double turned = Math.Min(areaWidth / pageHeight, areaHeight / pageWidth);
                rotate = turned > upright * (1 + TurnGainThreshold);
                double factor = rotate ? turned : upright;
                width = (rotate ? pageHeight : pageWidth) * factor;
                height = (rotate ? pageWidth : pageHeight) * factor;
                break;

            case ScaleMode.ActualSize:
                double naturalWidth = pageWidth * HundredthsPerPoint;
                double naturalHeight = pageHeight * HundredthsPerPoint;

                // Compare how much of the page lands inside the printable area each way round.
                double uprightVisible = Math.Min(naturalWidth, areaWidth) * Math.Min(naturalHeight, areaHeight);
                double turnedVisible = Math.Min(naturalHeight, areaWidth) * Math.Min(naturalWidth, areaHeight);
                rotate = turnedVisible > uprightVisible * (1 + TurnGainThreshold);
                width = rotate ? naturalHeight : naturalWidth;
                height = rotate ? naturalWidth : naturalHeight;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(scale), scale, "Unknown scale mode.");
        }

        double x = printableArea.X + ((areaWidth - width) / 2);
        double y = printableArea.Y + ((areaHeight - height) / 2);
        return new RectangleF((float)x, (float)y, (float)width, (float)height);
    }

    /// <summary>
    /// Switches a sheet's <see cref="Graphics"/> to hundredths of an inch, the unit this class lays
    /// pages out in, and returns the printable area in that unit.
    /// </summary>
    /// <remarks>
    /// A printer Graphics already measures in hundredths of an inch (its "display" unit), but a bitmap
    /// Graphics measures in pixels; setting the unit explicitly makes both behave the same. The visible
    /// clip bounds of a printer Graphics are the printable area: the part of the sheet the printer can
    /// reach, with the origin at its top-left corner.
    /// </remarks>
    /// <param name="graphics">The sheet to prepare.</param>
    /// <returns>The printable area, in hundredths of an inch.</returns>
    internal static RectangleF PrepareSheet(Graphics graphics)
    {
        graphics.PageUnit = GraphicsUnit.Inch;
        graphics.PageScale = 0.01f;
        return graphics.VisibleClipBounds;
    }

    /// <summary>
    /// Draws one page onto a sheet, laid out by <see cref="ComputeDestination"/>. The page goes straight
    /// onto the sheet's device context, which keeps vector content sharp and spool files small. If the
    /// engine reports that it could not draw there (the device context refused, or the memory the page may need is not
    /// there), or if the page as placed is far larger than the
    /// printable area (<see cref="MaxDirectAreaFactor"/>), the part of it inside the printable area is rendered as
    /// pictures at about <see cref="PictureDpi"/> dpi and those are drawn instead.
    /// </summary>
    /// <param name="doc">The open document.</param>
    /// <param name="pageIndex">Zero-based index of the page to draw.</param>
    /// <param name="g">The sheet, prepared with <see cref="PrepareSheet"/> (hundredths of an inch).</param>
    /// <param name="printableArea">The printable area, as <see cref="PrepareSheet"/> returned it.</param>
    /// <param name="scale">Fit to page or actual size.</param>
    /// <param name="report">The report of the job, in which the page is counted, or <see langword="null"/> when nobody
    /// listens to its events.</param>
    /// <exception cref="PageTooLargeException">The page had to be drawn as pictures, and there was no memory for even one
    /// band of it.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The page or the area has no usable size.</exception>
    /// <exception cref="InvalidOperationException">The engine could not draw the page either way, or the device context
    /// did not take the pictures.</exception>
    /// <exception cref="PageContentChangedException">The page could show another page's form field values, or its own
    /// more than once, so it was not drawn. Passed on from either path, because a bitmap would show the same.</exception>
    internal static void Paint(IPdfDocument doc, int pageIndex, Graphics g, RectangleF printableArea, ScaleMode scale, JobReport? report = null)
    {
        long started = report is { Events.WantsPages: true } ? Stopwatch.GetTimestamp() : 0;
        SizeF pageSize = doc.GetPageSizePoints(pageIndex);
        RectangleF destination = ComputeDestination(pageSize, printableArea, scale, out bool rotate);
        int quarterTurns = rotate ? QuarterTurnsOnto(printableArea) : 0;
        Rectangle page = ToDevicePixels(g, destination);
        Rectangle area = ToDevicePixels(g, printableArea);
        PicturePlan plan = PlanPictures(page, area, g.DpiX, g.DpiY);

        PictureReason whyPictures;
        int bands = 0;
        IntPtr hdc = g.GetHdc();
        try
        {
            whyPictures = IsFarLargerThan(page, area)
                ? PictureReason.PageFarLargerThanSheet
                : TryPaintOnDeviceContext(doc, pageIndex, hdc, page, quarterTurns);
            if (whyPictures != PictureReason.None)
            {
                bands = PaintAsPictures(doc, pageIndex, hdc, plan, quarterTurns, MaxBandBytes, report);
            }
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }

        if (report is not null)
        {
            Count(report, pageIndex, whyPictures, bands, page.Size, started);
        }
    }

    /// <summary>Counts a page that is on its sheet, and raises the event about it when somebody wants it.</summary>
    /// <param name="report">The report of the job.</param>
    /// <param name="pageIndex">Zero-based index of the page.</param>
    /// <param name="whyPictures">Why the page went as pictures, if it did.</param>
    /// <param name="bands">The number of pictures.</param>
    /// <param name="size">The size of the page as placed, in device pixels.</param>
    /// <param name="started">The time stamp from before the page, or 0 when it was not taken.</param>
    private static void Count(JobReport report, int pageIndex, PictureReason whyPictures, int bands, Size size, long started)
    {
        if (whyPictures == PictureReason.None)
        {
            report.PagesAsCommands++;
        }
        else
        {
            report.PagesAsPictures++;
        }

        if (started != 0)
        {
            report.PagePainted(pageIndex, whyPictures, bands, size, Stopwatch.GetElapsedTime(started));
        }
    }

    /// <summary>
    /// Whether a page, as placed, covers more than <see cref="MaxDirectAreaFactor"/> times the printable area, so that it
    /// must not be handed to PDFium's own device-context drawing. Both are in device pixels, because those are what
    /// PDFium allocates memory for. Never true for a page fitted to the area.
    /// </summary>
    internal static bool IsFarLargerThan(Rectangle page, Rectangle area) =>
        (double)page.Width * page.Height > MaxDirectAreaFactor * area.Width * area.Height;

    /// <summary>
    /// Which way a page is turned when it is turned. This is a chosen convention, applied the same way
    /// to every page: a landscape page on a portrait sheet turns counter-clockwise (3), so its top edge
    /// runs along the left edge of the sheet; a portrait page on a landscape sheet turns clockwise (1).
    /// Either direction prints the same content; the choice only decides which edge the top faces.
    /// </summary>
    private static int QuarterTurnsOnto(RectangleF printableArea) =>
        printableArea.Width > printableArea.Height ? 1 : 3;

    /// <summary>
    /// Draws the page straight onto the device context. Returns <see cref="PictureReason.None"/> when that worked, and
    /// the reason when the engine reports that the device context refused the drawing or that the memory for it is not
    /// there, so the caller can fall back to pictures.
    /// </summary>
    private static PictureReason TryPaintOnDeviceContext(IPdfDocument doc, int pageIndex, IntPtr hdc, Rectangle page, int quarterTurns)
    {
        try
        {
            doc.RenderToDeviceContext(pageIndex, hdc, page, forPrinting: true, quarterTurns);
            return PictureReason.None;
        }
        catch (NoDrawingMemoryException)
        {
            return PictureReason.NoMemoryForBitmaps;
        }
        catch (InvalidOperationException ex) when (ex is not ObjectDisposedException)
        {
            // The engine's documented signal that it could not draw on this device context. A disposed
            // document is a different problem that a bitmap cannot solve, so it is not caught.
            return PictureReason.DeviceContextRefused;
        }
    }

    /// <summary>
    /// How the visible part of a page is drawn as pictures. The page is laid out on a grid of cells that starts at its
    /// top-left corner; a cell is one picture pixel and covers <paramref name="CellWidth"/> x <paramref name="CellHeight"/>
    /// device pixels.
    /// </summary>
    /// <param name="Origin">The page's top-left corner, in device pixels.</param>
    /// <param name="PageCells">The size of the whole page in cells.</param>
    /// <param name="Visible">The cells that lie, wholly or partly, inside the printable area.</param>
    /// <param name="CellWidth">Device pixels per cell, across.</param>
    /// <param name="CellHeight">Device pixels per cell, down.</param>
    internal readonly record struct PicturePlan(Point Origin, Size PageCells, Rectangle Visible, int CellWidth, int CellHeight);

    /// <summary>Works out the grid for drawing a page as pictures, and which part of it is visible. Pure arithmetic.</summary>
    /// <remarks>
    /// The page is as wide and as high as a whole number of cells, so it can come out up to half a cell (1/600 inch)
    /// larger or smaller than laid out; its content is stretched to that, not cut. The device clips what the outermost
    /// cells reach beyond the printable area.
    /// </remarks>
    /// <param name="page">Where the page goes, in device pixels.</param>
    /// <param name="area">The printable area, in device pixels.</param>
    /// <param name="dpiX">The printer's horizontal resolution.</param>
    /// <param name="dpiY">The printer's vertical resolution, which can be another.</param>
    internal static PicturePlan PlanPictures(Rectangle page, Rectangle area, float dpiX, float dpiY)
    {
        (int cellWidth, int cellsAcross, int left, int right) = PlanAxis(page.Left, page.Right, area.Left, area.Right, dpiX);
        (int cellHeight, int cellsDown, int top, int bottom) = PlanAxis(page.Top, page.Bottom, area.Top, area.Bottom, dpiY);
        return new PicturePlan(page.Location, new Size(cellsAcross, cellsDown), Rectangle.FromLTRB(left, top, right, bottom), cellWidth, cellHeight);
    }

    /// <summary>One direction of <see cref="PlanPictures"/>: device pixels per cell, cells in the page, and the first and
    /// one past the last visible cell (always at least one).</summary>
    private static (int Cell, int Cells, int First, int End) PlanAxis(int pageStart, int pageEnd, int areaStart, int areaEnd, float dpi)
    {
        int visibleStart = Math.Max(pageStart, areaStart);
        int visibleEnd = Math.Min(pageEnd, areaEnd);
        int farthest = Math.Max(visibleEnd - pageStart, pageEnd - visibleStart);
        int cell = Math.Max(1, Math.Max((int)Math.Round(dpi) / PictureDpi, (int)Math.Ceiling(farthest / (double)MaxCellsFromBand)));
        int cells = Math.Max(1, (int)Math.Round((pageEnd - pageStart) / (double)cell, MidpointRounding.AwayFromZero));
        int first = Math.Clamp((visibleStart - pageStart) / cell, 0, cells - 1);
        int end = Math.Clamp((int)Math.Ceiling((visibleEnd - pageStart) / (double)cell), first + 1, cells);
        return (cell, cells, first, end);
    }

    /// <summary>
    /// Renders the visible part of the page in horizontal bands and puts each on the device context before the next one
    /// is made. Every band covers whole device pixels and starts where the one before ended.
    /// </summary>
    /// <param name="doc">The open document.</param>
    /// <param name="pageIndex">Zero-based index of the page.</param>
    /// <param name="hdc">The sheet's device context.</param>
    /// <param name="plan">The grid, from <see cref="PlanPictures"/>.</param>
    /// <param name="quarterTurns">Extra clockwise quarter turns.</param>
    /// <param name="maxBandBytes">The most memory a band may take; a band has at least one row of cells.</param>
    /// <param name="report">The report of the job, or <see langword="null"/> when nobody listens to its events.</param>
    /// <returns>The number of bands.</returns>
    internal static int PaintAsPictures(IPdfDocument doc, int pageIndex, IntPtr hdc, PicturePlan plan, int quarterTurns, long maxBandBytes, JobReport? report = null)
    {
        int bands = 0;
        Rectangle visible = plan.Visible;
        int rowsPerBand = (int)Math.Clamp(maxBandBytes / ((long)visible.Width * PictureBytesPerPixel), 1, visible.Height);
        for (int top = visible.Top; top < visible.Bottom; top += rowsPerBand)
        {
            var cells = new Rectangle(visible.Left, top, visible.Width, Math.Min(rowsPerBand, visible.Bottom - top));
            var pixels = new Rectangle(
                plan.Origin.X + (cells.X * plan.CellWidth),
                plan.Origin.Y + (cells.Y * plan.CellHeight),
                cells.Width * plan.CellWidth,
                cells.Height * plan.CellHeight);
            using Bitmap band = RenderBand(doc, pageIndex, plan.PageCells, cells, quarterTurns);
            GdiNative.DrawPicture(hdc, band, pixels, report);
            bands++;
        }

        return bands;
    }

    private static Bitmap RenderBand(IPdfDocument doc, int pageIndex, Size pageCells, Rectangle cells, int quarterTurns)
    {
        try
        {
            return doc.RenderRegion(pageIndex, pageCells, cells, quarterTurns);
        }
        catch (Exception ex) when (ex is (ArgumentException and not ArgumentOutOfRangeException) or OutOfMemoryException)
        {
            // How missing memory shows up: GDI+ refuses to create the bitmap ("Parameter is not valid", an
            // ArgumentException) or memory runs out, notably in 32-bit processes. An argument out of range is not
            // about memory: it would be a mistake in this class and has to show as one.
            throw new PageTooLargeException(pageIndex, ex);
        }
    }

    /// <summary>
    /// Converts a rectangle from the sheet's units to device pixels, the coordinates of the device
    /// context behind the Graphics. The Graphics' own transforms do the conversion, so the unit, the
    /// resolution and any origin shift are all taken into account.
    /// </summary>
    private static Rectangle ToDevicePixels(Graphics g, RectangleF rectangle)
    {
        PointF[] corners = [new(rectangle.Left, rectangle.Top), new(rectangle.Right, rectangle.Bottom)];
        g.TransformPoints(CoordinateSpace.Device, CoordinateSpace.World, corners);

        int left = RoundToDevice(corners[0].X);
        int top = RoundToDevice(corners[0].Y);
        int right = RoundToDevice(corners[1].X);
        int bottom = RoundToDevice(corners[1].Y);

        // Never less than one pixel: the engine refuses an empty rectangle, and a page that small prints
        // as a dot either way.
        return Rectangle.FromLTRB(left, top, Math.Max(right, left + 1), Math.Max(bottom, top + 1));
    }

    private static int RoundToDevice(float value) =>
        (int)Math.Clamp(Math.Round(value), -MaxDeviceCoordinate, MaxDeviceCoordinate);

    private static void RequireUsableSize(float width, float height, string parameterName)
    {
        // Written so that NaN fails too: every comparison with NaN is false.
        if (!(width > 0 && height > 0 && float.IsFinite(width) && float.IsFinite(height)))
        {
            throw new ArgumentOutOfRangeException(parameterName, $"{width} x {height}", "A positive, finite width and height are required.");
        }
    }

    /// <summary>
    /// Thrown by <see cref="Paint"/> when a page had to be drawn as pictures and there was no memory for one band of
    /// it. It carries the page, so the print job can name it in its message. The size of the page has no part in it any
    /// more: a band is never larger than <see cref="MaxBandBytes"/>.
    /// </summary>
    internal sealed class PageTooLargeException : Exception
    {
        /// <summary>Creates the exception for a page.</summary>
        /// <param name="pageIndex">The zero-based index of the page.</param>
        /// <param name="innerException">The allocation failure behind it.</param>
        internal PageTooLargeException(int pageIndex, Exception innerException)
            : base($"There was not enough memory to render a part of page {pageIndex + 1} as a picture.", innerException)
        {
            PageIndex = pageIndex;
        }

        /// <summary>The zero-based index of the page.</summary>
        public int PageIndex { get; }
    }
}
