using System.Drawing;
using System.Runtime.InteropServices;
using PDFStream.NET.Engine;
using PDFStream.NET.Tests.Fixtures;
using Xunit;

namespace PDFStream.NET.Tests.Engine;

/// <summary>
/// What <see cref="PdfiumDocument"/> relies on to keep one page's field values off another page, shown with plain
/// PDFium calls and none of the engine's own form handling. Pages may share one /Contents array, and PDFium's
/// flatten adds its drawing to that array, so every page that uses the array draws it. The engine notices this by
/// counting page objects, and gets around it with a copy made in an import call of its own. PDFium promises none of
/// this, so a new build that behaves differently must fail here, where the reason is plain, and not only as wrong
/// ink in the rendering tests.
/// </summary>
public sealed class PdfiumAssumptionTests
{
    private const int Width = SharedResourceFixtureFactory.PageWidthPoints;
    private const int Height = SharedResourceFixtureFactory.PageHeightPoints;

    private readonly ITestOutputHelper _output;

    /// <summary>Creates the test class with xUnit's per-test output sink.</summary>
    public PdfiumAssumptionTests(ITestOutputHelper output)
    {
        _output = output;
        _output.WriteLine($"Process architecture: {RuntimeInformation.ProcessArchitecture}, runtime: {RuntimeInformation.FrameworkDescription}");
    }

    /// <summary>
    /// A. The object count of a loaded page is the number of its top-level objects: the one image each page draws.
    /// The field is an annotation, not content, so it is not counted.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_object_count_is_the_number_of_objects_in_the_page_content(bool sharedContentArray) => WithDocument(
        SharedResourceFixtureFactory.Create(2, images: 1, withFields: true, SharedResources.Indirect, sharedContentArray),
        document =>
        {
            int[] counts = Counts(document, 0, 1);
            Log("Object counts of the untouched pages", counts);
            Assert.Equal([1, 1], counts);
        });

    /// <summary>
    /// B. Copies made in one import call share the copied content array: after the first copy is flattened, the
    /// second copy has another object count than its page, although nothing was done to it. The pages the copies were
    /// made from keep their object counts and their pixels.
    /// </summary>
    [Fact]
    public void Flattening_one_copy_changes_the_object_count_of_the_copies_made_in_the_same_call() => WithDocument(
        SharedResourceFixtureFactory.Create(2, images: 1, withFields: true, SharedResources.Indirect, sharedContentArray: true),
        document =>
        {
            int[][] before = [Draw(document, 0), Draw(document, 1)];
            Import(document, 0, 1);
            Assert.Equal([1, 1, 1, 1], Counts(document, 0, 1, 2, 3));

            Flatten(document, 2);

            int[] counts = Counts(document, 0, 1, 2, 3);
            Log("Object counts of page 1, page 2, copy 1 and copy 2 after flattening copy 1", counts);
            Assert.Equal([1, 1], counts[..2]);
            Assert.NotEqual(counts[1], counts[3]);
            Assert.Equal(before[0], Draw(document, 0));
            Assert.Equal(before[1], Draw(document, 1));
            Assert.Equal([0], FieldsDrawn(document, 3));
        });

    /// <summary>
    /// C. A copy made later, in an import call of its own, shares nothing with the copies made before it: it has the
    /// object count of its page, flattening it changes no other copy and no page, and it draws only its own field.
    /// </summary>
    [Fact]
    public void A_copy_made_in_a_call_of_its_own_is_private() => WithDocument(
        SharedResourceFixtureFactory.Create(3, images: 1, withFields: true, SharedResources.Indirect, sharedContentArray: true),
        document =>
        {
            Import(document, 0, 1, 2);
            Flatten(document, 3);
            int[] others = [0, 1, 2, 3, 4, 5];
            int[] countsBefore = Counts(document, others);
            int[][] pixelsBefore = [.. others.Select(index => Draw(document, index))];

            Import(document, 1);
            Assert.Equal(Counts(document, 1), Counts(document, 6));
            Flatten(document, 6);

            int[] countsAfter = Counts(document, others);
            Log("Object counts of the pages and the first copies before flattening the private copy", countsBefore);
            Log("Object counts of the pages and the first copies after it", countsAfter);
            Log("Object count of the flattened private copy", Counts(document, 6));
            Assert.Equal(countsBefore, countsAfter);
            for (int k = 0; k < others.Length; k++)
            {
                Assert.Equal(pixelsBefore[k], Draw(document, others[k]));
            }

            Assert.Equal([1], FieldsDrawn(document, 6));
        });

    /// <summary>
    /// D. Flattening a page itself raises the object count of every other page that shares its content array, and of
    /// no page that has content of its own, although all pages share one resource dictionary.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Flattening_a_page_itself_changes_exactly_the_pages_that_share_its_content_array(bool sharedContentArray) => WithDocument(
        SharedResourceFixtureFactory.Create(3, images: 1, withFields: true, SharedResources.Indirect, sharedContentArray, [PageField.Inked, PageField.Inked, PageField.None]),
        document =>
        {
            int[] before = Counts(document, 0, 1, 2);
            Flatten(document, 0);
            int[] after = Counts(document, 0, 1, 2);
            Log("Object counts before", before);
            Log("Object counts after flattening page 1", after);
            Assert.True(after[0] > before[0]);
            for (int other = 1; other < 3; other++)
            {
                if (sharedContentArray)
                {
                    Assert.True(after[other] > before[other]);
                    Assert.Equal([0], FieldsDrawn(document, other));
                }
                else
                {
                    Assert.Equal(before[other], after[other]);
                    Assert.Empty(FieldsDrawn(document, other));
                }
            }
        });

    /// <summary>
    /// E. The object count rises also when the flattened field leaves no ink, which no comparison of pictures can
    /// see: on the flattened page and on the page that shares its content array.
    /// </summary>
    [Theory]
    [InlineData(PageField.Blank)]
    [InlineData(PageField.White)]
    [InlineData(PageField.Inked)]
    public void A_flattened_field_raises_the_object_count_even_without_ink(PageField field) => WithDocument(
        SharedResourceFixtureFactory.Create(2, images: 1, withFields: true, SharedResources.Indirect, sharedContentArray: true, [field, PageField.Inked]),
        document =>
        {
            int[] before = Counts(document, 0, 1);
            int[] pixels = Draw(document, 1);
            Flatten(document, 0);
            int[] after = Counts(document, 0, 1);
            Log($"Object counts before flattening a page with the field {field}", before);
            Log("Object counts after it", after);
            Assert.True(after[0] > before[0]);
            Assert.True(after[1] > before[1]);
            Assert.Equal(field != PageField.Inked, pixels.AsSpan().SequenceEqual(Draw(document, 1)));
        });

    /// <summary>What the content of the page of <see cref="CreateAnnotatedPage"/> is made of.</summary>
    public enum PageContents
    {
        /// <summary>The page has no /Contents entry.</summary>
        None,

        /// <summary>The page names one content stream.</summary>
        Stream,

        /// <summary>The page names an array of two content streams.</summary>
        Array,
    }

    /// <summary>Every kind of page content with every set of annotations.</summary>
    public static TheoryData<PageContents, string[]> FlattenCases()
    {
        var data = new TheoryData<PageContents, string[]>();
        foreach (PageContents contents in Enum.GetValues<PageContents>())
        {
            data.Add(contents, ["Widget"]);
            data.Add(contents, ["Widget", "Widget", "Widget"]);
            data.Add(contents, ["Widget", "Highlight"]);
            data.Add(contents, ["Widget", "Square", "Highlight"]);
        }

        return data;
    }

    /// <summary>
    /// On a sound page that shares nothing and inherits no resources, a successful flatten adds exactly one object,
    /// however many annotations it draws, of whatever kind, and whatever the page's content is made of. The library
    /// relies on one half of this: on a page or copy that has resources of its own, a flatten adds at most one object,
    /// so more than one means that a drawing is repeated. It does not rely on "exactly one", which is not true of
    /// every page: see the two tests below.
    /// </summary>
    [Theory]
    [MemberData(nameof(FlattenCases))]
    public void A_flatten_adds_exactly_one_object(PageContents contents, string[] annotations) => WithDocument(
        CreateAnnotatedPage(contents, annotations),
        document =>
        {
            int before = Counts(document, 0)[0];
            Flatten(document, 0);
            int after = Counts(document, 0)[0];
            int left = WithPage(document, 0, PdfiumNative.FPDFPage_GetAnnotCount);
            int[] pixels = Draw(document, 0);
            int drawn = Enumerable.Range(0, annotations.Length).Count(k => (pixels[((Height - 120) * Width) + 30 + (60 * k)] & 0xFFFFFF) == 0);
            _output.WriteLine($"Content {contents}, annotations {string.Join(" + ", annotations)}: {before} objects before, {after} after; {drawn} annotations drawn, {left} left");
            Assert.Equal(contents switch { PageContents.None => 0, PageContents.Stream => 1, _ => 2 }, before);
            Assert.Equal(before + 1, after);
            Assert.Equal(annotations.Length, drawn);
            Assert.Equal(0, left);
        });

    /// <summary>
    /// Damaged content can swallow what a flatten appends: the string that is never closed takes in the drawing, the
    /// page gains no object and the fields are not drawn. That is why the library does not treat a flatten that adds
    /// none as a sign of anything: such a page need not share its content with another.
    /// </summary>
    [Fact]
    public void A_flatten_adds_no_object_when_damaged_content_swallows_it() => WithDocument(
        CreateAnnotatedPage(PageContents.Stream, ["Widget"], content: "0 0 0 rg 10 10 20 20 re f (never closed"),
        document =>
        {
            Assert.Equal([1], Counts(document, 0));
            Flatten(document, 0);
            Assert.Equal([1], Counts(document, 0));
        });

    /// <summary>
    /// A page that inherits its resources loses them when it is flattened itself, and its image with them. That hides
    /// what the flatten adds: the first page gains nothing although its field is drawn once, and the second gains one
    /// although its field is drawn twice. The number of objects alone cannot tell the two apart, so the library knowingly
    /// does not rely on it to find a repeated drawing on such a page (a known limit, pinned in
    /// <see cref="SharedContentArrayTests"/>). The third page gains two, which is found.
    /// </summary>
    [Fact]
    public void Flattening_a_page_that_inherits_its_image_does_not_add_exactly_one_object() => WithDocument(
        SharedResourceFixtureFactory.Create(3, 1, withFields: true, SharedResources.Inherited, sharedContentArray: true),
        document =>
        {
            var changes = new int[3];
            for (int page = 0; page < changes.Length; page++)
            {
                int before = Counts(document, page)[0];
                Flatten(document, page);
                changes[page] = Counts(document, page)[0] - before;
            }

            _output.WriteLine($"Objects gained by pages 1 to 3: {string.Join(", ", changes)}");
            Assert.Equal([0, 1, 2], changes);
        });

    /// <summary>
    /// A page that PDFium loads can always be counted, also when its dictionary lacks the required /Type entry:
    /// PDFium adds the entry while it loads the page, and gives a negative number only for a dictionary that is not a
    /// page's. The library relies on it: a page it cannot count may have to be refused. That such a PDF prints is
    /// tested in <see cref="SharedContentArrayTests"/>.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pages_without_a_type_entry_load_and_can_be_counted(bool sharedContentArray)
    {
        byte[] pdf = SharedResourceFixtureFactory.Create(3, images: 1, withFields: true, SharedResources.Indirect, sharedContentArray, pageType: false);
        Assert.True(pdf.AsSpan().IndexOf("/Type /Page "u8) < 0, "The fixture must not say /Type /Page.");
        Assert.True(pdf.AsSpan().IndexOf("/Type /Pages "u8) > 0);
        WithDocument(pdf, document =>
        {
            Assert.Equal(3, PdfiumNative.FPDF_GetPageCount(document));
            int[] counts = Counts(document, 0, 1, 2);
            Log("Object counts of pages without /Type", counts);
            Assert.Equal([1, 1, 1], counts);
        });
    }

    /// <summary>
    /// A one-page PDF with the given annotation subtypes, all marked for printing, each a black 40 x 40 point square
    /// with its lower left corner at x 10 + 60k, y 100.
    /// </summary>
    internal static byte[] CreateAnnotatedPage(PageContents contents, string[] annotations, string content = "0 0 0 rg 10 10 20 20 re f")
    {
        // Object numbers: 1 catalog, 2 /Pages, 3 page, 4 and 5 content streams, 6 appearance, then the annotations.
        const int FirstAnnotation = 7;
        var bodies = new byte[FirstAnnotation + annotations.Length][];
        string entry = contents switch { PageContents.None => string.Empty, PageContents.Stream => " /Contents 4 0 R", _ => " /Contents [4 0 R 5 0 R]" };
        string references = string.Join(' ', annotations.Select((_, k) => $"{FirstAnnotation + k} 0 R"));
        bodies[1] = SharedResourceFixtureFactory.Ascii("<< /Type /Catalog /Pages 2 0 R >>");
        bodies[2] = SharedResourceFixtureFactory.Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        bodies[3] = SharedResourceFixtureFactory.Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Width} {Height}]{entry} /Annots [{references}] >>");
        bodies[4] = SharedResourceFixtureFactory.Stream(string.Empty, SharedResourceFixtureFactory.Ascii(content));
        bodies[5] = SharedResourceFixtureFactory.Stream(string.Empty, SharedResourceFixtureFactory.Ascii("0 0 0 rg 50 10 20 20 re f"));
        bodies[6] = SharedResourceFixtureFactory.Stream("/Type /XObject /Subtype /Form /BBox [0 0 40 40]", SharedResourceFixtureFactory.Ascii("0 0 0 rg 0 0 40 40 re f"));
        for (int k = 0; k < annotations.Length; k++)
        {
            int left = 10 + (60 * k);
            string field = annotations[k] == "Widget" ? $" /FT /Tx /T (field{k})" : string.Empty;
            bodies[FirstAnnotation + k] = SharedResourceFixtureFactory.Ascii($"<< /Type /Annot /Subtype /{annotations[k]}{field} /Rect [{left} 100 {left + 40} 140] /F 4 /AP << /N 6 0 R >> >>");
        }

        return SharedResourceFixtureFactory.Assemble(bodies);
    }

    /// <summary>
    /// F. Pages that name one content stream directly do not draw each other's fields: PDFium gives the flattened
    /// page a content array of its own. So neither the counts nor the pictures of the other pages change, whether a
    /// copy or a page itself is flattened.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pages_that_share_one_content_stream_do_not_draw_each_others_fields(bool flattenCopy) => WithDocument(
        SharedResourceFixtureFactory.Create(2, images: 1, withFields: true, SharedResources.Indirect, sharedContentStream: true),
        document =>
        {
            Import(document, 0, 1);
            int[] others = flattenCopy ? [0, 1, 3] : [1, 2, 3];
            int flattened = flattenCopy ? 2 : 0;
            int[] countsBefore = Counts(document, others);
            int[][] pixelsBefore = [.. others.Select(index => Draw(document, index))];

            Flatten(document, flattened);

            Log("Object counts of the other pages before", countsBefore);
            Log("Object counts of the other pages after", Counts(document, others));
            Assert.Equal(countsBefore, Counts(document, others));
            for (int k = 0; k < others.Length; k++)
            {
                Assert.Equal(pixelsBefore[k], Draw(document, others[k]));
            }

            Assert.Equal([0], FieldsDrawn(document, flattened));
        });

    /// <summary>
    /// Copies that share a content array but have a resource dictionary each (what a page that inherits a dictionary
    /// written inline gets) do not draw each other's fields, but flattening the second one changes the first: its
    /// own field is drawn twice, because both flattens use the same name.
    /// </summary>
    [Fact]
    public void With_inherited_resources_the_shared_array_repeats_a_pages_own_field() => WithDocument(
        SharedResourceFixtureFactory.Create(2, images: 1, withFields: true, SharedResources.Inherited, sharedContentArray: true),
        document =>
        {
            Import(document, 0, 1);
            Flatten(document, 2);
            int[] first = Counts(document, 2, 3);
            int[] pixels = Draw(document, 2);
            Flatten(document, 3);
            int[] second = Counts(document, 2, 3);
            Log("Object counts of copy 1 and copy 2 after flattening copy 1", first);
            Log("Object counts of copy 1 and copy 2 after flattening copy 2 as well", second);
            Assert.Equal(1, first[1]);
            Assert.True(second[0] > first[0]);
            Assert.Equal(pixels, Draw(document, 2));
            Assert.Equal([1], FieldsDrawn(document, 3));
        });

    /// <summary>Opens a private copy of the PDF and runs <paramref name="use"/> on it under the PDFium lock.</summary>
    private static void WithDocument(byte[] pdf, Action<IntPtr> use)
    {
        lock (PdfiumLibrary.Sync)
        {
            PdfiumLibrary.EnsureInitialized();
            using PdfiumDocumentHandle handle = PdfiumDocumentHandle.Open(pdf, null, out int error)
                ?? throw new InvalidOperationException($"PDFium could not open the PDF (error {error}).");
            use(handle.DangerousGetHandle());
        }
    }

    /// <summary>Copies the pages to the end of the document in one import call.</summary>
    private static void Import(IntPtr document, params int[] pages) =>
        Assert.NotEqual(0, PdfiumNative.FPDF_ImportPagesByIndex(document, document, pages, (uint)pages.Length, PdfiumNative.FPDF_GetPageCount(document)));

    /// <summary>
    /// Flattens a page for printing and requires that PDFium flattened something. The page box is written onto the
    /// page first, as the engine does: the fixture's pages inherit it, and flattening would make it US Letter.
    /// </summary>
    private static void Flatten(IntPtr document, int index) =>
        Assert.Equal(PdfiumNative.FlattenSuccess, WithPage(document, index, page =>
        {
            PdfiumNative.FPDFPage_SetMediaBox(page, 0, 0, Width, Height);
            PdfiumNative.FPDFPage_SetCropBox(page, 0, 0, Width, Height);
            return PdfiumNative.FPDFPage_Flatten(page, PdfiumNative.FlattenForPrint);
        }));

    /// <summary>
    /// PDFium draws some pages on a device context by way of bitmaps of the page's size, which takes memory and fails
    /// without a word when there is none. For every page it does that with, the engine's test has to say that it may.
    /// Which way PDFium went shows in the ink: it puts such a bitmap in the corner of the sheet whatever the offset, so
    /// the right and bottom edges of the page are missing (the engine moves the origin instead; this is the plain call).
    /// </summary>
    [Theory]
    [InlineData("plain", false, false)]
    [InlineData("text and lines", false, false)]
    [InlineData("image", false, true)]
    [InlineData("image mask", true, true)]
    [InlineData("same image mask twice", true, true)]
    [InlineData("inline image mask", true, true)]
    [InlineData("inline image", false, true)]
    [InlineData("image mask in a form", false, false)]
    [InlineData("image mask in a pattern", false, false)]
    [InlineData("image mask in a glyph", false, false)]
    [InlineData("Screen", true, true)]
    [InlineData("Screen in a form", true, true)]
    [InlineData("Multiply", false, false)]
    [InlineData("see-through fill", false, false)]
    [InlineData("soft mask", false, false)]
    [InlineData("transparency group", false, false)]
    public void The_engine_knows_every_page_that_may_be_drawn_by_way_of_bitmaps(string kind, bool bitmaps, bool mayNeedBitmaps)
    {
        byte[] pdf = PageOf(kind);
        using var device = new MemoryDevice(500, 520);
        RawPdfium.RenderOn(device.Hdc, pdf, new Rectangle(100, 90, 300, 400), quarterTurns: 0);
        int[] pixels = device.Read();
        int right = Enumerable.Range(0, pixels.Length).Where(i => pixels[i] != 0xFFFFFF).Max(i => i % 500);
        _output.WriteLine($"{kind}: ink reaches column {right}");
        Assert.True(right is 299 or 399, $"The ink reaches column {right}: neither the whole page nor one cut off by the offset.");

        bool gate = false;
        WithDocument(pdf, document => gate = WithPage(document, 0, PdfiumDocument.MayNeedBitmaps));

        Assert.Equal((bitmaps, mayNeedBitmaps), (right == 299, gate));
        Assert.True(gate || right == 399, "PDFium used bitmaps for a page the engine would not have checked.");
    }

    /// <summary>A page of 300 x 400 points with one kind of content under the marks.</summary>
    private static byte[] PageOf(string kind)
    {
        const string Mask = "/Type /XObject /Subtype /Image /Width 8 /Height 8 /ImageMask true /BitsPerComponent 1";
        const string Form = "/Type /XObject /Subtype /Form /BBox [0 0 300 400]";
        byte[] maskImage = SharedResourceFixtureFactory.Stream(Mask, [0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55]);
        const string DrawImage = "q 1 0 0 rg 60 0 0 40 160 220 cm /I Do Q\n";
        const string DrawForm = "q 1 0 0 rg /X Do Q\n";
        const string InlineMask = "q 1 0 0 rg 60 0 0 40 160 220 cm BI /W 8 /H 8 /IM true /BPC 1 /F /AHx ID AA55AA55AA55AA55> EI Q\n";
        const string Fill = "1 0 0 rg 160 220 60 40 re f\n";

        byte[] Page(string content, string resources, params byte[][] extra) => PlacementFixtureFactory.Create(300, 400, content, resources, extra);
        byte[] Stream(string dictionary, string data) => SharedResourceFixtureFactory.Stream(dictionary, SharedResourceFixtureFactory.Ascii(data));
        byte[] State(string entries) => Page($"q /G gs {Fill}Q\n", $"/ExtGState << /G << {entries} >> >>", Stream($"{Form} /Group << /S /Transparency /CS /DeviceGray >>", "0.5 g 0 0 300 400 re f"));

        return kind switch
        {
            "plain" => Page(string.Empty, string.Empty),
            "text and lines" => PlacementFixtureFactory.Create(300, 400, PlacedContent.TextAndLines),
            "image" => PlacementFixtureFactory.Create(300, 400, PlacedContent.Image),
            "image mask" => Page(DrawImage, "/XObject << /I 5 0 R >>", maskImage),
            "same image mask twice" => Page(DrawImage + DrawImage, "/XObject << /I 5 0 R >>", maskImage),
            "inline image mask" => Page(InlineMask, string.Empty),
            "inline image" => Page("q 60 0 0 40 160 220 cm BI /W 2 /H 2 /CS /G /BPC 8 /F /AHx ID 20406080> EI Q\n", string.Empty),
            "image mask in a form" => Page(DrawForm, "/XObject << /X 5 0 R >>", Stream($"{Form} /Resources << /XObject << /I 6 0 R >> >>", DrawImage), maskImage),
            "image mask in a pattern" => Page(
                "q /Pattern cs /P scn 160 220 60 40 re f Q\n",
                "/Pattern << /P 5 0 R >>",
                Stream("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 20 20] /XStep 20 /YStep 20 /Resources << /XObject << /I 6 0 R >> >>", "q 1 0 0 rg 15 0 0 15 0 0 cm /I Do Q"),
                maskImage),
            "image mask in a glyph" => Page(
                "BT 1 0 0 rg /T 40 Tf 160 220 Td (a) Tj ET\n",
                "/Font << /T << /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0] /FirstChar 97 /LastChar 97 /Widths [1000] /Encoding << /Differences [97 /a] >> /CharProcs << /a 5 0 R >> /Resources << /XObject << /I 6 0 R >> >> >> >>",
                Stream(string.Empty, "1000 0 0 0 1000 1000 d1 q 1000 0 0 1000 0 0 cm /I Do Q"),
                maskImage),
            "Screen" => State("/BM /Screen"),
            "Screen in a form" => Page(DrawForm, "/XObject << /X 5 0 R >>", Stream($"{Form} /Resources << /ExtGState << /G << /BM /Screen >> >> >>", $"/G gs {Fill}")),
            "Multiply" => State("/BM /Multiply"),
            "see-through fill" => State("/ca 0.5"),
            "soft mask" => State("/SMask << /S /Luminosity /G 5 0 R >>"),
            "transparency group" => PlacementFixtureFactory.Create(300, 400, PlacedContent.Group),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of page."),
        };
    }

    /// <summary>The object counts of the pages, each freshly loaded.</summary>
    private static int[] Counts(IntPtr document, params int[] pages) =>
        [.. pages.Select(index => WithPage(document, index, PdfiumNative.FPDFPage_CountObjects))];

    /// <summary>The pages (0 to 3) whose field place is dark on the freshly loaded page.</summary>
    private static int[] FieldsDrawn(IntPtr document, int index)
    {
        int[] pixels = Draw(document, index);
        var drawn = new List<int>();
        for (int p = 0; p < 4; p++)
        {
            Rectangle field = SharedResourceFixtureFactory.FieldOn(p).ToInnerPixels(72, Height);
            int centre = ((field.Top + (field.Height / 2)) * Width) + field.Left + (field.Width / 2);
            if ((pixels[centre] & 0xFFFFFF) == 0)
            {
                drawn.Add(p);
            }
        }

        return [.. drawn];
    }

    /// <summary>The pixels of a freshly loaded page at 72 dpi on white, drawn for printing.</summary>
    private static int[] Draw(IntPtr document, int index) => WithPage(document, index, page =>
    {
        var pixels = new int[Width * Height];
        GCHandle pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            IntPtr bitmap = PdfiumNative.FPDFBitmap_CreateEx(Width, Height, PdfiumNative.BitmapFormatBgra, pin.AddrOfPinnedObject(), Width * 4);
            Assert.NotEqual(IntPtr.Zero, bitmap);
            PdfiumNative.FPDFBitmap_FillRect(bitmap, 0, 0, Width, Height, PdfiumNative.ColorWhite);
            PdfiumNative.FPDF_RenderPageBitmap(bitmap, page, 0, 0, Width, Height, 0, PdfiumNative.RenderAnnotations | PdfiumNative.RenderForPrinting);
            PdfiumNative.FPDFBitmap_Destroy(bitmap);
        }
        finally
        {
            pin.Free();
        }

        return pixels;
    });

    /// <summary>Loads a page, runs <paramref name="use"/> on it and closes it.</summary>
    private static T WithPage<T>(IntPtr document, int index, Func<IntPtr, T> use)
    {
        IntPtr page = PdfiumNative.FPDF_LoadPage(document, index);
        Assert.NotEqual(IntPtr.Zero, page);
        try
        {
            return use(page);
        }
        finally
        {
            PdfiumNative.FPDF_ClosePage(page);
        }
    }

    private void Log(string what, int[] counts) => _output.WriteLine($"{what}: {string.Join(", ", counts)}");
}
