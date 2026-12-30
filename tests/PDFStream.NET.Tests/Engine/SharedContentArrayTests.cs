using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;
using PDFStream.NET.Tests.Fixtures;
using PDFStream.NET.Tests.Localization;
using PDFStream.NET.Tests.Printing;
using Xunit;
using RenderPath = PDFStream.NET.Tests.Engine.FormFieldRenderingTests.RenderPath;

namespace PDFStream.NET.Tests.Engine;

/// <summary>
/// PDFs whose pages name one and the same /Contents array. PDFium's flatten adds a page's fields to that array, so
/// the other pages would draw them too. A page must show its own field values or not be printed at all: wrong data on
/// paper, reported as Ok, is the worst way a form can fail. The field of every page lies in a place of its own, so
/// the ink says whose field a page shows. <see cref="PdfiumAssumptionTests"/> shows the PDFium behaviour behind this.
/// </summary>
public sealed class SharedContentArrayTests
{
    /// <summary>72 dpi makes one pixel one point.</summary>
    private const int Dpi = 72;

    private readonly ITestOutputHelper _output;

    /// <summary>Creates the test class with xUnit's per-test output sink.</summary>
    public SharedContentArrayTests(ITestOutputHelper output)
    {
        _output = output;
        _output.WriteLine($"Process architecture: {RuntimeInformation.ProcessArchitecture}, runtime: {RuntimeInformation.FrameworkDescription}");
    }

    /// <summary>Why the engine flattens a form page into the page itself, for the tests of that fallback.</summary>
    public enum NoCopies
    {
        /// <summary>PDFium's page copy fails.</summary>
        CopyFails,

        /// <summary>The PDF is larger than the copy budget.</summary>
        OverBudget,
    }

    /// <summary>
    /// A field that leaves no ink (blank, or white on white paper) cannot be seen when pictures are compared, but it
    /// changes the shared array all the same. Page 1, which has such a field, must not show page 2's value when it is
    /// drawn again after page 2, as the second collated copy of a job does.
    /// </summary>
    [Theory]
    [InlineData(PageField.Blank, RenderPath.Bitmap)]
    [InlineData(PageField.Blank, RenderPath.DeviceContext)]
    [InlineData(PageField.White, RenderPath.Bitmap)]
    [InlineData(PageField.White, RenderPath.DeviceContext)]
    public void A_field_without_ink_does_not_let_the_next_pages_value_onto_its_page(PageField first, RenderPath path)
    {
        using IPdfDocument document = Load(Create([first, PageField.Inked]));

        AssertShows([], document, path, 0);
        AssertShows([1], document, path, 1);
        AssertShows([], document, path, 0);
        AssertShows([1], document, path, 1);
    }

    /// <summary>
    /// A page without fields that shares its content array with a form page whose fields had to be drawn into the
    /// page itself never shows them: whichever of the two is drawn first, and also when it was drawn once before
    /// that happened. It is refused instead.
    /// </summary>
    [Theory]
    [MemberData(nameof(NoCopyCases))]
    public void A_page_without_fields_never_shows_the_fields_of_the_form_page_it_shares_its_content_with(NoCopies reason, RenderPath path)
    {
        PageField[] fields = [PageField.Inked, PageField.None];
        using (IPdfDocument document = LoadWithoutCopies(fields, reason))
        {
            AssertShows([0], document, path, 0);
            Assert.Null(FieldsShown(document, path, 1));
            Assert.Null(FieldsShown(document, path, 1));
            AssertShows([0], document, path, 0);
        }

        using (IPdfDocument document = LoadWithoutCopies(fields, reason))
        {
            AssertShows([], document, path, 1);
            AssertShows([0], document, path, 0);
            Assert.Null(FieldsShown(document, path, 1));
        }
    }

    /// <summary>
    /// A print job over the same PDF never reports Ok when the page without fields comes after the form page: it
    /// stops there. A page that was printed before the form page is right, so that order succeeds, unless the pages
    /// are printed a second time.
    /// </summary>
    [Theory]
    [InlineData(NoCopies.CopyFails, new[] { 0, 1 }, 1)]
    [InlineData(NoCopies.OverBudget, new[] { 0, 1 }, 1)]
    [InlineData(NoCopies.CopyFails, new[] { 1, 0 }, null)]
    [InlineData(NoCopies.OverBudget, new[] { 1, 0 }, null)]
    [InlineData(NoCopies.CopyFails, new[] { 1, 0, 1 }, 1)]
    [InlineData(NoCopies.OverBudget, new[] { 1, 0, 1 }, 1)]
    public void A_job_with_a_page_without_fields_after_the_form_page_does_not_report_Ok(NoCopies reason, int[] pages, int? refused)
    {
        using IPdfDocument document = LoadWithoutCopies([PageField.Inked, PageField.None], reason);
        using FakePrintController controller = Controller();
        PrintResult result = Run(document, pages, controller);

        if (refused is int page)
        {
            AssertRefused(result, controller, page);
        }
        else
        {
            AssertPrinted(result, controller, pages, [PageField.Inked, PageField.None]);
        }
    }

    /// <summary>With copies, which is the normal case, the same PDF prints both pages right in either order, also twice.</summary>
    [Theory]
    [InlineData(new[] { 0, 1 })]
    [InlineData(new[] { 1, 0 })]
    [InlineData(new[] { 0, 1, 0, 1 })]
    public void A_form_page_and_a_page_without_fields_that_share_their_content_both_print_right(int[] pages)
    {
        PageField[] fields = [PageField.Inked, PageField.None];
        using IPdfDocument document = Load(Create(fields));
        using FakePrintController controller = Controller();
        AssertPrinted(Run(document, pages, controller), controller, pages, fields);
    }

    /// <summary>
    /// Four form pages that share one content array and one resource dictionary each print only their own field. The
    /// first one drawn uses the copy made for all of them; flattening it changes the others' copies, so each of
    /// those pages gets a private one.
    /// </summary>
    [Theory]
    [InlineData(RenderPath.Bitmap)]
    [InlineData(RenderPath.DeviceContext)]
    public void Every_page_prints_only_its_own_field(RenderPath path)
    {
        var prepared = new List<(int Page, PagePreparation How, CopyRejection Why)>();
        var imports = new List<int[]>();
        using (IPdfDocument document = Load(Create(FourInked), RecordingCopier(imports)))
        {
            ((PdfiumDocument)document).PagePrepared = (page, how, why) => prepared.Add((page, how, why));
            for (int page = 0; page < 4; page++)
            {
                AssertShows([page], document, path, page);
            }
        }

        Assert.Equal(
            [
                (0, PagePreparation.Copy, CopyRejection.None),
                (1, PagePreparation.PrivateCopy, CopyRejection.ObjectCountDiffers),
                (2, PagePreparation.PrivateCopy, CopyRejection.ObjectCountDiffers),
                (3, PagePreparation.PrivateCopy, CopyRejection.ObjectCountDiffers),
            ],
            prepared);
        Assert.Equal([[0, 1, 2, 3], [1], [2], [3]], imports);
    }

    /// <summary>
    /// Whole jobs over the same PDF: in page order, in another order without the fourth page, and with two software
    /// copies. Each ends with Ok and every sheet shows its own page's field only.
    /// </summary>
    [Theory]
    [InlineData(SharedResources.Indirect, new[] { 0, 1, 2, 3 }, 1)]
    [InlineData(SharedResources.Indirect, new[] { 2, 0, 1 }, 1)]
    [InlineData(SharedResources.Indirect, new[] { 0, 1, 2, 3 }, 2)]
    [InlineData(SharedResources.Inherited, new[] { 0, 1, 2, 3 }, 2)]
    public void A_job_prints_every_page_with_its_own_field_only(SharedResources resources, int[] pages, short copies)
    {
        using IPdfDocument document = Load(Create(FourInked, resources));
        using FakePrintController controller = Controller();
        PrintResult result = Run(document, pages, controller, copies);
        AssertPrinted(result, controller, [.. Enumerable.Repeat(pages, copies).SelectMany(p => p)], FourInked);
    }

    /// <summary>
    /// Every page drawn twice, the second time after all of them were drawn once, gives the same pixels both times.
    /// With inherited resources the copies share the array but not the dictionary: flattening the others makes the
    /// first page's copy draw its own field again, which its object count shows, so it is replaced by a private copy
    /// when it is drawn again.
    /// </summary>
    [Theory]
    [InlineData(SharedResources.Indirect, RenderPath.Bitmap)]
    [InlineData(SharedResources.Indirect, RenderPath.DeviceContext)]
    [InlineData(SharedResources.Inherited, RenderPath.Bitmap)]
    [InlineData(SharedResources.Inherited, RenderPath.DeviceContext)]
    public void Drawing_every_page_a_second_time_gives_the_same_pictures(SharedResources resources, RenderPath path)
    {
        var prepared = new List<(int Page, PagePreparation How)>();
        using IPdfDocument document = Load(Create(FourInked, resources));
        ((PdfiumDocument)document).PagePrepared = (page, how, _) => prepared.Add((page, how));

        AssertTwoEqualRounds(document, path, FourInked);

        _output.WriteLine(string.Join(", ", prepared));
        Assert.DoesNotContain(prepared, entry => entry.How is PagePreparation.InPlace or PagePreparation.DrawnAsItIs);

        // Pages 2 to 4 at once and, with a dictionary each, page 1 when it is drawn again.
        int[] onPrivateCopies = resources == SharedResources.Indirect ? [1, 2, 3] : [1, 2, 3, 0];
        Assert.Equal(onPrivateCopies, prepared.Where(entry => entry.How == PagePreparation.PrivateCopy).Select(entry => entry.Page));
    }

    /// <summary>
    /// The copy budget runs out part way: the first import and some private copies fit, and the first page after them
    /// is refused, because it cannot be given a copy of its own. Nothing that is drawn, then or again later, shows another page's field.
    /// </summary>
    [Theory]
    [InlineData(1, 1, RenderPath.Bitmap)]
    [InlineData(1, 1, RenderPath.DeviceContext)]
    [InlineData(2, 2, RenderPath.Bitmap)]
    [InlineData(2, 2, RenderPath.DeviceContext)]
    public void When_the_budget_runs_out_no_page_shows_another_pages_field(int importsThatFit, int firstRefused, RenderPath path)
    {
        byte[] pdf = Create(FourInked);
        var imports = new List<int[]>();
        using IPdfDocument document = Load(pdf, RecordingCopier(imports));

        // One byte short of one more import.
        ((PdfiumDocument)document).CopyBudgetBytes = ((importsThatFit + 1L) * pdf.Length) - 1;

        for (int round = 0; round < 2; round++)
        {
            for (int page = 0; page < 4; page++)
            {
                int[]? shown = FieldsShown(document, path, page);
                if (page < firstRefused)
                {
                    Assert.Equal([page], shown!);
                }
                else
                {
                    Assert.Null(shown);
                }
            }
        }

        Assert.Equal(importsThatFit, imports.Count);
    }

    /// <summary>
    /// The job over a PDF whose private copies do not fit the budget stops at the first page that cannot be printed
    /// right, with the message for it. The pages before it are not counted, because the job is aborted.
    /// </summary>
    [Fact]
    public void A_job_that_runs_out_of_budget_stops_with_the_message_and_no_pages_counted()
    {
        byte[] pdf = Create(FourInked);
        using IPdfDocument document = Load(pdf);
        ((PdfiumDocument)document).CopyBudgetBytes = 2L * pdf.Length;
        using FakePrintController controller = Controller();

        AssertRefused(Run(document, [0, 1, 2, 3], controller), controller, 2);
        for (int sheet = 0; sheet < 2; sheet++)
        {
            Assert.Equal([sheet], FieldsOnSheet(controller.Pages[sheet], sheet));
        }
    }

    /// <summary>
    /// What the message advises always works: a page that was refused prints right in a job of its own, also when it
    /// is printed more than once and no copy can be made at all.
    /// </summary>
    [Theory]
    [InlineData(NoCopies.CopyFails)]
    [InlineData(NoCopies.OverBudget)]
    public void Every_page_prints_right_in_a_job_of_its_own(NoCopies reason)
    {
        PageField[] fields = [PageField.Inked, PageField.None, PageField.Inked, PageField.Blank];
        for (int page = 0; page < fields.Length; page++)
        {
            using IPdfDocument document = LoadWithoutCopies(fields, reason);
            using FakePrintController controller = Controller();
            AssertPrinted(Run(document, [page], controller, copies: 2), controller, [page, page], fields);
        }
    }

    /// <summary>
    /// A copy that was changed after it had been drawn, and cannot be replaced for lack of budget, is refused. (What
    /// changed page 1's copy is the flattening of page 2's, which came out with its field drawn twice; page 2 is
    /// refused as well, because it cannot be given a copy of its own either.)
    /// </summary>
    [Fact]
    public void A_changed_copy_that_cannot_be_replaced_is_refused()
    {
        byte[] pdf = Create(FourSeeThrough[..2], SharedResources.Inherited);
        using IPdfDocument document = Load(pdf);
        ((PdfiumDocument)document).CopyBudgetBytes = pdf.Length;

        Assert.NotNull(FieldGrey(document, RenderPath.Bitmap, 0));
        Assert.Null(FieldGrey(document, RenderPath.Bitmap, 1));
        Assert.Null(FieldGrey(document, RenderPath.Bitmap, 0));
        Assert.Null(FieldGrey(document, RenderPath.Bitmap, 1));
    }

    /// <summary>
    /// A page whose shared copy showed that it shares its content array, and that cannot be given a private copy, is
    /// refused and not flattened itself: that would change the other pages, and a page that inherits its resources
    /// would lose its image with status Ok. It is refused every time, on both paths, and the job stops with the
    /// message.
    /// </summary>
    [Theory]
    [InlineData(SharedResources.Inherited, NoCopies.OverBudget)]
    [InlineData(SharedResources.Inherited, NoCopies.CopyFails)]
    [InlineData(SharedResources.Own, NoCopies.OverBudget)]
    [InlineData(SharedResources.Own, NoCopies.CopyFails)]
    [InlineData(SharedResources.Indirect, NoCopies.OverBudget)]
    [InlineData(SharedResources.Indirect, NoCopies.CopyFails)]
    public void A_page_that_cannot_be_given_a_private_copy_is_refused(SharedResources resources, NoCopies reason)
    {
        byte[] pdf = Create(FourInked[..2], resources);
        CopyRejection why = reason == NoCopies.OverBudget ? CopyRejection.OverBudget : CopyRejection.CopyFailed;

        // The first import, for all pages together, works; only the private copy cannot be made.
        IPdfDocument Open(List<(int Page, PagePreparation How, CopyRejection Why)> prepared)
        {
            var imports = new List<int[]>();
            PageCopier copier = RecordingCopier(imports);
            var opened = (PdfiumDocument)Load(pdf, (doc, pages, at) => (reason == NoCopies.OverBudget || imports.Count == 0) && copier(doc, pages, at));
            opened.CopyBudgetBytes = reason == NoCopies.OverBudget ? pdf.Length : long.MaxValue;
            opened.PagePrepared = (page, how, cause) => prepared.Add((page, how, cause));
            return opened;
        }

        (int, PagePreparation, CopyRejection)[] expected = [(0, PagePreparation.Copy, CopyRejection.None), (1, PagePreparation.Refused, why)];
        var drawn = new List<(int, PagePreparation, CopyRejection)>();
        using (IPdfDocument document = Open(drawn))
        {
            AssertShows([0], document, RenderPath.Bitmap, 0);
            foreach (RenderPath path in new[] { RenderPath.DeviceContext, RenderPath.Bitmap, RenderPath.DeviceContext })
            {
                PageContentChangedException refusal = Assert.Throws<PageContentChangedException>(() => Render(document, path, 1).Dispose());
                Assert.Equal(1, refusal.PageIndex);
                Assert.Contains(why.ToString(), refusal.Message);
            }

            Assert.Equal(expected, drawn);
        }

        var printed = new List<(int, PagePreparation, CopyRejection)>();
        using (IPdfDocument document = Open(printed))
        using (FakePrintController controller = Controller())
        {
            PrintResult result = Run(document, [0, 1], controller);
            AssertRefused(result, controller, 1);
            Assert.Contains(why.ToString(), result.Details);
            Assert.Equal([0], FieldsOnSheet(controller.Pages[0], 0));
            Assert.Equal(expected, printed);
        }
    }

    /// <summary>
    /// A private copy that was made but cannot be used (here its flattening fails) is another matter: the page is
    /// flattened itself, as every page whose copy cannot be used, and shows its own field and its image.
    /// </summary>
    [Fact]
    public void A_page_whose_private_copy_was_made_but_cannot_be_used_is_flattened_itself()
    {
        byte[] pdf = Create(FourInked[..2], SharedResources.Indirect);

        // The calls: page 1's copy, page 2's private copy, page 2 itself. Page 2's shared copy is rejected before.
        int calls = 0;
        var engine = new PdfiumEngine((page, usage) => ++calls == 2 ? 0 : PdfiumNative.FPDFPage_Flatten(page, usage), copyPage: null);
        Assert.Equal(PdfLoadStatus.Ok, engine.TryLoad(pdf, null, out IPdfDocument? document));
        using (document)
        {
            var prepared = new List<(int Page, PagePreparation How, CopyRejection Why)>();
            ((PdfiumDocument)document!).PagePrepared = (page, how, why) => prepared.Add((page, how, why));

            AssertShows([0], document, RenderPath.Bitmap, 0);
            AssertShows([1], document, RenderPath.Bitmap, 1);

            Assert.Equal(3, calls);
            Assert.Equal([(0, PagePreparation.Copy, CopyRejection.None), (1, PagePreparation.InPlace, CopyRejection.ObjectCountDiffers)], prepared);
        }
    }

    /// <summary>
    /// A form page whose damaged content swallows the drawing of its fields gains no object when it is flattened. It
    /// shares nothing with another page, so it is not refused: it prints without its fields, as it always did, after
    /// one import call.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_page_with_damaged_content_is_not_refused(bool copyFails)
    {
        byte[] pdf = PdfiumAssumptionTests.CreateAnnotatedPage(PdfiumAssumptionTests.PageContents.Stream, ["Widget"], content: "0 0 0 rg 10 10 20 20 re f (never closed");
        var imports = new List<int[]>();
        PageCopier copier = RecordingCopier(imports);
        using IPdfDocument document = Load(pdf, (doc, pages, at) => copier(doc, pages, at) && !copyFails);
        using FakePrintController controller = Controller();

        PrintResult result = Run(document, [0, 0], controller);

        Assert.True(result.Succeeded, result.Message);
        Assert.All(controller.Pages, sheet => Assert.True(Pixels.CountDark(sheet) > 100, "Expected the page's own square on every sheet."));
        Assert.Single(imports);
    }

    /// <summary>
    /// A see-through field, such as a highlight, is drawn once and no more. Pages that share the array but have a
    /// resource dictionary each (their own, or a copy of the one they inherit) do not draw each other's fields, but every flatten adds one more drawing of the page's
    /// own: the third page's field came out three times as dark. Every page must show the grey it has when it is
    /// printed alone, the first and the second time.
    /// </summary>
    [Theory]
    [InlineData(SharedResources.Inherited, RenderPath.Bitmap)]
    [InlineData(SharedResources.Inherited, RenderPath.DeviceContext)]
    [InlineData(SharedResources.Own, RenderPath.Bitmap)]
    [InlineData(SharedResources.Own, RenderPath.DeviceContext)]
    [InlineData(SharedResources.Indirect, RenderPath.Bitmap)]
    [InlineData(SharedResources.Indirect, RenderPath.DeviceContext)]
    public void A_see_through_field_is_as_light_as_on_a_page_printed_alone(SharedResources resources, RenderPath path)
    {
        byte[] pdf = Create(FourSeeThrough, resources);
        int[] alone = GreysOfPagesPrintedAlone(pdf, path);
        var prepared = new List<(int Page, PagePreparation How, CopyRejection Why)>();
        using IPdfDocument document = Load(pdf);
        ((PdfiumDocument)document).PagePrepared = (page, how, why) => prepared.Add((page, how, why));

        int[] first = [.. Enumerable.Range(0, 4).Select(page => FieldGrey(document, path, page)!.Value)];
        int[] second = [.. Enumerable.Range(0, 4).Select(page => FieldGrey(document, path, page)!.Value)];

        _output.WriteLine($"Grey of the field, alone: {string.Join(", ", alone)}; first pass: {string.Join(", ", first)}; second pass: {string.Join(", ", second)}");
        _output.WriteLine(string.Join(", ", prepared));
        Assert.Equal(alone, first);
        Assert.Equal(alone, second);
        Assert.Equal(
            [
                (0, PagePreparation.Copy, CopyRejection.None),
                (1, PagePreparation.PrivateCopy, CopyRejection.ObjectCountDiffers),
                (2, PagePreparation.PrivateCopy, CopyRejection.ObjectCountDiffers),
                (3, PagePreparation.PrivateCopy, CopyRejection.ObjectCountDiffers),
            ],
            prepared.Take(4));
    }

    /// <summary>
    /// The same PDF when private copies do not fit the budget, or nothing can be copied: whatever is drawn, in two
    /// rounds, shows its field as light as on a page printed alone, and the job stops with the message. The pages name
    /// their resources themselves; for pages that inherit them see the known limit below.
    /// </summary>
    [Theory]
    [InlineData(SharedResources.Own, NoCopies.CopyFails, 0, RenderPath.Bitmap)]
    [InlineData(SharedResources.Own, NoCopies.CopyFails, 0, RenderPath.DeviceContext)]
    [InlineData(SharedResources.Own, NoCopies.OverBudget, 0, RenderPath.Bitmap)]
    [InlineData(SharedResources.Own, NoCopies.OverBudget, 1, RenderPath.Bitmap)]
    [InlineData(SharedResources.Own, NoCopies.OverBudget, 1, RenderPath.DeviceContext)]
    [InlineData(SharedResources.Own, NoCopies.OverBudget, 2, RenderPath.Bitmap)]
    [InlineData(SharedResources.Indirect, NoCopies.CopyFails, 0, RenderPath.Bitmap)]
    [InlineData(SharedResources.Indirect, NoCopies.OverBudget, 1, RenderPath.Bitmap)]
    public void Without_enough_copies_no_see_through_field_is_drawn_darker(SharedResources resources, NoCopies reason, int importsThatFit, RenderPath path)
    {
        byte[] pdf = Create(FourSeeThrough, resources);
        int[] alone = GreysOfPagesPrintedAlone(pdf, path);

        IPdfDocument Open()
        {
            IPdfDocument opened = Load(pdf, reason == NoCopies.CopyFails ? (_, _, _) => false : null);
            ((PdfiumDocument)opened).CopyBudgetBytes = reason == NoCopies.CopyFails ? long.MaxValue : importsThatFit * (long)pdf.Length;
            return opened;
        }

        using (IPdfDocument document = Open())
        {
            int refused = 0;
            for (int draw = 0; draw < 8; draw++)
            {
                int page = draw % 4;
                int? grey = FieldGrey(document, path, page);
                _output.WriteLine($"Page {page + 1}: {(grey is null ? "refused" : grey)}");
                refused += grey is null ? 1 : 0;
                Assert.True(grey is null || grey == alone[page], $"Page {page + 1} shows its field with grey {grey} instead of {alone[page]}.");
            }

            Assert.True(refused > 0, "Expected a page to be refused.");
        }

        using (IPdfDocument document = Open())
        using (FakePrintController controller = Controller())
        {
            PrintResult result = Run(document, [0, 1, 2, 3], controller);
            AssertRefused(result, controller, controller.Pages.Count - 1);
        }
    }

    /// <summary>
    /// A known limit, documented in docs/usage.md and not wanted: pages that share the array, inherit their resources
    /// and are flattened themselves because nothing can be copied. Flattening costs each page its inherited image, and
    /// that lost object hides one repeated drawing: page 2 is drawn with its field twice, so darker. From page 3 on two
    /// drawings too many are found and the page is refused, and so are pages 1 and 2 when they are drawn again. No
    /// page shows another page's field. A job of the first two pages reports Ok; a longer one stops at page 3.
    /// </summary>
    [Theory]
    [InlineData(NoCopies.CopyFails, RenderPath.Bitmap)]
    [InlineData(NoCopies.CopyFails, RenderPath.DeviceContext)]
    [InlineData(NoCopies.OverBudget, RenderPath.Bitmap)]
    [InlineData(NoCopies.OverBudget, RenderPath.DeviceContext)]
    public void Known_limit_a_page_that_inherits_its_resources_and_is_flattened_itself_can_show_its_see_through_field_darker(NoCopies reason, RenderPath path)
    {
        byte[] pdf = Create(FourSeeThrough, SharedResources.Inherited);
        const int Once = 179, Twice = 125;
        Assert.Equal([Once, Once, Once, Once], GreysOfPagesPrintedAlone(pdf, path));

        IPdfDocument Open()
        {
            IPdfDocument opened = Load(pdf, reason == NoCopies.CopyFails ? (_, _, _) => false : null);
            ((PdfiumDocument)opened).CopyBudgetBytes = reason == NoCopies.CopyFails ? long.MaxValue : 0;
            return opened;
        }

        using (IPdfDocument document = Open())
        {
            var prepared = new List<(int Page, PagePreparation How)>();
            ((PdfiumDocument)document).PagePrepared = (page, how, _) => prepared.Add((page, how));

            int?[] first = [.. Enumerable.Range(0, 4).Select(page => FieldGrey(document, path, page))];
            int?[] second = [.. Enumerable.Range(0, 4).Select(page => FieldGrey(document, path, page))];

            Assert.Equal([Once, Twice, null, null], first);
            Assert.Equal([null, null, null, null], second);
            Assert.Equal(Enumerable.Range(0, 4).Select(page => (page, PagePreparation.InPlace)), prepared);
        }

        using (IPdfDocument document = Open())
        using (FakePrintController controller = Controller())
        {
            PrintResult result = Run(document, [0, 1], controller);
            Assert.True(result.Succeeded, result.Message);
        }

        using (IPdfDocument document = Open())
        using (FakePrintController controller = Controller())
        {
            AssertRefused(Run(document, [0, 1, 2, 3], controller), controller, 2);
        }
    }

    /// <summary>
    /// Pages whose dictionaries lack the required /Type entry print like any others, each with its own field, with
    /// content of their own and with one shared content array.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pages_without_a_type_entry_print_their_own_fields(bool sharedContentArray)
    {
        byte[] pdf = SharedResourceFixtureFactory.Create(4, images: 1, withFields: true, SharedResources.Indirect, sharedContentArray, FourInked, pageType: false);
        using IPdfDocument document = Load(pdf);
        using FakePrintController controller = Controller();

        AssertPrinted(Run(document, [0, 1, 2, 3], controller), controller, [0, 1, 2, 3], FourInked);
    }

    /// <summary>
    /// With a pdfium.dll that cannot count objects (not the bundled one) no copy can be checked, so the first form page
    /// is flattened itself and prints, also as a bitmap after the device context refused it and also twice. A later
    /// page could have been changed by that, which cannot be ruled out without a count, so it is refused.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void When_pages_cannot_be_counted_the_first_form_page_prints_and_a_later_page_is_refused(bool refuseDeviceContext)
    {
        IPdfDocument Open()
        {
            IPdfDocument opened = Load(Create(FourInked[..2], sharedContentArray: false));
            ((PdfiumDocument)opened).ObjectCounter = _ => -1;
            return new FakePdfDocument(opened) { RefuseDeviceContext = refuseDeviceContext };
        }

        using (IPdfDocument document = Open())
        using (FakePrintController controller = Controller())
        {
            AssertPrinted(Run(document, [0, 0], controller), controller, [0, 0], FourInked);
        }

        using (IPdfDocument document = Open())
        using (FakePrintController controller = Controller())
        {
            PrintResult result = Run(document, [0, 1], controller);
            AssertRefused(result, controller, 1);
            Assert.Contains("before the objects of this one were counted", result.Details);
        }
    }

    /// <summary>
    /// A page that could be counted before it was flattened itself and cannot be counted afterwards is refused: it is
    /// not known whether its fields are drawn twice. It is not tried again as a bitmap, which would be as unchecked.
    /// </summary>
    [Fact]
    public void A_page_that_cannot_be_counted_after_it_was_flattened_itself_is_refused()
    {
        IPdfDocument opened = LoadWithoutCopies([PageField.Inked], NoCopies.CopyFails);

        // A flattened page has no annotations left.
        ((PdfiumDocument)opened).ObjectCounter = page => PdfiumNative.FPDFPage_GetAnnotCount(page) == 0 ? -1 : PdfiumNative.FPDFPage_CountObjects(page);
        using var document = new FakePdfDocument(opened);
        using FakePrintController controller = Controller();

        PrintResult result = Run(document, [0], controller);

        AssertRefused(result, controller, 0);
        Assert.Contains("could not be counted after its own fields were flattened", result.Details);
        Assert.Equal([RenderKind.DeviceContext], document.Calls.Select(call => call.Kind));
    }

    /// <summary>
    /// The refusal reaches the job from both print paths: from the device context without a second try as a bitmap
    /// (which would fail the same way), and from the bitmap when the device context refuses every page.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refused_page_is_not_tried_again_as_a_bitmap(bool refuseDeviceContext)
    {
        using var document = new FakePdfDocument(LoadWithoutCopies([PageField.Inked, PageField.None], NoCopies.CopyFails)) { RefuseDeviceContext = refuseDeviceContext };
        using FakePrintController controller = Controller();

        AssertRefused(Run(document, [0, 1], controller), controller, 1);

        RenderKind[] expected = refuseDeviceContext ? [RenderKind.DeviceContext, RenderKind.Bitmap] : [RenderKind.DeviceContext];
        Assert.Equal(expected, document.Calls.Where(call => call.PageIndex == 1).Select(call => call.Kind));
    }

    /// <summary>
    /// Pages that do not share a content array are never refused: with content of their own, or with one content
    /// stream they all name directly, with copies or with every page flattened itself, all pages print the same
    /// picture twice. The pages share one resource dictionary, which flattening adds to.
    /// </summary>
    [Theory]
    [InlineData(false, null, RenderPath.Bitmap)]
    [InlineData(false, NoCopies.CopyFails, RenderPath.Bitmap)]
    [InlineData(false, NoCopies.OverBudget, RenderPath.Bitmap)]
    [InlineData(false, NoCopies.OverBudget, RenderPath.DeviceContext)]
    [InlineData(true, null, RenderPath.Bitmap)]
    [InlineData(true, NoCopies.CopyFails, RenderPath.Bitmap)]
    [InlineData(true, NoCopies.OverBudget, RenderPath.DeviceContext)]
    public void Pages_that_do_not_share_a_content_array_are_never_refused(bool sharedContentStream, NoCopies? reason, RenderPath path)
    {
        PageField[] fields = [PageField.Inked, PageField.None, PageField.Blank, PageField.Inked];
        byte[] pdf = SharedResourceFixtureFactory.Create(4, images: 1, withFields: true, SharedResources.Indirect, sharedContentArray: false, fields, sharedContentStream);
        var imports = new List<int[]>();
        using IPdfDocument document = Load(pdf, reason == NoCopies.CopyFails ? (_, _, _) => false : RecordingCopier(imports));
        if (reason == NoCopies.OverBudget)
        {
            ((PdfiumDocument)document).CopyBudgetBytes = pdf.Length - 1;
        }

        AssertTwoEqualRounds(document, path, fields);

        Assert.Equal(reason is null ? [[0, 2, 3]] : Array.Empty<int[]>(), imports);
        using FakePrintController controller = Controller();
        AssertPrinted(Run(document, [3, 2, 1, 0, 3], controller), controller, [3, 2, 1, 0, 3], fields);
    }

    /// <summary>
    /// A form page with a layer the PDF switches off is flattened itself. Neither it nor the plain page before it
    /// is refused, and both print the same picture twice.
    /// </summary>
    [Theory]
    [InlineData(RenderPath.Bitmap)]
    [InlineData(RenderPath.DeviceContext)]
    public void A_form_page_with_layers_and_the_page_next_to_it_are_never_refused(RenderPath path)
    {
        byte[] pdf = FormFixtureFactory.Create(new FormFixtureOptions { WithLeadingPlainPage = true, WithPageContent = true, WithResourceMarks = true, WithHiddenLayer = true });
        var prepared = new List<(int Page, PagePreparation How, CopyRejection Why)>();
        using IPdfDocument document = Load(pdf);
        ((PdfiumDocument)document).PagePrepared = (page, how, why) => prepared.Add((page, how, why));

        using Bitmap form = Render(document, path, 1);
        using Bitmap plain = Render(document, path, 0);
        using Bitmap formAgain = Render(document, path, 1);
        using Bitmap plainAgain = Render(document, path, 0);

        Assert.True(Pixels.CountDark(form) > 100 && Pixels.CountDark(plain) > 100, "Expected ink on both pages.");
        AssertSamePicture(form, formAgain);
        AssertSamePicture(plain, plainAgain);
        Assert.Equal([(1, PagePreparation.InPlace, CopyRejection.LooksDifferent), (0, PagePreparation.NoFormFields, CopyRejection.None)], prepared);
    }

    /// <summary>
    /// A page outside the planned ones: drawn before any page was flattened itself, it is counted then and guarded
    /// like the others. First asked for after that, nobody knows whether its content changed, and it is refused, also
    /// when it shares nothing. A print job plans all its pages, so this only happens to code that uses the engine
    /// directly.
    /// </summary>
    [Fact]
    public void An_unplanned_page_is_refused_once_a_page_was_flattened_itself()
    {
        byte[] pdf = Create(FourInked, sharedContentArray: false);
        using IPdfDocument document = Load(pdf, (_, _, _) => false);
        document.PlanToDraw([0, 1]);

        AssertShows([2], document, RenderPath.Bitmap, 2);
        AssertShows([0], document, RenderPath.Bitmap, 0);
        AssertShows([1], document, RenderPath.Bitmap, 1);
        AssertShows([2], document, RenderPath.Bitmap, 2);
        Assert.Null(FieldsShown(document, RenderPath.Bitmap, 3));
    }

    /// <summary>The whole way through the public facade: the refused page gives the new message in the user's language.</summary>
    [Theory]
    [InlineData("en", "Page 2 was not printed: it shares its content with another page of the PDF")]
    [InlineData("es", "No se imprimió la página 2: comparte su contenido con otra página del PDF")]
    public void PdfPrinter_returns_the_message_in_the_users_language(string culture, string start)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        byte[] pdf = Create([PageField.Inked, PageField.None]);
        using FakePrintController controller = Controller();

        PrintResult result = UiCulture.Run(culture, () => PdfPrinter.Print(
            pdf,
            new PrintOptions { PrinterName = TestPrinters.MicrosoftPrintToPdf },
            new PdfiumEngine(flattenPage: null, (_, _, _) => false),
            SystemPrinterCatalog.Instance,
            (doc, pages, settings, name, scale, token, _) => PrintJob.Run(doc, pages, settings, name, scale, token, controller)));

        Assert.StartsWith(start, result.Message);
        Assert.Equal(UiCulture.Run(culture, () => Messages.PageSharesContent(2)), result.Message);
        Assert.Equal(PrintStatus.UnknownError, result.Status);
        Assert.Contains(nameof(PageContentChangedException), result.Details);
    }

    /// <summary>The grey each page's field has when that page is the only one drawn from the document.</summary>
    private int[] GreysOfPagesPrintedAlone(byte[] pdf, RenderPath path)
    {
        var greys = new int[4];
        for (int page = 0; page < 4; page++)
        {
            using IPdfDocument document = Load(pdf);
            document.PlanToDraw([page]);
            greys[page] = FieldGrey(document, path, page)!.Value;
            Assert.InRange(greys[page], 150, 200);
        }

        return greys;
    }

    /// <summary>
    /// Draws a page and reads the grey in the middle of its own field; <see langword="null"/> when the engine refuses
    /// the page. The other pages' field places must be white.
    /// </summary>
    private int? FieldGrey(IPdfDocument document, RenderPath path, int page)
    {
        try
        {
            using Bitmap picture = path == RenderPath.Bitmap ? Render(document, path, page) : RenderOnMemoryDevice(document, page);
            int grey = 0;
            for (int p = 0; p < 4; p++)
            {
                Rectangle field = SharedResourceFixtureFactory.FieldOn(p).ToInnerPixels(Dpi, SharedResourceFixtureFactory.PageHeightPoints);
                int found = picture.GetPixel(field.Left + (field.Width / 2), field.Top + (field.Height / 2)).R;
                if (p == page)
                {
                    grey = found;
                }
                else
                {
                    Assert.Equal(255, found);
                }
            }

            return grey;
        }
        catch (PageContentChangedException ex)
        {
            _output.WriteLine($"Page {page + 1} refused: {ex.Message}");
            Assert.Equal(page, ex.PageIndex);
            return null;
        }
    }

    /// <summary>Four pages, each with a see-through field.</summary>
    private static readonly PageField[] FourSeeThrough = [PageField.SeeThrough, PageField.SeeThrough, PageField.SeeThrough, PageField.SeeThrough];

    /// <summary>Four pages, each with an inked field.</summary>
    private static readonly PageField[] FourInked = [PageField.Inked, PageField.Inked, PageField.Inked, PageField.Inked];

    /// <summary>Every way to have no copies, on both print paths.</summary>
    public static TheoryData<NoCopies, RenderPath> NoCopyCases() => new()
    {
        { NoCopies.CopyFails, RenderPath.Bitmap },
        { NoCopies.CopyFails, RenderPath.DeviceContext },
        { NoCopies.OverBudget, RenderPath.Bitmap },
        { NoCopies.OverBudget, RenderPath.DeviceContext },
    };

    /// <summary>A PDF whose pages all name one content array and one resource dictionary, one page per field kind.</summary>
    private static byte[] Create(PageField[] fields, SharedResources resources = SharedResources.Indirect, bool sharedContentArray = true) =>
        SharedResourceFixtureFactory.Create(fields.Length, images: 1, withFields: true, resources, sharedContentArray, fields);

    /// <summary>Opens a PDF with the real engine and, when given, a page copier of the test's own.</summary>
    private static IPdfDocument Load(byte[] pdf, PageCopier? copier = null)
    {
        Assert.Equal(PdfLoadStatus.Ok, new PdfiumEngine(flattenPage: null, copier).TryLoad(pdf, null, out IPdfDocument? document));
        return document!;
    }

    /// <summary>PDFium's page copy, recording the pages of each call.</summary>
    private static PageCopier RecordingCopier(List<int[]> calls) => (document, pageIndices, insertAt) =>
    {
        calls.Add([.. pageIndices]);
        return PdfiumNative.FPDF_ImportPagesByIndex(document, document, pageIndices, (uint)pageIndices.Length, insertAt) != 0;
    };

    /// <summary>A controller whose Letter sheets have one pixel per point, so a page at actual size keeps its pixels.</summary>
    private static FakePrintController Controller() => new(dpi: Dpi);

    /// <summary>Runs a print job over the pages, each in the middle of its sheet at actual size.</summary>
    private PrintResult Run(IPdfDocument document, int[] pages, FakePrintController controller, short copies = 1)
    {
        PrintResult result = PrintJob.Run(document, pages, TestPrinters.Settings(copies), "Shared content", ScaleMode.ActualSize, CancellationToken.None, controller);
        _output.WriteLine($"Job over pages {string.Join(", ", pages.Select(p => p + 1))}: {result.Status}, {result.PagesPrinted} pages. {result.Message} {result.Details?.Split('\n')[0]}");
        return result;
    }

    /// <summary>Fails unless the job is Ok and every sheet shows exactly the field its page should show.</summary>
    private void AssertPrinted(PrintResult result, FakePrintController controller, int[] pages, PageField[] fields)
    {
        Assert.Equal(PrintStatus.Ok, result.Status);
        Assert.Equal(pages.Length, result.PagesPrinted);
        Assert.Equal(pages.Length, controller.Pages.Count);
        for (int sheet = 0; sheet < pages.Length; sheet++)
        {
            Assert.Equal(OwnField(fields, pages[sheet]), FieldsOnSheet(controller.Pages[sheet], pages[sheet]));
        }
    }

    /// <summary>Fails unless the job was aborted because of the given page, with the message and details for it.</summary>
    private static void AssertRefused(PrintResult result, FakePrintController controller, int page)
    {
        Assert.Equal(PrintStatus.UnknownError, result.Status);
        Assert.False(result.Succeeded);
        Assert.Equal(Messages.PageSharesContent(page + 1), result.Message);
        Assert.Contains(nameof(PageContentChangedException), result.Details);
        Assert.Equal(0, result.PagesPrinted);
        Assert.True(controller.EndedWithCancel);
    }

    /// <summary>What a page should show in black: its own field if that one is inked, and nothing otherwise.</summary>
    private static int[] OwnField(PageField[] fields, int page) => fields[page] == PageField.Inked ? [page] : [];

    /// <summary>Whose fields the page in the middle of a sheet shows.</summary>
    private int[] FieldsOnSheet(Bitmap sheet, int page)
    {
        const int Width = SharedResourceFixtureFactory.PageWidthPoints, Height = SharedResourceFixtureFactory.PageHeightPoints;
        using Bitmap picture = sheet.Clone(new Rectangle((sheet.Width - Width) / 2, (sheet.Height - Height) / 2, Width, Height), sheet.PixelFormat);
        return FieldsIn(picture, page);
    }

    /// <summary>Draws all pages once and then all of them again, and fails unless both rounds are right and the same.</summary>
    private void AssertTwoEqualRounds(IPdfDocument document, RenderPath path, PageField[] fields)
    {
        var first = new List<Bitmap>();
        try
        {
            for (int page = 0; page < fields.Length; page++)
            {
                first.Add(Render(document, path, page));
                Assert.Equal(OwnField(fields, page), FieldsIn(first[page], page));
            }

            for (int page = 0; page < fields.Length; page++)
            {
                using Bitmap again = Render(document, path, page);
                AssertSamePicture(first[page], again);
            }
        }
        finally
        {
            first.ForEach(picture => picture.Dispose());
        }
    }

    /// <summary>Fails unless two pictures have the same colour in every pixel.</summary>
    private static void AssertSamePicture(Bitmap expected, Bitmap actual)
    {
        Assert.Equal(expected.Size, actual.Size);
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                if (expected.GetPixel(x, y) != actual.GetPixel(x, y))
                {
                    Assert.Fail($"The pictures differ at x {x}, y {y}: {expected.GetPixel(x, y)} and {actual.GetPixel(x, y)}.");
                }
            }
        }
    }

    /// <summary>Fails unless the page is drawn and shows exactly these pages' fields.</summary>
    private void AssertShows(int[] expected, IPdfDocument document, RenderPath path, int page)
    {
        int[]? shown = FieldsShown(document, path, page);
        Assert.NotNull(shown);
        Assert.Equal(expected, shown);
    }

    /// <summary>Opens a PDF of pages that share one content array, so that none of them can be copied.</summary>
    private static IPdfDocument LoadWithoutCopies(PageField[] fields, NoCopies reason)
    {
        byte[] pdf = Create(fields);
        IPdfDocument document = Load(pdf, reason == NoCopies.CopyFails ? (_, _, _) => false : null);
        if (reason == NoCopies.OverBudget)
        {
            ((PdfiumDocument)document).CopyBudgetBytes = pdf.Length - 1;
        }

        return document;
    }

    /// <summary>
    /// Draws a page and says whose fields it shows: the indexes of the pages whose field place is dark. A page that
    /// the engine refuses to draw gives <see langword="null"/>. The page's own image must always be there.
    /// </summary>
    private int[]? FieldsShown(IPdfDocument document, RenderPath path, int page)
    {
        Bitmap picture;
        try
        {
            picture = Render(document, path, page);
        }
        catch (PageContentChangedException ex)
        {
            _output.WriteLine($"Page {page + 1} refused: {ex.Message}");
            Assert.Equal(page, ex.PageIndex);
            return null;
        }

        using (picture)
        {
            return FieldsIn(picture, page);
        }
    }

    /// <summary>Whose fields a drawn page shows; fails when a field is only partly there, or the page's image is missing.</summary>
    private int[] FieldsIn(Bitmap picture, int page)
    {
        float height = SharedResourceFixtureFactory.PageHeightPoints;
        Rectangle image = SharedResourceFixtureFactory.ImageMark.ToInnerPixels(Dpi, height);
        Assert.Equal(image.Width * image.Height, Pixels.CountDarkIn(picture, image));

        var shown = new List<int>();
        for (int p = 0; p < 4; p++)
        {
            Rectangle field = SharedResourceFixtureFactory.FieldOn(p).ToInnerPixels(Dpi, height);
            int dark = Pixels.CountDarkIn(picture, field);
            Assert.True(dark == 0 || dark == field.Width * field.Height, $"Page {page + 1} shows part of page {p + 1}'s field: {dark} dark pixels.");
            if (dark > 0)
            {
                shown.Add(p);
            }
        }

        _output.WriteLine($"Page {page + 1} shows the fields of these pages: {(shown.Count == 0 ? "none" : string.Join(", ", shown.Select(p => p + 1)))}");
        return [.. shown];
    }

    /// <summary>
    /// Renders a page at <see cref="Dpi"/> on a memory device context with a white bitmap in it. The device context of
    /// <see cref="Graphics.GetHdc"/> on a bitmap will not do for see-through drawing: GDI+ hands out a nearly black
    /// buffer there to find out what was drawn, so whatever is blended with the paper is blended with black.
    /// </summary>
    private static Bitmap RenderOnMemoryDevice(IPdfDocument document, int page)
    {
        SizeF size = document.GetPageSizePoints(page);
        using var white = new Bitmap((int)size.Width, (int)size.Height, PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(white))
        {
            graphics.Clear(Color.White);
        }

        IntPtr bitmap = white.GetHbitmap();
        IntPtr hdc = CreateCompatibleDC(IntPtr.Zero);
        try
        {
            IntPtr previous = SelectObject(hdc, bitmap);
            try
            {
                document.RenderToDeviceContext(page, hdc, new Rectangle(0, 0, white.Width, white.Height), forPrinting: true, quarterTurns: 0);
            }
            finally
            {
                SelectObject(hdc, previous);
            }

            return Image.FromHbitmap(bitmap);
        }
        finally
        {
            DeleteDC(hdc);
            DeleteObject(bitmap);
        }
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    /// <summary>Renders a page at <see cref="Dpi"/>: as a bitmap, or on the device context of a white 24-bit bitmap.</summary>
    private static Bitmap Render(IPdfDocument document, RenderPath path, int page)
    {
        if (path == RenderPath.Bitmap)
        {
            return document.RenderToBitmap(page, Dpi, quarterTurns: 0);
        }

        SizeF size = document.GetPageSizePoints(page);
        var target = new Bitmap((int)size.Width, (int)size.Height, PixelFormat.Format24bppRgb);
        try
        {
            using Graphics graphics = Graphics.FromImage(target);
            graphics.Clear(Color.White);
            IntPtr hdc = graphics.GetHdc();
            try
            {
                document.RenderToDeviceContext(page, hdc, new Rectangle(0, 0, target.Width, target.Height), forPrinting: true, quarterTurns: 0);
            }
            finally
            {
                graphics.ReleaseHdc(hdc);
            }

            return target;
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }
}
