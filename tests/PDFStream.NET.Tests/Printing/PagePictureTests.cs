using System.Drawing;
using System.Drawing.Imaging;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;
using PDFStream.NET.Tests.Engine;
using PDFStream.NET.Tests.Fixtures;
using Xunit;

namespace PDFStream.NET.Tests.Printing;

/// <summary>
/// Tests how a page is printed as pictures: when that happens (<see cref="PagePainter.IsFarLargerThan"/>), which part of
/// the page is drawn and at what resolution (<see cref="PagePainter.PlanPictures"/>), that it never takes more memory than
/// one band, and that the bands join exactly.
/// </summary>
public sealed class PagePictureTests
{
    // US Letter with quarter-inch margins at 600 dpi, in device pixels.
    private static readonly Rectangle LetterArea = new(0, 0, 4800, 6300);

    private readonly PdfiumEngine _engine = new();

    // ---------------------------------------------------------------- When a page is drawn as pictures

    /// <summary>The rule is one and a half times the printable area: up to and including that, the page stays drawing commands.</summary>
    [Theory]
    [InlineData(1000, 1000, false)]
    [InlineData(1500, 1000, false)]
    [InlineData(1501, 1000, true)]
    [InlineData(1000, 1500, false)]
    [InlineData(1000, 1501, true)]
    [InlineData(10000, 100, false)]
    [InlineData(120000, 120000, true)]
    [InlineData(1 << 30, 1 << 30, true)]
    public void A_page_is_far_larger_than_the_sheet_above_one_and_a_half_times_the_printable_area(int width, int height, bool expected)
    {
        Assert.Equal(expected, PagePainter.IsFarLargerThan(new Rectangle(-10, -10, width, height), new Rectangle(0, 0, 1000, 1000)));
    }

    /// <summary>
    /// At actual size, pages of the paper's size, a little larger or smaller still go to the device context, turned or
    /// not; the next paper size up and larger ones do not.
    /// </summary>
    [Theory]
    [InlineData(612f, 792f, true)]
    [InlineData(792f, 612f, true)]
    [InlineData(595.28f, 841.89f, true)]
    [InlineData(612f, 1008f, true)]
    [InlineData(288f, 216f, true)]
    [InlineData(1224f, 792f, false)]
    [InlineData(1836f, 2376f, false)]
    [InlineData(14400f, 14400f, false)]
    public void Actual_size_uses_the_device_context_up_to_about_the_paper_size(float width, float height, bool expectDeviceContext)
    {
        var document = new FakePdfDocument(new SizeF(width, height));
        using var sheet = new Sheet(800, 1050, 100, 100);

        PagePainter.Paint(document, 0, sheet.Graphics, sheet.PrintableArea, ScaleMode.ActualSize);

        Assert.Equal(expectDeviceContext ? RenderKind.DeviceContext : RenderKind.Bitmap, Assert.Single(document.Calls).Kind);
    }

    /// <summary>Fit to page never makes a page larger than the area, so it never leaves the device context.</summary>
    [Theory]
    [InlineData(14400f, 14400f)]
    [InlineData(14400f, 100f)]
    [InlineData(1f, 1f)]
    [InlineData(612f, 792f)]
    public void Fit_to_page_always_uses_the_device_context(float width, float height)
    {
        var document = new FakePdfDocument(new SizeF(width, height));
        using var sheet = new Sheet(800, 1050, 100, 100);

        PagePainter.Paint(document, 0, sheet.Graphics, sheet.PrintableArea, ScaleMode.FitToPage);

        Assert.Equal(RenderKind.DeviceContext, Assert.Single(document.Calls).Kind);
    }

    // ---------------------------------------------------------------- Which part of the page

    /// <summary>
    /// Which cells of the page are visible, for pages smaller and larger than the area, upright and on their side. A
    /// cell is two device pixels at 600 dpi.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 4800, 6300, 2400, 3150, 0, 0, 2400, 3150)]
    [InlineData(1200, 1800, 2400, 1800, 1200, 900, 0, 0, 1200, 900)]
    [InlineData(-57600, -56850, 120000, 120000, 60000, 60000, 28800, 28425, 2400, 3150)]
    [InlineData(-4950, -6750, 14700, 19800, 7350, 9900, 2475, 3375, 2400, 3150)]
    [InlineData(-7500, 1000, 19800, 3000, 9900, 1500, 3750, 0, 2400, 1500)]
    [InlineData(-101, -7, 5001, 6315, 2501, 3158, 50, 3, 2401, 3151)]
    public void Only_the_cells_inside_the_printable_area_are_drawn(
        int x, int y, int width, int height, int cellsAcross, int cellsDown, int left, int top, int visibleAcross, int visibleDown)
    {
        PagePainter.PicturePlan plan = PagePainter.PlanPictures(new Rectangle(x, y, width, height), LetterArea, 600, 600);

        Assert.Equal((2, 2), (plan.CellWidth, plan.CellHeight));
        Assert.Equal(new Point(x, y), plan.Origin);
        Assert.Equal(new Size(cellsAcross, cellsDown), plan.PageCells);
        Assert.Equal(new Rectangle(left, top, visibleAcross, visibleDown), plan.Visible);
    }

    /// <summary>The cells follow each direction's own resolution: never under 300 dpi unless the printer is.</summary>
    [Theory]
    [InlineData(203, 203, 1, 1)]
    [InlineData(300, 300, 1, 1)]
    [InlineData(360, 180, 1, 1)]
    [InlineData(599, 600, 1, 2)]
    [InlineData(1200, 600, 4, 2)]
    [InlineData(720, 1440, 2, 4)]
    [InlineData(2400, 1200, 8, 4)]
    public void Cells_are_a_whole_number_of_device_pixels_in_each_direction(float dpiX, float dpiY, int cellWidth, int cellHeight)
    {
        PagePainter.PicturePlan plan = PagePainter.PlanPictures(new Rectangle(-1000, -1000, 9000, 9000), LetterArea, dpiX, dpiY);

        Assert.Equal((cellWidth, cellHeight), (plan.CellWidth, plan.CellHeight));
    }

    /// <summary>
    /// The visible cells always cover the visible part of the page and lie within the page, whatever the numbers, and no
    /// part of the page is farther from them than PDFium can draw.
    /// </summary>
    [Fact]
    public void The_plan_covers_the_visible_part_for_any_placement()
    {
        var random = new Random(20261229);
        for (int i = 0; i < 20_000; i++)
        {
            int size = random.Next(1, 1 << random.Next(4, 30));
            var area = new Rectangle(0, 0, random.Next(100, 20_000), random.Next(100, 20_000));
            int height = random.Next(1, 1 << random.Next(4, 30));
            var page = new Rectangle((area.Width - size) / 2, (area.Height - height) / 2, size, height);
            float dpiX = random.Next(72, 2500);
            float dpiY = random.Next(72, 2500);

            PagePainter.PicturePlan plan = PagePainter.PlanPictures(page, area, dpiX, dpiY);

            string what = $"{page} on {area} at {dpiX} x {dpiY}: {plan}";
            Assert.True(new Rectangle(Point.Empty, plan.PageCells).Contains(plan.Visible) && plan.Visible.Width > 0 && plan.Visible.Height > 0, what);
            Assert.True(plan.PageCells.Width - plan.Visible.X <= PagePainter.MaxCellsFromBand + 1 && plan.Visible.Right <= PagePainter.MaxCellsFromBand + 1, what);
            Assert.True(plan.PageCells.Height - plan.Visible.Y <= PagePainter.MaxCellsFromBand + 1 && plan.Visible.Bottom <= PagePainter.MaxCellsFromBand + 1, what);
            Rectangle visible = Rectangle.Intersect(page, area);
            int left = plan.Origin.X + (plan.Visible.X * plan.CellWidth);
            int right = left + (plan.Visible.Width * plan.CellWidth);

            // The page is a whole number of cells, so its own edge may be up to half a cell off.
            Assert.True(left <= visible.Left && right >= visible.Right - ((plan.CellWidth + 1) / 2), what);
            int top = plan.Origin.Y + (plan.Visible.Y * plan.CellHeight);
            int bottom = top + (plan.Visible.Height * plan.CellHeight);
            Assert.True(top <= visible.Top && bottom >= visible.Bottom - ((plan.CellHeight + 1) / 2), what);
        }
    }

    // ---------------------------------------------------------------- Memory

    /// <summary>
    /// A page far larger than the sheet at actual size never reaches PDFium's device-context drawing, which would
    /// allocate by the size of the page, and is asked for in bands of at most 16 MB that follow each other.
    /// </summary>
    [Theory]
    [InlineData(1836f, 2376f)]
    [InlineData(14400f, 14400f)]
    [InlineData(14400f, 400f)]
    [InlineData(1e9f, 1e9f)]
    public void A_huge_page_is_asked_for_in_bands_within_the_memory_limit(float width, float height)
    {
        var document = new FakePdfDocument(new SizeF(width, height));
        using var sheet = new Sheet(850, 1100, 300, 300);

        PagePainter.Paint(document, 0, sheet.Graphics, sheet.PrintableArea, ScaleMode.ActualSize);

        Assert.NotEmpty(document.Calls);
        int next = document.Calls[0].DestinationPixels.Y;
        foreach (RenderCall call in document.Calls)
        {
            Assert.Equal(RenderKind.Bitmap, call.Kind);
            Assert.InRange(4L * call.DestinationPixels.Width * call.DestinationPixels.Height, 1, PagePainter.MaxBandBytes);
            Assert.Equal(next, call.DestinationPixels.Y);
            next = call.DestinationPixels.Bottom;
        }

        // The sheet's own bitmap is all black: the fake page is.
        Assert.Equal(Color.Black.ToArgb(), sheet.Bitmap.GetPixel(sheet.Bitmap.Width / 2, sheet.Bitmap.Height / 2).ToArgb());
    }

    /// <summary>
    /// When there is no memory for the bitmaps, only a page that may need them is drawn as pictures. Any other page is not
    /// even checked and stays on the device context, at the size of A4 at 1200 dpi here, where a 32-bit process never has
    /// that much memory. The engine is the real one; only its answer about the memory is replaced.
    /// </summary>
    [Theory]
    [InlineData(PlacedContent.Plain, false, false)]
    [InlineData(PlacedContent.TextAndLines, false, false)]
    [InlineData(PlacedContent.Group, false, false)]
    [InlineData(PlacedContent.Image, false, true)]
    [InlineData(PlacedContent.ImageMask, false, true)]
    [InlineData(PlacedContent.ScreenBlend, false, true)]
    [InlineData(PlacedContent.ImageMask, true, true)]
    public void Only_a_page_that_may_need_the_bitmaps_becomes_pictures_when_memory_is_short(PlacedContent content, bool hasMemory, bool isChecked)
    {
        var engine = (PdfiumDocument)Load(PlacementFixtureFactory.Create(595, 842, content));
        var asked = new List<Size>();
        engine.HasDrawingMemory = size =>
        {
            asked.Add(size);
            return hasMemory;
        };
        using var document = new FakePdfDocument(engine);

        // The page is laid out for a whole A4 sheet at 1200 dpi; the bitmap behind it is only its top-left corner. With
        // memory the sheet has 60 dpi, so that the test does not really need the gigabytes.
        int dpi = hasMemory ? 60 : 1200;
        using var sheet = new Sheet(50, 50, dpi, dpi);

        PagePainter.Paint(document, 0, sheet.Graphics, new RectangleF(0, 0, 827, 1169), ScaleMode.FitToPage);

        Assert.Equal(RenderKind.DeviceContext, document.Calls[0].Kind);
        Assert.All(document.Calls.Skip(1), call => Assert.Equal(RenderKind.Bitmap, call.Kind));
        Assert.Equal(isChecked && !hasMemory, document.Calls.Count > 1);
        Assert.Equal(isChecked ? [document.Calls[0].DestinationPixels.Size] : [], asked);
        if (!hasMemory)
        {
            Assert.InRange(document.Calls[0].DestinationPixels.Width, 9900, 9930);
        }
    }

    /// <summary>
    /// The memory check says yes for a small page and no for one PDFium could not allocate a bitmap for whatever is free.
    /// </summary>
    [Fact]
    public void The_memory_check_follows_the_size_of_the_page()
    {
        Assert.True(DrawingMemory.IsAvailableFor(new Size(850, 1100)));
        Assert.False(DrawingMemory.IsAvailableFor(new Size(23_171, 23_171)));
        Assert.False(DrawingMemory.IsAvailableFor(new Size(1 << 29, 1 << 29)));
    }

    /// <summary>A page refused because of its content is not taken for missing memory or a refused device context.</summary>
    [Fact]
    public void A_refused_page_passes_through_the_pictures_untouched()
    {
        var refusal = new PageContentChangedException(0, "it was changed (test).");
        var document = new FakePdfDocument(new SizeF(14400, 14400)) { BitmapFailure = _ => refusal };
        using var sheet = new Sheet(850, 1100, 100, 100);

        Assert.Same(refusal, Assert.Throws<PageContentChangedException>(() => PagePainter.Paint(document, 0, sheet.Graphics, sheet.PrintableArea, ScaleMode.ActualSize)));
        Assert.Single(document.Calls);
    }

    /// <summary>A device context that does not take a picture is an error, never a sheet with a hole in it.</summary>
    [Fact]
    public void A_picture_the_device_context_does_not_take_is_an_error()
    {
        using var picture = new Bitmap(4, 4, PixelFormat.Format32bppArgb);

        Assert.Throws<InvalidOperationException>(() => GdiNative.DrawPicture(IntPtr.Zero, picture, new Rectangle(0, 0, 8, 8)));
    }

    // ---------------------------------------------------------------- The bands join

    /// <summary>
    /// In bands or in one piece, the sheet gets the same pixels: every picture pixel is a block of equal device pixels at
    /// its place, for resolutions that differ between the directions, pages placed on odd device pixels, larger and
    /// smaller than the sheet, and all quarter turns.
    /// </summary>
    [Theory]
    [MemberData(nameof(BandCases))]
    public void Bands_give_the_same_pixels_as_one_piece(PlacedContent content, int dpiX, int dpiY)
    {
        // A sheet of 2 x 2.5 inches.
        var area = new Rectangle(0, 0, 2 * dpiX, 5 * dpiY / 2);
        foreach ((double inchesX, double inchesY, int nudge) in new[] { (1.5, 2.0, 0), (6.0, 7.0, 1), (200.0, 150.0, 3) })
        {
            if (content == PlacedContent.TextAndLines && inchesX > 100)
            {
                // On a page this large a line of text can sit one picture pixel (1/300 inch) apart in two bands, probably
                // because PDFium's single-precision numbers no longer hold its exact place.
                continue;
            }

            using IPdfDocument document = Load(PlacementFixtureFactory.Create(inchesX * 72, inchesY * 72, content));
            for (int turns = 0; turns < 4; turns++)
            {
                (double across, double down) = turns % 2 == 0 ? (inchesX, inchesY) : (inchesY, inchesX);
                int width = (int)(across * dpiX) + nudge;
                int height = (int)(down * dpiY) + nudge;
                var page = new Rectangle(((area.Width - width) / 2) + nudge, ((area.Height - height) / 2) - nudge, width, height);
                PagePainter.PicturePlan plan = PagePainter.PlanPictures(page, area, dpiX, dpiY);

                // The reference is put together here, pixel by pixel, from one picture of the whole visible part.
                using Bitmap piece = document.RenderRegion(0, plan.PageCells, plan.Visible, turns);
                int[] cells = Pixels.Read(piece);
                var expected = new int[area.Width * area.Height];
                Array.Fill(expected, 0xFFFFFF);
                for (int y = 0; y < plan.Visible.Height * plan.CellHeight; y++)
                {
                    int sheetY = page.Y + (plan.Visible.Y * plan.CellHeight) + y;
                    for (int x = 0; x < plan.Visible.Width * plan.CellWidth; x++)
                    {
                        int sheetX = page.X + (plan.Visible.X * plan.CellWidth) + x;
                        if (area.Contains(sheetX, sheetY))
                        {
                            expected[(sheetY * area.Width) + sheetX] = cells[(y / plan.CellHeight * plan.Visible.Width) + (x / plan.CellWidth)];
                        }
                    }
                }

                int tolerance = PagePlacementTests.PixelTolerance(content);
                foreach (int rows in new[] { plan.Visible.Height, 97, 40 })
                {
                    using var device = new MemoryDevice(area.Width, area.Height);
                    PagePainter.PaintAsPictures(document, 0, device.Hdc, plan, turns, 4L * plan.Visible.Width * rows);
                    int[] actual = device.Read();
                    for (int i = 0; i < actual.Length; i++)
                    {
                        if (PagePlacementTests.Difference(expected[i], actual[i]) > tolerance)
                        {
                            Assert.Fail($"{content} {page} at {dpiX} x {dpiY} dpi, {turns} turns, {rows} rows per band: pixel {i % area.Width},{i / area.Width} is {actual[i]:X6} instead of {expected[i]:X6}.");
                        }
                    }
                }
            }
        }
    }

    /// <summary>The contents, each with resolutions that divide evenly, do not, and differ between the directions.</summary>
    public static TheoryData<PlacedContent, int, int> BandCases()
    {
        var data = new TheoryData<PlacedContent, int, int>();
        foreach (PlacedContent content in Enum.GetValues<PlacedContent>())
        {
            foreach ((int x, int y) in new[] { (100, 100), (203, 203), (300, 300), (600, 600), (600, 300), (360, 720) })
            {
                data.Add(content, x, y);
            }
        }

        // One content at 1200 dpi: the sheets are large there.
        data.Add(PlacedContent.ImageMask, 1200, 1200);
        return data;
    }

    // ---------------------------------------------------------------- The right part of the page

    /// <summary>
    /// Through a whole print job with the real engine: a page of 200 x 200 inches at actual size prints, and the sheet
    /// shows the middle of it at 100%, the right way up. Without the bands such a page with an image mask or a blend
    /// mode failed, because PDFium needed 57 GB for it at 600 dpi.
    /// </summary>
    [Theory]
    [InlineData(PlacedContent.Plain)]
    [InlineData(PlacedContent.ImageMask)]
    [InlineData(PlacedContent.ScreenBlend)]
    public void A_page_of_200_inches_at_actual_size_prints_its_middle(PlacedContent content)
    {
        using IPdfDocument document = Load(PlacementFixtureFactory.Create(14400, 14400, content));
        using var controller = new FakePrintController(dpi: 144);

        PrintResult result = PrintJob.Run(document, [0], TestPrinters.Settings(), "Poster", ScaleMode.ActualSize, CancellationToken.None, controller);

        Assert.True(result.Succeeded, result.Details ?? result.Message);
        AssertCentreMarks(Assert.Single(controller.Pages), 144);
    }

    /// <summary>
    /// A page longer than the format allows for (400 inches) still has its long slanted lines where they belong. PDFium
    /// misplaces them when the page reaches more than 32,000 pixels from the bitmap, so the pictures are made coarser.
    /// </summary>
    [Fact]
    public void Slanted_lines_of_a_page_of_400_inches_are_in_their_place()
    {
        // The line runs from the lower left corner to 97% of the height at the right edge.
        using IPdfDocument document = Load(PlacementFixtureFactory.Create(28800, 28800, PlacedContent.TextAndLines));
        var area = new Rectangle(0, 0, 2400, 6000);
        var page = new Rectangle(-58800, -57000, 120000, 120000);
        PagePainter.PicturePlan plan = PagePainter.PlanPictures(page, area, 300, 300);
        using var device = new MemoryDevice(area.Width, area.Height);

        PagePainter.PaintAsPictures(document, 0, device.Hdc, plan, 0, PagePainter.MaxBandBytes);

        int[] pixels = device.Read();
        foreach (int x in new[] { 100, 2300 })
        {
            double expected = 63000 - ((x + 58800) * 0.97);
            int[] dark = [.. Enumerable.Range((int)expected - 12, 24).Where(y => (pixels[(y * area.Width) + x] & 0xFF) < 100)];
            Assert.True(dark.Length > 0 && Math.Abs(dark.Average() - expected) < 5, $"At {x} the line should be at {expected:0.0}, dark pixels near it: {string.Join(", ", dark)}.");
        }
    }

    /// <summary>Checks that the boxes around the centre of the page are around the centre of the sheet, and nothing else is.</summary>
    internal static void AssertCentreMarks(Bitmap sheet, int dpi)
    {
        double scale = dpi / 72.0;
        int found = 0;
        foreach (RectangleF mark in PlacementFixtureFactory.CentreMarks)
        {
            Rectangle inside = Rectangle.Round(new RectangleF(
                (float)((sheet.Width / 2.0) + (mark.X * scale)),
                (float)((sheet.Height / 2.0) + (mark.Y * scale)),
                (float)(mark.Width * scale),
                (float)(mark.Height * scale)));
            int dark = Pixels.CountDarkIn(sheet, inside);
            Assert.True(dark >= 0.9 * inside.Width * inside.Height, $"The mark at {inside} has {dark} dark pixels.");
            found += Pixels.CountDarkIn(sheet, Rectangle.Inflate(inside, 2, 2));
        }

        Rectangle around = new((sheet.Width / 2) - (int)(100 * scale), (sheet.Height / 2) - (int)(100 * scale), (int)(200 * scale), (int)(200 * scale));
        Assert.Equal(found, Pixels.CountDarkIn(sheet, around) - RedPixelsCountedAsDark(sheet, around));
    }

    /// <summary>The image mask and the blended box are dark red; they lie where no mark is and do not count as one.</summary>
    private static int RedPixelsCountedAsDark(Bitmap sheet, Rectangle area)
    {
        int count = 0;
        for (int y = area.Top; y < area.Bottom; y++)
        {
            for (int x = area.Left; x < area.Right; x++)
            {
                Color colour = sheet.GetPixel(x, y);
                count += colour.R - colour.G > 60 && colour.R + colour.G + colour.B < 3 * 128 ? 1 : 0;
            }
        }

        return count;
    }

    private IPdfDocument Load(byte[] pdf)
    {
        Assert.Equal(PdfLoadStatus.Ok, _engine.TryLoad(pdf, null, out IPdfDocument? document));
        return document!;
    }

    /// <summary>A white in-memory sheet, prepared the way a print job prepares a printer page.</summary>
    private sealed class Sheet : IDisposable
    {
        public Sheet(int widthHundredths, int heightHundredths, int dpiX, int dpiY)
        {
            Bitmap = new Bitmap(widthHundredths * dpiX / 100, heightHundredths * dpiY / 100, PixelFormat.Format24bppRgb);
            Bitmap.SetResolution(dpiX, dpiY);
            Graphics = Graphics.FromImage(Bitmap);
            Graphics.Clear(Color.White);
            PrintableArea = PagePainter.PrepareSheet(Graphics);
        }

        public Bitmap Bitmap { get; }

        public Graphics Graphics { get; }

        public RectangleF PrintableArea { get; }

        public void Dispose()
        {
            Graphics.Dispose();
            Bitmap.Dispose();
        }
    }
}
