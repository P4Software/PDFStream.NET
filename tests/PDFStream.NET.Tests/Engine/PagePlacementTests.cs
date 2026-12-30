using System.Drawing;
using PDFStream.NET.Engine;
using PDFStream.NET.Tests.Fixtures;
using Xunit;

namespace PDFStream.NET.Tests.Engine;

/// <summary>
/// Tests where a page lands: drawn on a device context at any offset it must come out whole and leave the device
/// context as it was, and a rectangle of a page rendered to a bitmap must show that part of the page.
/// </summary>
public sealed class PagePlacementTests
{
    private const int SheetWidth = 500;
    private const int SheetHeight = 520;

    private readonly PdfiumEngine _engine = new();

    /// <summary>
    /// A page put away from the corner of the sheet shows the same pixels as one put in the corner, moved. PDFium draws
    /// pages with an image mask or some blend modes into a bitmap first and puts that in the corner of the sheet
    /// whatever the offset, so before the origin was moved those pages lost a strip as wide as the offset, or everything.
    /// </summary>
    [Theory]
    [MemberData(nameof(ContentsAndTurns))]
    public void A_page_comes_out_whole_wherever_it_is_placed(PlacedContent content, int quarterTurns)
    {
        byte[] pdf = PlacementFixtureFactory.Create(300, 400, content);
        Size size = quarterTurns % 2 == 0 ? new Size(300, 400) : new Size(400, 300);
        int[] corner = Draw(pdf, new Rectangle(Point.Empty, size), quarterTurns);

        foreach (Point offset in new[] { new Point(100, 0), new Point(0, 90), new Point(97, 53), new Point(-40, -25) })
        {
            int[] moved = Draw(pdf, new Rectangle(offset, size), quarterTurns);
            for (int y = Math.Max(0, offset.Y); y < Math.Min(SheetHeight, offset.Y + size.Height); y++)
            {
                for (int x = Math.Max(0, offset.X); x < Math.Min(SheetWidth, offset.X + size.Width); x++)
                {
                    int expected = corner[((y - offset.Y) * SheetWidth) + x - offset.X];
                    Assert.True(expected == moved[(y * SheetWidth) + x], $"{content} at {offset}: pixel {x},{y} is {moved[(y * SheetWidth) + x]:X6} instead of {expected:X6}.");
                }
            }
        }
    }

    /// <summary>
    /// Moving the origin changes nothing for the pages PDFium draws straight onto the device context: they land on
    /// exactly the pixels they land on when the place is passed on to PDFium.
    /// </summary>
    [Theory]
    [InlineData(PlacedContent.Plain)]
    [InlineData(PlacedContent.Image)]
    [InlineData(PlacedContent.Group)]
    [InlineData(PlacedContent.TextAndLines)]
    public void Pages_drawn_straight_onto_the_device_context_land_on_the_same_pixels_as_before(PlacedContent content)
    {
        byte[] pdf = PlacementFixtureFactory.Create(300, 400, content);
        for (int quarterTurns = 0; quarterTurns < 4; quarterTurns++)
        {
            Size size = quarterTurns % 2 == 0 ? new Size(301, 397) : new Size(397, 301);
            foreach (Point offset in new[] { Point.Empty, new Point(100, 50), new Point(31, 77), new Point(-60, 20), new Point(-33, -101) })
            {
                using var reference = new MemoryDevice(SheetWidth, SheetHeight);
                RawPdfium.RenderOn(reference.Hdc, pdf, new Rectangle(offset, size), quarterTurns);

                Assert.True(
                    reference.Read().AsSpan().SequenceEqual(Draw(pdf, new Rectangle(offset, size), quarterTurns)),
                    $"{content} at {offset} with {quarterTurns} quarter turns differs.");
            }
        }
    }

    /// <summary>The device context keeps its origin and everything else, and an origin it already had is respected.</summary>
    [Theory]
    [InlineData(PlacedContent.Plain)]
    [InlineData(PlacedContent.TextAndLines)]
    [InlineData(PlacedContent.ImageMask)]
    [InlineData(PlacedContent.ScreenBlend)]
    public void The_device_context_is_left_as_it_was_found(PlacedContent content)
    {
        byte[] pdf = PlacementFixtureFactory.Create(300, 400, content);
        using IPdfDocument document = Load(pdf);
        using var device = new MemoryDevice(SheetWidth, SheetHeight);
        device.SetOrigin(11, 7);
        string before = device.State();

        document.RenderToDeviceContext(0, device.Hdc, new Rectangle(50, 40, 300, 400), forPrinting: true, quarterTurns: 0);

        Assert.Equal(before, device.State());
        Assert.Equal(Draw(pdf, new Rectangle(61, 47, 300, 400), 0), device.Read());
    }

    /// <summary>A rectangle of a page is that part of the picture of the whole page, and white beyond the page.</summary>
    [Theory]
    [MemberData(nameof(ContentsAndTurns))]
    public void RenderRegion_shows_that_part_of_the_page(PlacedContent content, int quarterTurns)
    {
        using IPdfDocument document = Load(PlacementFixtureFactory.Create(300, 400, content));
        using Bitmap whole = document.RenderToBitmap(0, 72, quarterTurns);
        int[] expected = Pixels.Read(whole);

        var region = new Rectangle(whole.Width - 170, 60, 200, 111);
        using Bitmap part = document.RenderRegion(0, whole.Size, region, quarterTurns);

        Assert.Equal(region.Size, part.Size);
        int[] actual = Pixels.Read(part);

        // The region also begins to the right of the page's edge here, and glyphs are small at 72 dpi: single pixels on
        // their edges differ more than between two bands of a page (60 of 255 is the most measured).
        int tolerance = content == PlacedContent.TextAndLines ? 64 : PixelTolerance(content);
        for (int i = 0; i < actual.Length; i++)
        {
            int x = region.X + (i % region.Width);
            int y = region.Y + (i / region.Width);
            int want = x < whole.Width ? expected[(y * whole.Width) + x] : 0xFFFFFF;
            Assert.True(Difference(want, actual[i]) <= tolerance, $"{content}: pixel {x},{y} is {actual[i]:X6} instead of {want:X6}.");
        }
    }

    /// <summary>Requests that make no sense are refused before anything is allocated.</summary>
    [Fact]
    public void RenderRegion_refuses_bad_arguments()
    {
        using IPdfDocument document = Load(PlacementFixtureFactory.Create(300, 400));
        var page = new Size(300, 400);
        var region = new Rectangle(0, 0, 10, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => document.RenderRegion(1, page, region, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.RenderRegion(0, page, region, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.RenderRegion(0, new Size(0, 400), region, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.RenderRegion(0, page, new Rectangle(0, 0, 10, 0), 0));
    }

    /// <summary>Every content with every quarter turn.</summary>
    public static TheoryData<PlacedContent, int> ContentsAndTurns()
    {
        var data = new TheoryData<PlacedContent, int>();
        foreach (PlacedContent content in Enum.GetValues<PlacedContent>())
        {
            for (int turns = 0; turns < 4; turns++)
            {
                data.Add(content, turns);
            }
        }

        return data;
    }

    /// <summary>
    /// How far a colour may be off when a part of a page is rendered on its own. The soft edges of slanted
    /// shapes and glyphs differ a little in single pixels, probably because PDFium computes them in single precision from
    /// the corner of the bitmap (13 of 255 is the most measured over the bands these tests draw). Everything else has to
    /// be equal.
    /// </summary>
    internal static int PixelTolerance(PlacedContent content) => content == PlacedContent.TextAndLines ? 16 : 0;

    /// <summary>The largest difference between two colours in red, green or blue.</summary>
    internal static int Difference(int a, int b) => Math.Max(
        Math.Abs((a >> 16) - (b >> 16)),
        Math.Max(Math.Abs(((a >> 8) & 0xFF) - ((b >> 8) & 0xFF)), Math.Abs((a & 0xFF) - (b & 0xFF))));

    private int[] Draw(byte[] pdf, Rectangle destination, int quarterTurns)
    {
        using IPdfDocument document = Load(pdf);
        using var device = new MemoryDevice(SheetWidth, SheetHeight);
        document.RenderToDeviceContext(0, device.Hdc, destination, forPrinting: true, quarterTurns);
        return device.Read();
    }

    private IPdfDocument Load(byte[] pdf)
    {
        Assert.Equal(PdfLoadStatus.Ok, _engine.TryLoad(pdf, null, out IPdfDocument? document));
        return document!;
    }
}
