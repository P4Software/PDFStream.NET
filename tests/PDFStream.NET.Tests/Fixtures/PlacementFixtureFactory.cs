using System.Drawing;
using System.Globalization;
using System.Text;

namespace PDFStream.NET.Tests.Fixtures;

/// <summary>What a page of a <see cref="PlacementFixtureFactory"/> PDF holds besides its marks.</summary>
public enum PlacedContent
{
    /// <summary>The marks only: PDFium draws them straight onto a device context.</summary>
    Plain,

    /// <summary>A red picture that is an image mask: PDFium draws the whole page into a bitmap first.</summary>
    ImageMask,

    /// <summary>A box with the blend mode Screen: PDFium draws the whole page into a bitmap first.</summary>
    ScreenBlend,

    /// <summary>A coloured image over the whole page.</summary>
    Image,

    /// <summary>A transparency group over the whole page, half see-through.</summary>
    Group,

    /// <summary>Text, slanted lines, a curve and a slanted clip.</summary>
    TextAndLines,
}

/// <summary>
/// Builds one-page PDFs of any size with black marks that show whether the page was put in the right place, whole and
/// the right way round: a square in every corner, bars along the right and the bottom edge, and three different boxes
/// around the centre (<see cref="CentreMarks"/>), which are what a sheet shows of a page far larger than itself.
/// </summary>
/// <remarks>
/// The numbers are uneven on purpose. PDFium puts text and boxes on whole pixels, and where a baseline lies exactly
/// between two rows, or a box is exactly a whole number of pixels long, the last digit of its single-precision
/// arithmetic decides which row they take. That digit depends on where the bitmap begins, so such content can sit one
/// pixel apart in two bands. Content off those ties has to be equal, and that is what the tests compare.
/// </remarks>
public static class PlacementFixtureFactory
{
    /// <summary>
    /// The boxes around the centre of the page, in points from it, with y pointing down as on the sheet.
    /// </summary>
    public static readonly RectangleF[] CentreMarks = [new(-60.07f, -70.11f, 40.13f, 20.31f), new(50.09f, 10.03f, 19.83f, 60.27f), new(-70.13f, 40.17f, 30.29f, 29.71f)];

    /// <summary>Creates the PDF.</summary>
    /// <param name="width">Page width in points.</param>
    /// <param name="height">Page height in points.</param>
    /// <param name="content">What else is on the page.</param>
    public static byte[] Create(double width, double height, PlacedContent content = PlacedContent.Plain)
    {
        var page = new StringBuilder();
        string resources = string.Empty;
        var extra = new List<byte[]>();

        switch (content)
        {
            case PlacedContent.ImageMask:
                resources = "/XObject << /I 5 0 R >>";
                extra.Add(SharedResourceFixtureFactory.Stream(
                    "/Type /XObject /Subtype /Image /Width 8 /Height 8 /ImageMask true /BitsPerComponent 1",
                    [0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55]));
                page.Append(CultureInfo.InvariantCulture, $"q 1 0 0 rg 80 0 0 40 {width / 2} {height / 2} cm /I Do Q\n");
                break;

            case PlacedContent.ScreenBlend:
                resources = "/ExtGState << /G << /BM /Screen >> >>";
                page.Append(CultureInfo.InvariantCulture, $"q /G gs 0.5 0 0 rg {width / 2} {height / 2} 80.23 40.19 re f Q\n");
                break;

            case PlacedContent.Image:
                resources = "/XObject << /I 5 0 R >>";
                var colours = new byte[31 * 47 * 3];
                for (int i = 0; i < colours.Length; i++)
                {
                    colours[i] = (byte)(100 + (i * 37 % 150));
                }

                extra.Add(SharedResourceFixtureFactory.Stream(
                    "/Type /XObject /Subtype /Image /Width 31 /Height 47 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Interpolate false", colours));
                page.Append(CultureInfo.InvariantCulture, $"q {width} 0 0 {height} 0 0 cm /I Do Q\n");
                break;

            case PlacedContent.Group:
                resources = "/XObject << /X 5 0 R >> /ExtGState << /G << /ca 0.5 >> >>";
                extra.Add(SharedResourceFixtureFactory.Stream(
                    string.Create(CultureInfo.InvariantCulture, $"/Type /XObject /Subtype /Form /BBox [0 0 {width} {height}] /Group << /S /Transparency /I true >> /Resources << >>"),
                    SharedResourceFixtureFactory.Ascii(string.Create(CultureInfo.InvariantCulture, $"0 0 1 rg 0 0 {width} {height} re f 1 0 0 rg {width / 2} {height / 2} 80.23 40.19 re f"))));
                page.Append("q /G gs /X Do Q\n");
                break;

            case PlacedContent.TextAndLines:
                resources = "/Font << /F << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >>";
                page.Append(CultureInfo.InvariantCulture, $"q {width * 0.1} {height * 0.1} m {width * 0.9} {height * 0.2} l {width * 0.5} {height * 0.9} l h W n 0.5 g 0 0 {width} {height} re f Q\n");
                page.Append(CultureInfo.InvariantCulture, $"1.3 w 0 0 m {width} {height * 0.97} l S 0 {height * 0.6} m {width * 0.3} {height} {width * 0.6} 0 {width} {height * 0.4} c S\n");
                for (int line = 0; line < 12; line++)
                {
                    page.Append(CultureInfo.InvariantCulture, $"BT /F 9 Tf {(width / 2) - 90} {(height / 2) - 80.0371 + (line * 13.7113)} Td (Line {line} of the text, 0123456789) Tj ET\n");
                }

                break;
        }

        return Create(width, height, page.ToString(), resources, [.. extra]);
    }

    /// <summary>Creates a PDF with content of the caller's own, under the marks.</summary>
    /// <param name="width">Page width in points.</param>
    /// <param name="height">Page height in points.</param>
    /// <param name="content">Content operators; the graphics state has to be left as it was.</param>
    /// <param name="resources">What the page's /Resources dictionary holds.</param>
    /// <param name="extra">More objects, numbered from 5.</param>
    internal static byte[] Create(double width, double height, string content, string resources, params byte[][] extra)
    {
        double side = Math.Min(width, height) * 0.0507;
        var page = new StringBuilder(content);
        page.Append("0 g\n");
        void Box(double x, double y, double w, double h) => page.Append(CultureInfo.InvariantCulture, $"{x} {y} {w} {h} re f\n");
        Box(0, 0, side, side);
        Box(width - side, 0, side, side);
        Box(0, height - side, side, side);
        Box(width - side, height - side, side, side);
        Box(width - (side / 2), height * 0.3007, side / 2, height * 0.3989);
        Box(width * 0.3007, 0, width * 0.3989, side / 2);
        foreach (RectangleF mark in CentreMarks)
        {
            Box((width / 2) + mark.X, (height / 2) - mark.Bottom, mark.Width, mark.Height);
        }

        return SharedResourceFixtureFactory.Assemble(
        [
            [], // Object numbers start at 1.
            SharedResourceFixtureFactory.Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            SharedResourceFixtureFactory.Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            SharedResourceFixtureFactory.Ascii(string.Create(CultureInfo.InvariantCulture, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Contents 4 0 R /Resources << {resources} >> >>")),
            SharedResourceFixtureFactory.Stream(string.Empty, SharedResourceFixtureFactory.Ascii(page.ToString())),
            .. extra,
        ]);
    }
}
