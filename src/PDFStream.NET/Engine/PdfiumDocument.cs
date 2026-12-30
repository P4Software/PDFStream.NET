using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PDFStream.NET.Diagnostics;

namespace PDFStream.NET.Engine;

/// <summary>
/// Flattens one loaded page's annotations into its content (PDFium's <c>FPDFPage_Flatten</c> in
/// production). A seam so tests can make flattening fail.
/// </summary>
/// <param name="page">The loaded page (an FPDF_PAGE).</param>
/// <param name="usage">FLAT_NORMALDISPLAY (0) or FLAT_PRINT (1).</param>
/// <returns>FLATTEN_FAIL (0), FLATTEN_SUCCESS (1) or FLATTEN_NOTHINGTODO (2).</returns>
internal delegate int PageFlattener(IntPtr page, int usage);

/// <summary>
/// Copies pages of a document, in one call, to a new position in the same document (PDFium's
/// <c>FPDF_ImportPagesByIndex</c>, with the document as both source and destination, in production). It is called
/// once for all pages with form fields, and again for a single page that needs a private copy. A seam so
/// tests can make copying fail, change the copies or count the calls.
/// </summary>
/// <param name="document">The document (an FPDF_DOCUMENT); the pages are copied within it.</param>
/// <param name="pageIndices">The pages to copy, in the order their copies are wanted.</param>
/// <param name="insertAt">Where the first copy goes, the others following it. PDFStream.NET passes the current
/// page count, which appends them.</param>
/// <returns><see langword="true"/> when PDFium made the copies.</returns>
internal delegate bool PageCopier(IntPtr document, int[] pageIndices, int insertAt);

/// <summary>How <see cref="PdfiumDocument"/> prepared a page for printing the first time it was drawn.</summary>
internal enum PagePreparation
{
    /// <summary>The page has no form fields; it is drawn exactly as PDFium draws it.</summary>
    NoFormFields,

    /// <summary>The page's fields were flattened into a copy of the page, which is drawn in its place.</summary>
    Copy,

    /// <summary>
    /// The page's fields were flattened into a copy of the page made in an import call of its own, because the copy
    /// made together with the others shares its content with them and had been changed by their flattening.
    /// </summary>
    PrivateCopy,

    /// <summary>
    /// The copy could not be used, so the fields were flattened into the page itself. A page that inherits its
    /// /Resources from the page tree loses what it draws through them (the documented limitation).
    /// </summary>
    InPlace,

    /// <summary>The fields could not be flattened at all; the page is drawn as it is, its fields blank.</summary>
    DrawnAsItIs,

    /// <summary>
    /// The page is not drawn at all: its copy showed that it shares its content array with other pages, and no private
    /// copy could be made. Every request for it throws <see cref="PageContentChangedException"/>.
    /// </summary>
    Refused,
}

/// <summary>
/// Why a page with form fields was not printed from the copy made together with the others
/// (<see cref="PagePreparation.PrivateCopy"/>, <see cref="PagePreparation.InPlace"/> or
/// <see cref="PagePreparation.DrawnAsItIs"/>); <see cref="None"/> when it was, or when it has no fields. For
/// <see cref="PagePreparation.Refused"/> it says why no private copy could be made: <see cref="OverBudget"/> or
/// <see cref="CopyFailed"/>.
/// </summary>
internal enum CopyRejection
{
    /// <summary>Nothing was rejected: the copy was used, or the page has no form fields.</summary>
    None,

    /// <summary>No copy was made: the PDF is larger than the copy budget, or than what is left of it.</summary>
    OverBudget,

    /// <summary>No copy of this page was made: it was not among the pages planned when the one copy was made.</summary>
    NotPlanned,

    /// <summary>No copy was made: the copy function failed or threw (for example, missing from pdfium.dll).</summary>
    CopyFailed,

    /// <summary>The copy is not exactly the size of the page.</summary>
    SizeDiffers,

    /// <summary>The copy could not be loaded.</summary>
    CopyNotLoaded,

    /// <summary>The copy carries fewer or more annotations than the page (a damaged reference drops them all).</summary>
    AnnotationsLost,

    /// <summary>
    /// The copy's content does not have the number of objects it should: as many as the page's before it is flattened,
    /// and at most one more afterwards. The copies share one content array, and flattening another copy added its
    /// drawing to it. A private copy is made instead; when that is not possible, the page is refused.
    /// </summary>
    ObjectCountDiffers,

    /// <summary>The copy and the page draw differently (layers are the known cause), or they could not be compared.</summary>
    LooksDifferent,

    /// <summary>Flattening the copy failed or changed its size.</summary>
    FlattenFailed,

    /// <summary>Form handling itself failed before any copy was looked at (no form-fill environment, or an error).</summary>
    FormHandlingFailed,
}

/// <summary>
/// A PDF opened by PDFium. Every native call is made while holding
/// <see cref="PdfiumLibrary.Sync"/>, so the document can be used from several threads.
/// </summary>
/// <remarks>
/// <para>
/// Form fields. PDFium's two page-drawing calls never draw form fields (widget annotations), so a filled-in
/// form would print blank. PDFStream.NET therefore prepares the pages with form fields inside its own in-memory
/// copy of the PDF (the caller's file or bytes are never changed):
/// </para>
/// <list type="number">
/// <item>The first time a page with fields is drawn, the pages about to be drawn (those named by
/// <see cref="PlanToDraw"/>, or every page) are looked at once to find the ones with fields. For each of them the
/// document's form-fill environment builds the appearances that are not stored in the file (an annotation without
/// one, or every field when the form says /NeedAppearances), so nothing that PDFium would draw on the fly is lost
/// when the annotations become page content.</item>
/// <item>All those pages are copied to the end of the in-memory document in one call
/// (<c>FPDF_ImportPagesByIndex</c> with the document as both source and destination). Each copy carries, written
/// on itself, what its page inherits from the page tree (MediaBox, CropBox, Rotate and Resources), and the copies
/// get their own copies of the objects the pages use. Because it is one call, an object that several pages share
/// (one /Resources dictionary for the whole document and its images, for example) is copied once, not once per
/// page. This is done at most once per document, and only when the PDF is no larger than the copy budget
/// (<see cref="DefaultCopyBudgetBytes"/>). The pages themselves are not flattened if it can be avoided: flattening
/// adds its result to the page's own /Resources, creating an empty one when the page inherits them, and that empty
/// dictionary hides the inherited fonts, images and XObjects, so the page content that uses them would disappear
/// from the paper.</item>
/// <item>When a page with fields is drawn for the first time, its copy is checked. It must carry as many
/// annotations as the page (PDFium's copy drops a whole annotation list when one entry cannot be resolved) and its
/// content must have as many objects (see "Pages that share one content array" below), and the copy and the page are
/// drawn small and compared (within a fixed pixel budget; a page too odd in size or
/// shape to compare counts as not verified). The copy is used only if it draws exactly the same pixels. It does
/// not when something on the page depends on which object it refers to rather than on what the object contains;
/// optional content (layers) is the known case, because the document's layer settings name the page's layer
/// objects, not the copy's, so a layer the PDF switches off would show on the copy.</item>
/// <item>The visible box of the copy is written onto it as its CropBox (flattening rewrites the MediaBox and the
/// CropBox from the page's own entries), and <c>FPDFPage_Flatten</c> with FLAT_PRINT draws every annotation
/// marked for printing into its content (fields not marked for printing are left out, as on paper).</item>
/// </list>
/// <para>
/// A page whose copy cannot be used for any reason has its fields flattened into the page itself instead, as
/// before the copy was introduced. No copy is made for a PDF over the budget, for a page outside the planned
/// ones, or when the copy function fails or is missing from pdfium.dll; a copy is not used when it is not
/// exactly the page's size, lost annotations, draws differently or could not be flattened. Flattening into the
/// page keeps its layers right; a page that also inherits its /Resources loses what it draws through them, which
/// is the documented limitation. Only when that fails too is the page drawn as it is (its fields blank, as
/// before form fields were handled). So a page whose fields cannot be prepared is still printed. The one exception
/// is a page that shares its content array with other pages and could show wrong field values, or could not be given a
/// copy of its own; it is refused, as described next.
/// </para>
/// <para>
/// From then on the copy (or the flattened page) is drawn for the page, through the vector path as before,
/// fields included. The copies lie after the last page the document reports, so no page index reaches them:
/// <see cref="PageCount"/> and the page sizes stay those of the PDF. Documents without form fields are never
/// touched. The cost falls on documents with fields only: every planned page is read once more to find the
/// fields, each page with fields is drawn twice at low resolution for the comparison and read twice more, and the
/// copies hold one copy of the objects those pages refer to (their raw data, at most what the PDF file holds)
/// until the document is closed. One thing is still repeated per page: an attribute a page inherits as a direct
/// value (a /Resources dictionary written inline on the /Pages node, for example) is cloned onto every copy, so
/// its parsed size counts once per page with fields (see <see cref="DefaultCopyBudgetBytes"/>, which does not
/// bound it); such dictionaries normally hold only a few references. XFA-only forms have no fields of this kind
/// and still print only their page content; the bundled PDFium is built without XFA.
/// </para>
/// <para>
/// Pages that share one content array. Several pages may name one and the same indirect /Contents array. PDFium's
/// flatten adds its drawing (<c>/FFTn Do</c>, with the first name that is free in the page's /XObject resources) to
/// that array in place, so every page that uses the array gets it as well, and draws the other page's fields when it
/// also shares the resources. The copies made in one import call share the cloned array in the same way. Left alone,
/// a page would print another page's field values and the result would be Ok. Pages with a resource dictionary each
/// (they inherit one that is written inline) use the same name for different drawings, so they do not draw each
/// other's fields but their own once more with every flatten, and a see-through field gets darker each time. Three
/// things prevent both:
/// </para>
/// <list type="number">
/// <item>A copy is used only if its content has as many objects as the page's. That also finds a field that leaves
/// no ink (a blank one, for example), which comparing pictures cannot. After it was flattened it may have one object
/// more, and no more: one flatten adds one object however many annotations it draws. More than that means that the
/// array already held a drawing with the same name, and that the page's own fields are drawn more than once. A copy
/// carries its resources on itself, so nothing hides what the flatten added.</item>
/// <item>A copy rejected for that reason is replaced by a private one: the page is imported once more, in a call of
/// its own, which gives the copy a content array nothing else uses. It is checked and flattened like the first copy.
/// Every import call can cost as much memory as the PDF is large, so all of them together, the first included, stay
/// within the copy budget. When the budget is used up, or the import fails, the page is refused with
/// <see cref="PageContentChangedException"/> and not flattened itself: its array is known to be shared by then, so
/// flattening it would change the other pages for certain, and could drop what the page draws through inherited
/// resources without a trace. A private copy that was made but cannot be used for another reason (layers, for
/// example) leaves the next step.</item>
/// <item>Flattening a page itself stays the last resort, and it is the one step that can change other pages. So the
/// objects of every page the document may still draw are counted before the first time it is done, and no page is
/// drawn, then or later, unless it still has the number of objects it had when it was read or prepared. A page that
/// has not is refused with <see cref="PageContentChangedException"/>, and the print job stops with a message that
/// names it. So is a page that gained more than one object when it was flattened itself, which cannot be undone. (A
/// copy that was changed later is first replaced by a private one, if possible.)</item>
/// </list>
/// <para>
/// What is left is a job that fails instead of printing wrong values: in a PDF whose pages share one content array,
/// when a private copy cannot be made, or when a page has to be flattened itself (no page could be copied, or its
/// copy draws differently because of layers). Pages that do not share a content array are never affected, because
/// nothing changes their number of objects but their own flattening. The rule is "at most one object more", not
/// "exactly one", because a flatten can also add none: damaged content (a string that is never closed, for example)
/// can swallow the drawing, so that the fields are missing on paper, as they always were on such a page. PDFium has
/// no call to give a page an array of its own, and none to tell which pages share one. One change is not noticed,
/// because it adds no object: flattening a page itself whose whole content is one stream wraps that stream in q and
/// Q, and if another page has the same stream in an array, followed by more content that relies on a scale or
/// position the stream leaves behind, that content is drawn elsewhere. It puts no field value on another page. And
/// one repeated drawing is not noticed: a page that inherits its /Resources loses the images and other objects it
/// draws through them when it is flattened itself (the limitation above), and the objects lost can hide the ones
/// gained. If the page shares its content array with a page that was flattened itself before, its own fields can then
/// be drawn more than once, and see-through ones print darker. That too shows no other page's value, and it is
/// accepted for a page that has lost part of its content already. With a pdfium.dll that cannot count objects (not
/// the bundled one, which can count every page it loads) no copy is used, the first page flattened itself prints, and
/// a later page that could not be counted is refused, with the technical reason in
/// <see cref="PrintResult.Details"/>. The behaviour of PDFium this rests on is pinned by
/// PdfiumAssumptionTests, and the results by SharedContentArrayTests.
/// </para>
/// </remarks>
internal sealed class PdfiumDocument : IPdfDocument
{
    /// <summary>A page whose form fields have not been looked at yet (see <see cref="_drawnFrom"/>).</summary>
    private const int NotPrepared = -1;

    /// <summary>The index <see cref="TryPrepareForPrinting"/> returns when the loaded page is drawn as it is.</summary>
    private const int DrawAsItIs = -1;

    /// <summary>The copy index of a page that has no copy (see <see cref="_copyOf"/>).</summary>
    private const int NoCopy = -1;

    /// <summary>The object count of a page that is not known (see <see cref="_pageObjects"/>).</summary>
    private const int NotCounted = -1;

    /// <summary>The resolution at which a page and its copy are drawn to check that they look the same.</summary>
    private const int ComparisonDpi = 72;

    /// <summary>The most pixels either comparison drawing may have; larger pages are compared at a lower resolution.</summary>
    internal const int ComparisonMaxPixels = 1_000_000;

    /// <summary>The most pixels either side of a comparison drawing may have, whatever the shape of the page.</summary>
    internal const int ComparisonMaxSide = 4096;

    /// <summary>The most bytes one comparison drawing may take (four per pixel, within the pixel budget).</summary>
    private const long ComparisonMaxBytes = 4L * ComparisonMaxPixels;

    /// <summary>
    /// The copy budget, in bytes (64 MB): the most that copying the pages with form fields before their fields are
    /// flattened may cost, counting the size of the PDF for every import call. One call serves almost every PDF, so
    /// this is the largest PDF whose pages are copied; a larger one has the fields of every page flattened into the
    /// page itself. A page that shares its content array with others can need a call of its own, which is made only
    /// while (calls made + 1) x (size of the PDF) stays within the budget; after that such a page is refused.
    /// </summary>
    /// <remarks>
    /// <para>
    /// PDFium cannot say how much its page copy takes, so the size of the PDF stands in for it. What it bounds is
    /// the copy of the objects the copied pages refer to (fonts, images, content streams, annotations): the one
    /// copy holds their raw, still compressed data once, which cannot be more than the file holds. The limit
    /// applies per document, so concurrent prints each have their own; forms and labels are almost always far
    /// smaller than 64 MB. A PDF larger than it loses little: flattening into the page itself is exactly right for a page
    /// that carries its own resources, and only a page that inherits them from the page tree loses what it draws
    /// through them.
    /// </para>
    /// <para>
    /// What it does not bound: a value a page inherits directly (written inline on a /Pages node rather than as a
    /// separate object, typically a /Resources dictionary) is cloned onto the copy of every page with fields, in
    /// PDFium's parsed form, which takes far more memory than its text. Normally such a dictionary holds only a
    /// few references and costs a few kilobytes per page. A deliberately inflated one does not: measured on x64
    /// with PDFium 160.0.8165 and again with 162.0.8244, an inline array of 100,000 numbers (195 KB of text)
    /// inherited by 100 pages with fields, in a PDF of just over 1 MB, grew private memory by about 600 MB while
    /// the pages were drawn.
    /// </para>
    /// </remarks>
    internal const long DefaultCopyBudgetBytes = 64L * 1024 * 1024;

    private readonly PdfiumDocumentHandle _handle;
    private readonly PageFlattener _flattenPage;
    private readonly PageCopier _copyPage;

    // For each page the caller can see, which page of PDFium's document is drawn for it: NotPrepared until the
    // page is first drawn, then the page itself, or the index of its printable copy when it has form fields.
    // Read and written only while holding PdfiumLibrary.Sync, so the work is done once per page however often
    // and from however many threads the page is drawn (copies, the bitmap fallback).
    private readonly int[] _drawnFrom;

    // For each page, the index of its unflattened copy once the one copy of the pages with fields has been made,
    // or NoCopy. Read and written only while holding PdfiumLibrary.Sync.
    private readonly int[] _copyOf;

    // For each page, whether the form-fill environment has already built its missing appearances. Read and
    // written only while holding PdfiumLibrary.Sync.
    private readonly bool[] _appearancesBuilt;

    // For each page, how many objects its own content has: as it was read, or, once the page itself was flattened, as
    // it was afterwards. NotCounted until known. A page that has another number when it is loaded again was changed
    // by the flattening of another page (see the class remarks). Read and written only while holding
    // PdfiumLibrary.Sync.
    private readonly int[] _pageObjects;

    // The same for the flattened copy that is drawn for a page. Read and written only while holding
    // PdfiumLibrary.Sync.
    private readonly int[] _copyObjects;

    // Whether a page itself has been flattened (or PDFium was asked to), the one step that can change the content of
    // other pages. Read and written only while holding PdfiumLibrary.Sync.
    private bool _flattenedInPlace;

    // The page that was flattened itself most recently (meaningful only when _flattenedInPlace is set). Read and written
    // only while holding PdfiumLibrary.Sync.
    private int _lastFlattenedInPlace;

    // Per page: why no private copy could be made for a page that needs one, or None. Such a page is refused every
    // time; trying again would find its shared copy flattened already and mistake that for another problem. Read and
    // written only while holding PdfiumLibrary.Sync.
    private readonly CopyRejection[] _noPrivateCopy;

    // How many import calls have been made, each charged with the size of the PDF. Read and written only while
    // holding PdfiumLibrary.Sync.
    private long _importCalls;

    // The size of the PDF, which stands in for the cost of the copy (see DefaultCopyBudgetBytes).
    private readonly long _sourceLength;

    // The pages PlanToDraw named (null: every page), and whether the one copy has been attempted. Read and
    // written only while holding PdfiumLibrary.Sync.
    private int[]? _plannedPages;
    private bool _copyAttempted;

    // What became of the one copy, for the reason a page without a copy reports. Read and written only while
    // holding PdfiumLibrary.Sync.
    private CopyOutcome _copyOutcome = CopyOutcome.NotAttempted;

    // The report of the job this document is drawn for, or null when nobody listens to its events. Set before the first
    // page is drawn.
    private JobReport? _report;

    // What there is to report about the page being drawn, kept until the lock is released (see DrawPage). Read and written
    // only while holding PdfiumLibrary.Sync.
    private PageFindings _findings;

    /// <summary>
    /// Wraps an open handle. The caller must hold <see cref="PdfiumLibrary.Sync"/>, because the page
    /// count is read from PDFium here, once, instead of on every access.
    /// </summary>
    /// <param name="handle">The open document; this object takes ownership of it.</param>
    /// <param name="flattenPage">How a page's annotations are flattened; <see langword="null"/> uses
    /// PDFium's <c>FPDFPage_Flatten</c>. Tests pass one that fails.</param>
    /// <param name="copyPage">How the pages with form fields are copied within the document, in one call, before
    /// they are flattened; <see langword="null"/> uses PDFium's <c>FPDF_ImportPagesByIndex</c>. Tests pass one that
    /// fails, changes the copies or counts the calls.</param>
    internal PdfiumDocument(PdfiumDocumentHandle handle, PageFlattener? flattenPage = null, PageCopier? copyPage = null)
    {
        _handle = handle;
        _flattenPage = flattenPage ?? PdfiumNative.FPDFPage_Flatten;
        _copyPage = copyPage ?? CopyWithinDocument;

        // Read once: the printable copies of form pages are added after the last page, and must never become
        // visible as extra pages.
        PageCount = PdfiumNative.FPDF_GetPageCount(handle.DangerousGetHandle());
        _drawnFrom = new int[Math.Max(0, PageCount)];
        Array.Fill(_drawnFrom, NotPrepared);
        _copyOf = new int[_drawnFrom.Length];
        Array.Fill(_copyOf, NoCopy);
        _appearancesBuilt = new bool[_drawnFrom.Length];
        _pageObjects = new int[_drawnFrom.Length];
        Array.Fill(_pageObjects, NotCounted);
        _copyObjects = new int[_drawnFrom.Length];
        _noPrivateCopy = new CopyRejection[PageCount];
        Array.Fill(_copyObjects, NotCounted);
        _sourceLength = handle.SourceLength;
    }

    /// <inheritdoc/>
    public int PageCount { get; }

    /// <summary>
    /// Test hook: called with the pixel width and height of every picture drawn to compare a form page with its
    /// copy, just before it is drawn, while the PDFium lock is held. Lets a test check that the comparison never
    /// draws more than its budget, whatever the page size. <see langword="null"/> (the default) in production.
    /// </summary>
    internal Action<int, int>? ComparisonRendered { get; set; }

    /// <summary>
    /// The copy budget of this document in bytes: <see cref="DefaultCopyBudgetBytes"/> unless a test lowers it to
    /// see what happens to a PDF over the budget. Set it before the first page is drawn.
    /// </summary>
    internal long CopyBudgetBytes { get; set; } = DefaultCopyBudgetBytes;

    /// <summary>
    /// How the objects of a loaded page are counted: PDFium's <c>FPDFPage_CountObjects</c> unless a test puts one that
    /// fails (a negative number) in its place. The bundled build can count every page it loads, so this cannot be shown
    /// with a PDF. Set it before the first page is drawn.
    /// </summary>
    internal Func<IntPtr, int> ObjectCounter { get; set; } = PdfiumNative.FPDFPage_CountObjects;

    /// <summary>
    /// Whether there is memory to draw a page of this many device pixels by way of bitmaps:
    /// <see cref="DrawingMemory.IsAvailableFor"/> unless a test puts another answer in its place. Asked while the PDFium
    /// lock is held, and only for a page that may need it.
    /// </summary>
    internal Func<Size, bool> HasDrawingMemory { get; set; } = DrawingMemory.IsAvailableFor;

    /// <summary>
    /// Test hook: called once for every page, the first time it is drawn, with how it was prepared and, for a page
    /// with form fields that was not printed from the copy made together with the others, why. Called once more for a
    /// page whose copy was changed later by the flattening of another copy, when a private copy takes its place. A page
    /// refused because no private copy could be made is reported once, as <see cref="PagePreparation.Refused"/> with
    /// the reason, just before the exception; asking for it again throws without a call. The other refusals have no
    /// report of their own: a page changed by another is refused before it is prepared (no call), a page that draws
    /// its fields twice after it was flattened itself has been reported as <see cref="PagePreparation.InPlace"/>, and
    /// a changed copy that cannot be replaced keeps the report from when it was first drawn.
    /// Called while the PDFium lock is held, so it must not call back into the document. <see langword="null"/> (the
    /// default) in production, where the same is reported as an event, after the lock is released (see
    /// <see cref="ReportTo"/>).
    /// </summary>
    internal Action<int, PagePreparation, CopyRejection>? PagePrepared { get; set; }

    /// <inheritdoc/>
    /// <remarks>
    /// Only the first call before the pages with form fields are prepared counts: those pages are found among
    /// the planned ones (instead of among every page of the PDF) and copied together. Nothing is read from the PDF
    /// here, so a document without form fields costs nothing. A page outside the planned ones can still be drawn,
    /// except when it is first asked for after another page was flattened itself: it was not counted before that, so
    /// nothing can show that it does not carry the other page's fields, and it is refused
    /// (<see cref="PageContentChangedException"/>). Counting every page of the PDF just in case would make a job of
    /// two pages read a thousand. A print job plans all its pages, so this never happens to one.
    /// </remarks>
    public void PlanToDraw(IReadOnlyList<int> pageIndices)
    {
        if (pageIndices is null)
        {
            return;
        }

        lock (PdfiumLibrary.Sync)
        {
            if (_copyAttempted || _plannedPages is not null)
            {
                return;
            }

            // In the order given, each page once, and only pages that exist.
            var seen = new HashSet<int>();
            var planned = new List<int>(pageIndices.Count);
            foreach (int index in pageIndices)
            {
                if ((uint)index < (uint)PageCount && seen.Add(index))
                {
                    planned.Add(index);
                }
            }

            _plannedPages = [.. planned];
        }
    }

    /// <inheritdoc/>
    public void ReportTo(JobReport report) => _report = report;

    /// <inheritdoc/>
    public SizeF GetPageSizePoints(int pageIndex)
    {
        ValidatePageIndex(pageIndex);

        lock (PdfiumLibrary.Sync)
        {
            return UseHandle(document =>
            {
                if (PdfiumNative.FPDF_GetPageSizeByIndexF(document, pageIndex, out PdfiumNative.FsSizeF size) == 0)
                {
                    throw new InvalidOperationException($"PDFium could not read the size of page {pageIndex + 1}.");
                }

                return new SizeF(size.Width, size.Height);
            });
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// The origin of the device context is moved to the top-left corner of the page, and PDFium draws at (0, 0). It has
    /// to: PDFium draws a page with an image mask, or with a blend mode other than Normal and Multiply, into a bitmap of
    /// the page's size first, at the offset it was given, and then puts that bitmap on the device context at (0, 0)
    /// whatever the offset was. With the offset passed on, such a page lost a strip as wide as the offset on the right
    /// and at the bottom, or all of it (<c>FPDF_RenderPage</c> in fpdf_view.cpp, PDFium 162.0.8244; also measured).
    /// Every other page lands on the same pixels either way.
    /// </para>
    /// <para>
    /// For such a page PDFium allocates 4 bytes for every pixel of <paramref name="destinationPixels"/>, and on a
    /// printer twice that, wherever the rectangle lies, so the caller must not pass one that is far larger than the
    /// sheet. When the first bitmap cannot be allocated PDFium says so. When the second one cannot, or when GDI has no room
    /// left to pass the picture on, it reports success and the sheet stays blank. So for a page that can take that way
    /// (<see cref="MayNeedBitmaps"/>) this method first checks that the memory can be had, and says that it could not draw
    /// when it cannot. That leaves only a race: another thread of the program can take the memory between the check and
    /// PDFium's own allocation.
    /// </para>
    /// </remarks>
    public void RenderToDeviceContext(int pageIndex, IntPtr hdc, Rectangle destinationPixels, bool forPrinting, int quarterTurns)
    {
        ValidatePageIndex(pageIndex);
        ValidateQuarterTurns(quarterTurns);
        if (hdc == IntPtr.Zero)
        {
            throw new ArgumentException("A device context is required.", nameof(hdc));
        }

        if (destinationPixels.Width <= 0 || destinationPixels.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(destinationPixels), destinationPixels, "The destination rectangle must have a positive width and height.");
        }

        int flags = PdfiumNative.RenderAnnotations | (forPrinting ? PdfiumNative.RenderForPrinting : 0);

        DrawPage(pageIndex, page =>
        {
            if (MayNeedBitmaps(page) && !HasDrawingMemory(destinationPixels.Size))
            {
                throw new NoDrawingMemoryException(pageIndex);
            }

            // PDFium adds the page's own /Rotate to this rotation itself, so quarterTurns is
            // relative to the page as it is displayed (0 draws it exactly as a viewer shows it).
            bool rendered = GdiNative.WithOrigin(
                hdc,
                destinationPixels.Location,
                () => PdfiumNative.FPDF_RenderPage(
                    hdc,
                    page,
                    0,
                    0,
                    destinationPixels.Width,
                    destinationPixels.Height,
                    quarterTurns,
                    flags) != 0,
                out WindowsCallFailure? failure);
            if (!rendered)
            {
                _findings.FailedCall = failure;
                throw new InvalidOperationException($"PDFium could not draw page {pageIndex + 1} on the device context.");
            }
        });
    }

    /// <summary>
    /// Whether PDFium may draw this page on a device context by way of bitmaps of the page's size. It never says no for a
    /// page PDFium does that with, but it says yes for some that PDFium draws directly.
    /// </summary>
    /// <remarks>
    /// <c>FPDF_RenderPage</c> does it for a page that needs background alpha, which is exactly what
    /// <c>FPDFPage_HasTransparency</c> returns, and for a page with an image mask, which no public function tells. The
    /// parser notes an image mask only right after it has added the image to the objects of the content it is reading
    /// (<c>AddImageMaskBoundingBox</c> in cpdf_streamcontentparser.cpp, for image XObjects and inline images), and the
    /// content of a form XObject, a pattern or a Type 3 glyph is read into an object list of its own and its masks are
    /// not passed on. So a page with an image mask always has an image among its top-level objects. Whether that image is
    /// a mask can only be learned by decoding it, which is not worth it. Read at chromium/8244; PdfiumAssumptionTests pins it.
    /// </remarks>
    /// <param name="page">The loaded page that is about to be drawn.</param>
    internal static bool MayNeedBitmaps(IntPtr page)
    {
        if (PdfiumNative.FPDFPage_HasTransparency(page) != 0)
        {
            return true;
        }

        int count = PdfiumNative.FPDFPage_CountObjects(page);
        for (int i = 0; i < count; i++)
        {
            if (PdfiumNative.FPDFPageObj_GetType(PdfiumNative.FPDFPage_GetObject(page, i)) == PdfiumNative.PageObjectImage)
            {
                return true;
            }
        }

        return count < 0;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The page is rendered with the printing flag. It serves to check printed output, so it must look exactly like the
    /// device-context path with <c>forPrinting: true</c>. Printing itself uses <see cref="RenderRegion"/>, because the
    /// size of this bitmap is whatever the PDF says.
    /// </remarks>
    public Bitmap RenderToBitmap(int pageIndex, int dpi, int quarterTurns)
    {
        ValidatePageIndex(pageIndex);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi);
        ValidateQuarterTurns(quarterTurns);

        // A quarter turn either way lays the page on its side, so the bitmap swaps width and height.
        SizeF sizePoints = GetPageSizePoints(pageIndex);
        bool sideways = quarterTurns % 2 == 1;
        int width = ToPixels(sideways ? sizePoints.Height : sizePoints.Width, dpi);
        int height = ToPixels(sideways ? sizePoints.Width : sizePoints.Height, dpi);

        Bitmap bitmap = RenderRegion(pageIndex, new Size(width, height), new Rectangle(0, 0, width, height), quarterTurns);
        bitmap.SetResolution(dpi, dpi);
        return bitmap;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The page is rendered with the printing flag, like every page this library draws, so that a page printed as
    /// pictures looks like one printed as drawing commands.
    /// </remarks>
    public Bitmap RenderRegion(int pageIndex, Size pagePixels, Rectangle region, int quarterTurns)
    {
        ValidatePageIndex(pageIndex);
        ValidateQuarterTurns(quarterTurns);
        if (pagePixels.Width <= 0 || pagePixels.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pagePixels), pagePixels, "The page must have a positive width and height.");
        }

        if (region.Width <= 0 || region.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(region), region, "The region must have a positive width and height.");
        }

        var bitmap = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
        try
        {
            BitmapData pixels = bitmap.LockBits(new Rectangle(Point.Empty, region.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                DrawPage(pageIndex, page => RenderInto(page, pixels, pageIndex, new Rectangle(-region.X, -region.Y, pagePixels.Width, pagePixels.Height), quarterTurns));
            }
            finally
            {
                bitmap.UnlockBits(pixels);
            }

            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>Closes the document and frees its native memory. Safe to call more than once.</summary>
    public void Dispose() => _handle.Dispose();

    /// <summary>Converts a length in points to whole pixels at <paramref name="dpi"/>, never less than one.</summary>
    private static int ToPixels(float points, int dpi)
    {
        double pixels = Math.Round(points * dpi / 72.0, MidpointRounding.AwayFromZero);
        if (pixels > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(dpi), dpi, "The page is too large to render at this resolution.");
        }

        return Math.Max(1, (int)pixels);
    }

    /// <summary>
    /// Points PDFium at the locked GDI+ pixels, paints them white and renders the page into them.
    /// Must be called while holding <see cref="PdfiumLibrary.Sync"/>.
    /// </summary>
    /// <param name="page">The loaded page.</param>
    /// <param name="pixels">The locked pixels.</param>
    /// <param name="pageIndex">The page's index, for the message.</param>
    /// <param name="placement">Where the whole page lies, in pixels from the top-left corner of the bitmap. PDFium draws
    /// only what falls inside the bitmap.</param>
    /// <param name="quarterTurns">Extra clockwise quarter turns.</param>
    private static void RenderInto(IntPtr page, BitmapData pixels, int pageIndex, Rectangle placement, int quarterTurns)
    {
        // PDFium draws straight into the GDI+ bitmap's memory (same BGRA layout), so no pixel copy
        // is needed. Destroying the PDFium bitmap afterwards leaves that memory untouched.
        IntPtr pdfBitmap = PdfiumNative.FPDFBitmap_CreateEx(pixels.Width, pixels.Height, PdfiumNative.BitmapFormatBgra, pixels.Scan0, pixels.Stride);
        if (pdfBitmap == IntPtr.Zero)
        {
            throw new InvalidOperationException($"PDFium could not create a {pixels.Width} x {pixels.Height} bitmap for page {pageIndex + 1}.");
        }

        try
        {
            // PDF pages have no background of their own: without white paper underneath, every
            // area the page does not paint would stay transparent black.
            PdfiumNative.FPDFBitmap_FillRect(pdfBitmap, 0, 0, pixels.Width, pixels.Height, PdfiumNative.ColorWhite);
            PdfiumNative.FPDF_RenderPageBitmap(
                pdfBitmap,
                page,
                placement.X,
                placement.Y,
                placement.Width,
                placement.Height,
                quarterTurns,
                PdfiumNative.RenderAnnotations | PdfiumNative.RenderForPrinting);
        }
        finally
        {
            PdfiumNative.FPDFBitmap_Destroy(pdfBitmap);
        }
    }

    /// <summary>
    /// Runs <see cref="WithPage"/> under the PDFium lock, and raises the events about the page once the lock is released:
    /// a listener runs inside the call that raises an event, and a slow one must not hold up every other print in the
    /// process. They are raised whether or not the page could be drawn.
    /// </summary>
    private void DrawPage(int pageIndex, Action<IntPtr> action)
    {
        PageFindings findings = default;
        try
        {
            lock (PdfiumLibrary.Sync)
            {
                try
                {
                    WithPage(pageIndex, action);
                }
                finally
                {
                    findings = _findings;
                    _findings = default;
                }
            }
        }
        finally
        {
            if (_report is not null)
            {
                Report(_report, pageIndex, findings);
            }
        }
    }

    /// <summary>Raises the events about a page. The PDFium lock must not be held.</summary>
    private static void Report(JobReport report, int pageIndex, PageFindings findings)
    {
        if (findings.Preparation != PagePreparation.NoFormFields)
        {
            report.FormPagePrepared(pageIndex, findings.Preparation, findings.Rejection);
        }

        if (findings.FailedCall is WindowsCallFailure failure)
        {
            report.WindowsCallFailed(failure);
        }
    }

    /// <summary>
    /// Passes on how a page was prepared: to the test hook at once, and to the event that is raised when the lock is
    /// released. Must be called while holding <see cref="PdfiumLibrary.Sync"/>.
    /// </summary>
    private void Prepared(int pageIndex, PagePreparation how, CopyRejection why)
    {
        _findings.Preparation = how;
        _findings.Rejection = why;
        PagePrepared?.Invoke(pageIndex, how, why);
    }

    /// <summary>
    /// Loads what is drawn for a page (the page itself, or its printable copy once it has one), prepares the
    /// page the first time it is drawn (see the class remarks), runs <paramref name="action"/> on it and always
    /// closes it again. Must be called while holding <see cref="PdfiumLibrary.Sync"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">PDFium could not load the page.</exception>
    /// <exception cref="PageContentChangedException">The page could show another page's fields, or its own more than
    /// once.</exception>
    private void WithPage(int pageIndex, Action<IntPtr> action)
    {
        UseHandle(document =>
        {
            ThrowIfNoPrivateCopy(pageIndex);
            int drawnFrom = _drawnFrom[pageIndex];
            bool firstDraw = drawnFrom == NotPrepared;
            IntPtr page = LoadPage(document, firstDraw ? pageIndex : drawnFrom, pageIndex);
            try
            {
                if (!firstDraw && drawnFrom != pageIndex)
                {
                    if (CountObjects(page) != _copyObjects[pageIndex])
                    {
                        IntPtr replacement = ReplaceChangedCopy(document, pageIndex);
                        PdfiumNative.FPDF_ClosePage(page);
                        page = replacement;
                    }
                }
                else
                {
                    // Before anything else is done with it: a page that carries another page's fields must not be
                    // drawn, and must not be flattened either, which would make its present content the expected one.
                    RecordObjectCount(pageIndex, page);
                    ThrowIfContentChanged(pageIndex, page);
                }

                if (firstDraw)
                {
                    // Marked before the work, so a page whose preparation fails is drawn as it is and not
                    // tried again on every copy.
                    _drawnFrom[pageIndex] = pageIndex;

                    // The page loaded above serves the form-field check, so a page without fields is loaded
                    // and parsed only once, as before form fields were handled.
                    (int drawFrom, PagePreparation how, CopyRejection why) = TryPrepareForPrinting(document, pageIndex, page);
                    if (how == PagePreparation.Refused)
                    {
                        _noPrivateCopy[pageIndex] = why;
                    }

                    Prepared(pageIndex, how, why);
                    ThrowIfNoPrivateCopy(pageIndex);

                    // If this reload fails (the flattened page or copy cannot be loaded again), the unflattened
                    // page loaded above is drawn: its form fields stay blank and the print still reports Ok.
                    // That is accepted: it is practically unreachable, because the same index was loaded
                    // moments ago under the same lock, and a blank-fields page is what printing did before form
                    // fields were handled at all. Its content was checked above, so it shows no other page's fields.
                    IntPtr prepared = drawFrom == DrawAsItIs ? IntPtr.Zero : PdfiumNative.FPDF_LoadPage(document, drawFrom);
                    if (prepared != IntPtr.Zero)
                    {
                        PdfiumNative.FPDF_ClosePage(page);
                        page = prepared;
                        DrawFromNowOn(pageIndex, drawFrom, prepared);
                    }
                }

                action(page);
            }
            finally
            {
                PdfiumNative.FPDF_ClosePage(page);
            }

            return 0;
        });
    }

    /// <summary>
    /// Refuses a page that shares its content array with other pages and could not be given a copy of its own. Must be
    /// called while holding <see cref="PdfiumLibrary.Sync"/>.
    /// </summary>
    /// <param name="pageIndex">The page.</param>
    /// <exception cref="PageContentChangedException">No private copy could be made for the page.</exception>
    private void ThrowIfNoPrivateCopy(int pageIndex)
    {
        CopyRejection why = _noPrivateCopy[pageIndex];
        if (why != CopyRejection.None)
        {
            string cause = why == CopyRejection.OverBudget ? "the copy budget is used up" : "the call that copies the page failed";
            throw new PageContentChangedException(pageIndex, $"it shares its content array with another page, and it could not be given a copy of its own because {cause} ({why}).");
        }
    }

    /// <summary>Loads a page or throws the engine's documented "could not draw" exception.</summary>
    /// <param name="document">The document.</param>
    /// <param name="index">The page of PDFium's document to load: the page itself or its printable copy.</param>
    /// <param name="pageIndex">The page the caller asked for, which is the one the message names.</param>
    private static IntPtr LoadPage(IntPtr document, int index, int pageIndex)
    {
        IntPtr page = PdfiumNative.FPDF_LoadPage(document, index);
        if (page == IntPtr.Zero)
        {
            throw new InvalidOperationException($"PDFium could not load page {pageIndex + 1}; the page may be damaged.");
        }

        return page;
    }

    /// <summary>
    /// How many objects the content of a loaded page has. Must be called while holding
    /// <see cref="PdfiumLibrary.Sync"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">PDFium could not say. A failure must never look like a number,
    /// or two pages that could not be counted would pass as equal.</exception>
    private int CountObjects(IntPtr page)
    {
        int count = ObjectCounter(page);
        return count >= 0 ? count : throw new InvalidOperationException("PDFium could not count the objects of a page.");
    }

    /// <summary>
    /// Remembers how many objects a page has, if that is not known yet and the page is still as it was read. It costs
    /// next to nothing on a page that is loaded anyway. Must be called while holding <see cref="PdfiumLibrary.Sync"/>.
    /// Never throws: a page that could not be counted is refused later, if it comes to that
    /// (<see cref="ThrowIfContentChanged"/>).
    /// </summary>
    /// <param name="pageIndex">The page.</param>
    /// <param name="page">The page itself, loaded (not its copy).</param>
    private void RecordObjectCount(int pageIndex, IntPtr page)
    {
        if (_flattenedInPlace || _pageObjects[pageIndex] != NotCounted)
        {
            return;
        }

        try
        {
            _pageObjects[pageIndex] = CountObjects(page);
        }
        catch (Exception)
        {
            // For example a pdfium.dll without FPDFPage_CountObjects. As long as no page is flattened itself, no page
            // can have changed, and the count is not needed.
        }
    }

    /// <summary>
    /// Refuses a page whose content is not what it was when the page was read, or when it was flattened itself. Must be
    /// called while holding <see cref="PdfiumLibrary.Sync"/>.
    /// </summary>
    /// <param name="pageIndex">The page.</param>
    /// <param name="page">The page itself, loaded (not its copy).</param>
    /// <exception cref="PageContentChangedException">The page has another number of objects, or it was never counted
    /// (it was not planned, see <see cref="PlanToDraw"/>), so it could show another page's fields.</exception>
    private void ThrowIfContentChanged(int pageIndex, IntPtr page)
    {
        int expected = _pageObjects[pageIndex];
        if (expected == NotCounted)
        {
            if (!_flattenedInPlace || _lastFlattenedInPlace == pageIndex)
            {
                // Nothing has been done yet that could have changed the page, or nothing since it was flattened itself.
                return;
            }

            throw new PageContentChangedException(pageIndex, "another page was flattened before the objects of this one were counted, so it is not known whether its content changed.");
        }

        int found = CountObjects(page);
        if (found != expected)
        {
            throw new PageContentChangedException(pageIndex, $"its content has {found} objects instead of {expected} since the fields of another page were flattened, so the two share one content array.");
        }
    }

    /// <summary>
    /// The most objects a page or copy may have after it was flattened: one more than before, because one flatten adds
    /// one object. More means that its content array already held a drawing with the same name, left by the flattening
    /// of another page that shares the array, so its own fields are drawn more than once. Fewer is possible and is let
    /// pass: damaged content can swallow the drawing, which has nothing to do with another page. (On a page flattened
    /// itself that inherits its /Resources, lost objects can hide gained ones; see the class remarks.)
    /// </summary>
    private static int MostObjectsAfterFlattening(int before) => before + 1;

    /// <summary>
    /// Counts the objects of a page that was just flattened itself, and refuses the page when it draws its fields more
    /// than once. A refused page keeps its recorded number of objects, so it is refused again whenever it is asked for.
    /// Must be called while holding <see cref="PdfiumLibrary.Sync"/>.
    /// </summary>
    /// <param name="pageIndex">The page.</param>
    /// <param name="flattened">The page itself, loaded after it was flattened.</param>
    /// <returns>The number of objects the page has from now on, or <see cref="NotCounted"/> when there was no number
    /// from before.</returns>
    /// <exception cref="PageContentChangedException">The page gained more than one object, or it could be counted
    /// before and cannot be counted now, so it is not known whether it did.</exception>
    private int CountAfterFlatteningInPlace(int pageIndex, IntPtr flattened)
    {
        int before = _pageObjects[pageIndex];
        if (before == NotCounted)
        {
            // Nothing to compare with, so nothing is counted: a count that failed before would fail again. Only the
            // first page flattened itself gets here, and no other page can have changed its array (see
            // ThrowIfContentChanged).
            return NotCounted;
        }

        int after;
        try
        {
            after = CountObjects(flattened);
        }
        catch (InvalidOperationException ex)
        {
            // Not passed on as it is: the painter would take it for a device context that refused the page and draw
            // the unchecked page as a bitmap.
            throw new PageContentChangedException(pageIndex, $"its objects could not be counted after its own fields were flattened, so it is not known whether they are drawn more than once. {ex.Message}");
        }

        return after <= MostObjectsAfterFlattening(before)
            ? after
            : throw new PageContentChangedException(pageIndex, $"flattening its own fields took its content from {before} to {after} objects instead of adding one, so they are drawn more than once; another page that shares its content array was flattened before.");
    }

    /// <summary>
    /// Counts the objects of every page the document may still draw from the page itself, before a page is flattened
    /// itself for the first time: the planned pages, or all of them when nothing was planned. Pages that were counted
    /// while they were loaded for another reason are not loaded again. Must be called while holding
    /// <see cref="PdfiumLibrary.Sync"/> and a reference on the handle. Never throws.
    /// </summary>
    private void CountPagesBeforeFlatteningInPlace(IntPtr document)
    {
        if (_flattenedInPlace)
        {
            return;
        }

        foreach (int index in _plannedPages ?? Enumerable.Range(0, PageCount))
        {
            if (_pageObjects[index] != NotCounted)
            {
                continue;
            }

            // A page PDFium cannot load is not counted; drawing it reports the damage as before.
            IntPtr page = PdfiumNative.FPDF_LoadPage(document, index);
            if (page != IntPtr.Zero)
            {
                RecordObjectCount(index, page);
                PdfiumNative.FPDF_ClosePage(page);
            }
        }
    }

    /// <summary>
    /// Makes a prepared page (the flattened copy, or the page itself after it was flattened) the one that is drawn
    /// from now on, and remembers how many objects it has, so that a later change is noticed. Must be called while
    /// holding <see cref="PdfiumLibrary.Sync"/>.
    /// </summary>
    /// <param name="pageIndex">The page the caller asks for.</param>
    /// <param name="drawFrom">The page of PDFium's document that is drawn for it.</param>
    /// <param name="prepared">That page, loaded after it was flattened.</param>
    /// <exception cref="InvalidOperationException">The objects of the copy could not be counted.</exception>
    /// <exception cref="PageContentChangedException">The page was flattened itself and draws its fields more than
    /// once, or that could not be checked.</exception>
    private void DrawFromNowOn(int pageIndex, int drawFrom, IntPtr prepared)
    {
        _drawnFrom[pageIndex] = drawFrom;
        if (drawFrom == pageIndex)
        {
            _pageObjects[pageIndex] = CountAfterFlatteningInPlace(pageIndex, prepared);
        }
        else
        {
            _copyObjects[pageIndex] = CountObjects(prepared);
        }
    }

    /// <summary>
    /// Replaces a page's flattened copy, whose content was changed when another copy was flattened, by a private copy
    /// made from the page itself. Must be called while holding <see cref="PdfiumLibrary.Sync"/> and a reference on
    /// the handle.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">The page.</param>
    /// <returns>The private copy, flattened and loaded; the caller closes it.</returns>
    /// <exception cref="PageContentChangedException">No private copy could be made. The changed copy could show
    /// another page's fields, so it is not drawn.</exception>
    private IntPtr ReplaceChangedCopy(IntPtr document, int pageIndex)
    {
        IntPtr page = LoadPage(document, pageIndex, pageIndex);
        try
        {
            ThrowIfContentChanged(pageIndex, page);
            CopyRejection why = TryMakePrivateCopy(document, pageIndex, page, out int copyIndex);
            IntPtr copy = why == CopyRejection.None ? PdfiumNative.FPDF_LoadPage(document, copyIndex) : IntPtr.Zero;
            if (copy == IntPtr.Zero)
            {
                throw new PageContentChangedException(pageIndex, $"its printable copy was changed when the copy of another page was flattened, and it could not be copied again ({why}).");
            }

            DrawFromNowOn(pageIndex, copyIndex, copy);
            Prepared(pageIndex, PagePreparation.PrivateCopy, CopyRejection.ObjectCountDiffers);
            return copy;
        }
        finally
        {
            PdfiumNative.FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// If the page has form fields, makes every annotation marked for printing part of the content that is drawn
    /// for the page: in a copy of the page at the end of the document when the copy can be used, otherwise in the
    /// page itself (see the class remarks for the steps and why each is needed), unless the page must be refused. Must be called while holding
    /// <see cref="PdfiumLibrary.Sync"/> and a reference on the handle. Never throws.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">The page to prepare.</param>
    /// <param name="page">The page, loaded. It is not closed here, and is drawn as it is when this fails.</param>
    /// <returns>
    /// How the page was prepared, why it was not printed from the copy made together with the others (if it was not),
    /// and the page of PDFium's
    /// document to draw for it from now on: the printable copy, shared or private, or the page itself when its fields were flattened
    /// into it (load it again: the loaded page still holds the old content). For
    /// <see cref="PagePreparation.NoFormFields"/> and <see cref="PagePreparation.DrawnAsItIs"/> the index is
    /// <see cref="DrawAsItIs"/>: the loaded page is drawn as it is. For <see cref="PagePreparation.Refused"/> nothing
    /// may be drawn, and the reason is why no private copy could be made.
    /// </returns>
    private (int DrawFrom, PagePreparation How, CopyRejection Why) TryPrepareForPrinting(IntPtr document, int pageIndex, IntPtr page)
    {
        try
        {
            // Only pages that really carry form fields are prepared: every other page is drawn exactly as
            // PDFium draws it. Checked per page, not from the catalog's /AcroForm, because pages copied out of
            // a form by another tool often keep their fields but lose /AcroForm.
            if (!HasFormFields(page))
            {
                return (DrawAsItIs, PagePreparation.NoFormFields, CopyRejection.None);
            }

            IntPtr environment = _handle.GetOrCreateFormFillEnvironment();
            if (environment == IntPtr.Zero)
            {
                // Without the form-fill module, annotations whose appearance PDFium builds only while drawing
                // would be dropped by flattening. Drawing the page as it is loses only the fields.
                return (DrawAsItIs, PagePreparation.DrawnAsItIs, CopyRejection.FormHandlingFailed);
            }

            // The first page with fields makes the one copy of all the planned pages with fields, building their
            // appearances first. A page whose appearances were not built then (it was not planned, or the PDF is
            // over the copy budget) gets them now, before its fields are flattened into the page itself.
            EnsureCopies(document, environment);
            BuildAppearances(pageIndex, page, environment);
        }
        catch (Exception)
        {
            // A page whose fields cannot be prepared is still printed, without them: if even the check for fields fails (for
            // example a pdfium.dll without one of these functions), the page is drawn as it is.
            return (DrawAsItIs, PagePreparation.DrawnAsItIs, CopyRejection.FormHandlingFailed);
        }

        int copyIndex = _copyOf[pageIndex];
        CopyRejection why = copyIndex == NoCopy
            ? _copyOutcome switch
            {
                CopyOutcome.OverBudget => CopyRejection.OverBudget,
                CopyOutcome.Failed => CopyRejection.CopyFailed,

                // The one copy was made (or found no pages with fields to copy) without this page.
                _ => CopyRejection.NotPlanned,
            }
            : TryFlattenCopy(document, pageIndex, page, copyIndex);
        if (why == CopyRejection.None)
        {
            return (copyIndex, PagePreparation.Copy, CopyRejection.None);
        }

        // The copies made in one call share a content array when their pages do, and flattening one of them changed
        // this one. A copy made in a call of its own shares nothing. Only for this reason: a copy that was rejected
        // for any other would be rejected again.
        if (why == CopyRejection.ObjectCountDiffers)
        {
            CopyRejection whyNotPrivate = TryMakePrivateCopy(document, pageIndex, page, out int privateCopy);
            if (whyNotPrivate == CopyRejection.None)
            {
                return (privateCopy, PagePreparation.PrivateCopy, why);
            }

            // No private copy could be made. The page is known to share its array, so flattening it itself would
            // change the other pages for certain, and could lose what it draws through inherited resources, which
            // nothing would notice. A private copy that was made and then rejected takes the fallback below.
            if (whyNotPrivate is CopyRejection.OverBudget or CopyRejection.CopyFailed)
            {
                return (DrawAsItIs, PagePreparation.Refused, whyNotPrivate);
            }
        }

        // There is no copy (over the budget, a page that was not planned, a copy that failed or a pdfium.dll
        // without the copy function), or it cannot be used (the known cause is optional content, see the class
        // remarks; others are a copy that lost annotations, a copy of another size or a failed flatten).
        // Flatten the fields into the page itself instead, as before the copy was introduced: the fields print,
        // the layers stay right, and only a page that also inherits its /Resources loses what it draws through
        // them. Drawing the page as it is, with its fields blank, is left for a page whose fields cannot be
        // flattened at all. Flattening the page itself can change other pages, so they are counted first: whichever of
        // them no longer has its number of objects is refused when it is drawn.
        CountPagesBeforeFlatteningInPlace(document);
        return TryFlattenInPlace(pageIndex, page) ? (pageIndex, PagePreparation.InPlace, why) : (DrawAsItIs, PagePreparation.DrawnAsItIs, why);
    }

    /// <summary>
    /// Makes, at most once per document, the one copy of the planned pages that have form fields: finds them,
    /// builds their missing appearances (which the copies must carry), and copies them all to the end of the
    /// document in one call, so that what they share is copied once. Nothing is copied when the PDF is over the
    /// copy budget. Must be called while holding <see cref="PdfiumLibrary.Sync"/> and a reference on the handle.
    /// Never throws: whatever fails leaves the pages without copies, and they take the fallback.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="environment">The document's form-fill environment.</param>
    private void EnsureCopies(IntPtr document, IntPtr environment)
    {
        if (_copyAttempted)
        {
            return;
        }

        _copyAttempted = true;
        _copyOutcome = CopyOutcome.Failed;
        try
        {
            // Checked before anything is read: over the budget, no page is copied, and nothing needs finding.
            if (!AnotherImportFitsTheBudget())
            {
                _copyOutcome = CopyOutcome.OverBudget;
                return;
            }

            var formPages = new List<int>();
            foreach (int index in _plannedPages ?? Enumerable.Range(0, PageCount))
            {
                IntPtr candidate = PdfiumNative.FPDF_LoadPage(document, index);
                if (candidate == IntPtr.Zero)
                {
                    // A page PDFium cannot load is not copied; drawing it reports the damage as before.
                    continue;
                }

                try
                {
                    // The page is loaded anyway, and one of these pages may have to be flattened itself later.
                    RecordObjectCount(index, candidate);
                    if (HasFormFields(candidate))
                    {
                        BuildAppearances(index, candidate, environment);
                        formPages.Add(index);
                    }
                }
                finally
                {
                    PdfiumNative.FPDF_ClosePage(candidate);
                }
            }

            if (formPages.Count == 0)
            {
                _copyOutcome = CopyOutcome.NoPagesWithFields;
                return;
            }

            // The copies go after every page there is, so none can take the place of a page the caller sees
            // (PageCount was read when the document was opened and does not change). One call, one object map
            // inside PDFium: an object several of these pages refer to is copied once and shared by their copies.
            int firstCopy = PdfiumNative.FPDF_GetPageCount(document);
            int[] pages = [.. formPages];
            _importCalls++;
            if (!_copyPage(document, pages, firstCopy)
                || PdfiumNative.FPDF_GetPageCount(document) != firstCopy + pages.Length)
            {
                return;
            }

            for (int k = 0; k < pages.Length; k++)
            {
                _copyOf[pages[k]] = firstCopy + k;
            }

            _copyOutcome = CopyOutcome.Made;
        }
        catch (Exception)
        {
            // For example a pdfium.dll without FPDF_ImportPagesByIndex (an experimental PDFium function): every
            // page with fields then has them flattened into the page itself.
        }
    }

    /// <summary>
    /// Whether one more import call keeps the copies within the budget: (calls made + 1) x (size of the PDF) may not
    /// be more than <see cref="CopyBudgetBytes"/>. Written as a division, which cannot overflow.
    /// </summary>
    private bool AnotherImportFitsTheBudget() => _sourceLength <= 0 || _importCalls < CopyBudgetBytes / _sourceLength;

    /// <summary>
    /// Copies one page to the end of the document in an import call of its own, so that the copy shares nothing with
    /// any other page or copy, and checks and flattens it like every copy. Must be called while holding
    /// <see cref="PdfiumLibrary.Sync"/> and a reference on the handle. Never throws.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">The page.</param>
    /// <param name="page">The page itself, loaded and unchanged.</param>
    /// <param name="copyIndex">Where the flattened copy is, when there is one.</param>
    /// <returns><see cref="CopyRejection.None"/> when the copy can be drawn in place of the page; otherwise why not.</returns>
    private CopyRejection TryMakePrivateCopy(IntPtr document, int pageIndex, IntPtr page, out int copyIndex)
    {
        copyIndex = NoCopy;
        if (!AnotherImportFitsTheBudget())
        {
            return CopyRejection.OverBudget;
        }

        try
        {
            copyIndex = PdfiumNative.FPDF_GetPageCount(document);
            _importCalls++;
            if (!_copyPage(document, [pageIndex], copyIndex)
                || PdfiumNative.FPDF_GetPageCount(document) != copyIndex + 1)
            {
                return CopyRejection.CopyFailed;
            }
        }
        catch (Exception)
        {
            return CopyRejection.CopyFailed;
        }

        return TryFlattenCopy(document, pageIndex, page, copyIndex);
    }

    /// <summary>
    /// Has the form-fill environment build the appearances of the page's annotations that are missing from the
    /// file, once per page, and stores them in the annotations (showing the page to the module and taking it away
    /// again; nothing else of the module is used). Must be called while holding <see cref="PdfiumLibrary.Sync"/>.
    /// </summary>
    /// <param name="pageIndex">The page.</param>
    /// <param name="page">The page, loaded.</param>
    /// <param name="environment">The document's form-fill environment.</param>
    private void BuildAppearances(int pageIndex, IntPtr page, IntPtr environment)
    {
        if (_appearancesBuilt[pageIndex])
        {
            return;
        }

        PdfiumNative.FORM_OnAfterLoadPage(page, environment);
        PdfiumNative.FORM_OnBeforeClosePage(page, environment);
        _appearancesBuilt[pageIndex] = true;
    }

    /// <summary>
    /// Checks that the page's copy can stand in for it, and flattens the copy's annotations for printing. Must be
    /// called while holding <see cref="PdfiumLibrary.Sync"/> and a reference on the handle. Never throws: every
    /// failure means "the copy is not used".
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">The page.</param>
    /// <param name="page">The page, loaded (it serves the comparison and the counts of annotations and objects).</param>
    /// <param name="copyIndex">Where the page's unflattened copy is.</param>
    /// <returns><see cref="CopyRejection.None"/> when the copy was flattened and can be drawn in place of the page;
    /// otherwise why it cannot.</returns>
    private CopyRejection TryFlattenCopy(IntPtr document, int pageIndex, IntPtr page, int copyIndex)
    {
        try
        {
            if (!HaveSameSize(document, pageIndex, copyIndex))
            {
                return CopyRejection.SizeDiffers;
            }

            IntPtr copy = PdfiumNative.FPDF_LoadPage(document, copyIndex);
            if (copy == IntPtr.Zero)
            {
                return CopyRejection.CopyNotLoaded;
            }

            int pageObjects;
            int flattened;
            try
            {
                // PDFium's page copy drops a whole /Annots array when one of its entries cannot be resolved (a
                // damaged reference), leaving a copy without any fields. The pixel comparison below cannot see
                // that, because it draws without the fields, so the annotations are counted first: a copy that
                // does not carry every annotation of the page is not used.
                if (PdfiumNative.FPDFPage_GetAnnotCount(copy) != PdfiumNative.FPDFPage_GetAnnotCount(page))
                {
                    return CopyRejection.AnnotationsLost;
                }

                // The copies made in one call share a content array when their pages do, and then flattening one of
                // them adds that page's fields to all of them. The pixel comparison below does not see a field that
                // leaves no ink, so the objects are counted as well.
                pageObjects = CountObjects(page);
                if (CountObjects(copy) != pageObjects)
                {
                    return CopyRejection.ObjectCountDiffers;
                }

                if (!CopyDrawsLikeThePage(document, page, pageIndex, copy))
                {
                    return CopyRejection.LooksDifferent;
                }

                flattened = PinVisibleBoxAndFlatten(copy);
            }
            finally
            {
                // The copy loaded here still holds the content it parsed before flattening; the caller loads
                // the copy again to draw the flattened content.
                PdfiumNative.FPDF_ClosePage(copy);
            }

            // The copy replaces the page only if it is still exactly the page's size: whatever is printed must
            // land where the page would have.
            if (flattened != PdfiumNative.FlattenSuccess || !HaveSameSize(document, pageIndex, copyIndex))
            {
                return CopyRejection.FlattenFailed;
            }

            // A copy that inherits its resources can pass the count above although its array holds the drawing of
            // another copy: the name means nothing in its own resources until flattening gives it a meaning, and then
            // the copy draws its own fields twice. So the result is counted as well.
            IntPtr result = PdfiumNative.FPDF_LoadPage(document, copyIndex);
            if (result == IntPtr.Zero)
            {
                return CopyRejection.CopyNotLoaded;
            }

            try
            {
                return CountObjects(result) > MostObjectsAfterFlattening(pageObjects) ? CopyRejection.ObjectCountDiffers : CopyRejection.None;
            }
            finally
            {
                PdfiumNative.FPDF_ClosePage(result);
            }
        }
        catch (Exception)
        {
            // Any failure on the copy path only means the copy is not used. It most likely came from flattening
            // (the comparison catches its own failures), so it is reported as such.
            return CopyRejection.FlattenFailed;
        }
    }

    /// <summary>
    /// Flattens the page's annotations for printing into the page itself (the fallback when its copy cannot be
    /// used). It can change other pages, so <see cref="CountPagesBeforeFlatteningInPlace"/> comes first. Must be called
    /// while holding <see cref="PdfiumLibrary.Sync"/>. Never throws.
    /// </summary>
    /// <param name="pageIndex">The page.</param>
    /// <param name="page">The loaded page. Load it again afterwards to draw the flattened content.</param>
    /// <returns><see langword="true"/> when PDFium flattened the page.</returns>
    private bool TryFlattenInPlace(int pageIndex, IntPtr page)
    {
        // Set whatever comes of it: a flatten that fails may have changed something as well.
        _flattenedInPlace = true;
        _lastFlattenedInPlace = pageIndex;
        try
        {
            return PinVisibleBoxAndFlatten(page) == PdfiumNative.FlattenSuccess;
        }
        catch (Exception)
        {
            // For example a pdfium.dll without FPDFPage_Flatten: the page is then drawn as it is.
            return false;
        }
    }

    /// <summary>
    /// Writes the loaded page's visible box onto it and flattens its annotations for printing. Flattening rewrites
    /// the MediaBox and CropBox from the page's own entries, so an inherited box would otherwise become US Letter
    /// (a copy already carries its boxes; writing the visible box as well keeps flattening from changing what
    /// part of the page is shown).
    /// </summary>
    /// <param name="page">The loaded page. Load it again afterwards to draw the flattened content.</param>
    /// <returns>What the flattener returned, or FLATTEN_FAIL (0) when the box could not be read.</returns>
    private int PinVisibleBoxAndFlatten(IntPtr page)
    {
        if (PdfiumNative.FPDF_GetPageBoundingBox(page, out PdfiumNative.FsRectF box) == 0)
        {
            return 0;
        }

        PdfiumNative.FPDFPage_SetCropBox(page, box.Left, box.Bottom, box.Right, box.Top);
        if (PdfiumNative.FPDFPage_GetMediaBox(page, out _, out _, out _, out _) == 0)
        {
            PdfiumNative.FPDFPage_SetMediaBox(page, box.Left, box.Bottom, box.Right, box.Top);
        }

        return _flattenPage(page, PdfiumNative.FlattenForPrint);
    }

    /// <summary>
    /// Whether the (not yet flattened) copy of a page draws exactly the same pixels as the page itself: both are
    /// rendered for printing, annotations included, at up to <see cref="ComparisonDpi"/> dpi and at most
    /// <see cref="ComparisonMaxPixels"/> pixels, and compared byte for byte.
    /// </summary>
    /// <remarks>
    /// The copy holds its own copies of the objects the page uses. That is what keeps inherited resources, but
    /// anything whose meaning depends on which object it is, rather than on what it contains, changes: optional
    /// content is the known case. Comparing the two drawings catches such a difference that shows when the page is
    /// compared, without having to know its cause, and costs two small renders, once, for pages with form fields
    /// only. It does not see a difference that leaves no ink, which is why the objects of the copy are counted first
    /// (<see cref="TryFlattenCopy"/>).
    /// </remarks>
    /// <param name="document">The document.</param>
    /// <param name="page">The page, loaded.</param>
    /// <param name="pageIndex">The page's index, for its size.</param>
    /// <param name="copy">The page's copy, loaded and not yet flattened.</param>
    /// <returns>
    /// <see langword="true"/> only when the comparison was made and the pictures are identical. Anything else (the
    /// pictures differ, the page is too odd in size or shape to compare, or anything in the comparison fails)
    /// is <see langword="false"/>, "could not verify", and never an exception: the caller then takes its safe
    /// fallback.
    /// </returns>
    private bool CopyDrawsLikeThePage(IntPtr document, IntPtr page, int pageIndex, IntPtr copy)
    {
        try
        {
            if (PdfiumNative.FPDF_GetPageSizeByIndexF(document, pageIndex, out PdfiumNative.FsSizeF size) == 0
                || !TryGetComparisonSize(size.Width, size.Height, out int width, out int height))
            {
                return false;
            }

            ComparisonRendered?.Invoke(width, height);
            byte[] pagePixels = RenderForComparison(page, width, height);
            ComparisonRendered?.Invoke(width, height);
            return RenderForComparison(copy, width, height).AsSpan().SequenceEqual(pagePixels);
        }
        catch (Exception)
        {
            // The comparison is a safety check, not part of printing: if it cannot be made (no memory for the
            // pictures, a page PDFium cannot draw, a size refused below), the copy is simply not verified.
            return false;
        }
    }

    /// <summary>
    /// The pixel size at which a page of the given size is drawn for the comparison: one pixel per point
    /// (<see cref="ComparisonDpi"/>), scaled down so that neither side exceeds <see cref="ComparisonMaxSide"/>
    /// and the area stays within <see cref="ComparisonMaxPixels"/>.
    /// </summary>
    /// <remarks>
    /// The page size comes from the PDF, which may be damaged or hostile: a MediaBox can be enormous in one
    /// direction and tiny in the other, or not a usable number at all. So the size is checked first, all the
    /// arithmetic is done in <see langword="double"/>, each side is clamped before the area, and the result is
    /// rounded down so it can never round up over a limit. A page whose size is not finite and positive, or that
    /// is so small or so long and thin that a side would be under one pixel, is not compared: its content would
    /// collapse into a single row or column, which proves nothing.
    /// </remarks>
    /// <param name="widthPoints">The page width in points, as PDFium reports it.</param>
    /// <param name="heightPoints">The page height in points, as PDFium reports it.</param>
    /// <param name="width">The comparison picture's width in pixels, 1 to <see cref="ComparisonMaxSide"/>.</param>
    /// <param name="height">The comparison picture's height in pixels, 1 to <see cref="ComparisonMaxSide"/>.</param>
    /// <returns><see langword="false"/> when the page must not be compared.</returns>
    internal static bool TryGetComparisonSize(float widthPoints, float heightPoints, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (!float.IsFinite(widthPoints) || !float.IsFinite(heightPoints) || widthPoints <= 0 || heightPoints <= 0)
        {
            return false;
        }

        double scale = ComparisonDpi / 72.0;
        double targetWidth = widthPoints * scale;
        double targetHeight = heightPoints * scale;

        // First neither side over the cap (this alone tames a very long, thin page), then the area.
        double fitSides = Math.Min(1.0, Math.Min(ComparisonMaxSide / targetWidth, ComparisonMaxSide / targetHeight));
        targetWidth *= fitSides;
        targetHeight *= fitSides;
        double area = targetWidth * targetHeight;
        if (area > ComparisonMaxPixels)
        {
            double fitArea = Math.Sqrt(ComparisonMaxPixels / area);
            targetWidth *= fitArea;
            targetHeight *= fitArea;
        }

        if (targetWidth < 1 || targetHeight < 1)
        {
            return false;
        }

        // Both values are now between 1 and ComparisonMaxSide, so the conversions cannot overflow, and rounding
        // down keeps the area within the budget.
        width = Math.Min(ComparisonMaxSide, (int)Math.Floor(targetWidth));
        height = Math.Min(ComparisonMaxSide, (int)Math.Floor(targetHeight));
        return true;
    }

    /// <summary>Renders a loaded page for printing onto white, into a new array of BGRA pixels.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The size is outside the comparison budget (a second line of
    /// defence behind <see cref="TryGetComparisonSize"/>).</exception>
    private static byte[] RenderForComparison(IntPtr page, int width, int height)
    {
        // Computed in long and checked against the hard limit before anything is allocated.
        long stride = (long)width * 4;
        long length = stride * height;
        if (width < 1 || height < 1 || width > ComparisonMaxSide || height > ComparisonMaxSide || length > ComparisonMaxBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(width), $"A {width} x {height} comparison picture is outside the budget.");
        }

        var pixels = new byte[length];

        // Pinned only for the duration of this one render, so PDFium can draw straight into the array.
        GCHandle pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            IntPtr bitmap = PdfiumNative.FPDFBitmap_CreateEx(width, height, PdfiumNative.BitmapFormatBgra, pin.AddrOfPinnedObject(), (int)stride);
            if (bitmap == IntPtr.Zero)
            {
                throw new InvalidOperationException($"PDFium could not create a {width} x {height} bitmap to compare a page with its copy.");
            }

            try
            {
                PdfiumNative.FPDFBitmap_FillRect(bitmap, 0, 0, width, height, PdfiumNative.ColorWhite);
                PdfiumNative.FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, PdfiumNative.RenderAnnotations | PdfiumNative.RenderForPrinting);
            }
            finally
            {
                PdfiumNative.FPDFBitmap_Destroy(bitmap);
            }
        }
        finally
        {
            pin.Free();
        }

        return pixels;
    }

    /// <summary>
    /// Copies pages within their own document with one PDFium page import, the production <see cref="PageCopier"/>.
    /// The import writes each page's inherited attributes onto its copy and gives the copies their own copies of
    /// the objects the pages use, so what flattening changes in a copy (its resources, the appearance streams of
    /// its annotations) is not shared with the pages themselves. Within the one call PDFium keeps one map from
    /// original to copied objects, so an object several pages share is copied once and shared by their copies.
    /// </summary>
    private static bool CopyWithinDocument(IntPtr document, int[] pageIndices, int insertAt) =>
        PdfiumNative.FPDF_ImportPagesByIndex(document, document, pageIndices, (uint)pageIndices.Length, insertAt) != 0;

    /// <summary>Whether two pages of the document have exactly the same size as displayed (rotation included).</summary>
    private static bool HaveSameSize(IntPtr document, int first, int second) =>
        PdfiumNative.FPDF_GetPageSizeByIndexF(document, first, out PdfiumNative.FsSizeF a) != 0
        && PdfiumNative.FPDF_GetPageSizeByIndexF(document, second, out PdfiumNative.FsSizeF b) != 0
        && a.Width == b.Width
        && a.Height == b.Height;

    /// <summary>Whether the loaded page has at least one widget (form field) annotation.</summary>
    private static bool HasFormFields(IntPtr page)
    {
        int count = PdfiumNative.FPDFPage_GetAnnotCount(page);
        for (int index = 0; index < count; index++)
        {
            IntPtr annotation = PdfiumNative.FPDFPage_GetAnnot(page, index);
            if (annotation == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                if (PdfiumNative.FPDFAnnot_GetSubtype(annotation) == PdfiumNative.AnnotationWidget)
                {
                    return true;
                }
            }
            finally
            {
                PdfiumNative.FPDFPage_CloseAnnot(annotation);
            }
        }

        return false;
    }

    /// <summary>
    /// Runs <paramref name="use"/> with the raw document pointer while holding a reference on the
    /// safe handle, so a concurrent <see cref="Dispose"/> cannot close the document mid-call
    /// (and a call after disposal fails cleanly with <see cref="ObjectDisposedException"/>).
    /// </summary>
    private T UseHandle<T>(Func<IntPtr, T> use)
    {
        bool added = false;
        try
        {
            _handle.DangerousAddRef(ref added);
            return use(_handle.DangerousGetHandle());
        }
        finally
        {
            if (added)
            {
                _handle.DangerousRelease();
            }
        }
    }

    /// <summary>PDFium only knows the four quarter turns 0 to 3; anything else is a caller bug.</summary>
    private static void ValidateQuarterTurns(int quarterTurns)
    {
        if ((uint)quarterTurns > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(quarterTurns), quarterTurns, "Quarter turns must be 0, 1, 2 or 3.");
        }
    }

    /// <summary>What there is to report about one request to draw a page; the default means nothing.</summary>
    private struct PageFindings
    {
        /// <summary>How the page was prepared by this request; <see cref="PagePreparation.NoFormFields"/> when it had
        /// nothing to prepare or had been prepared before.</summary>
        public PagePreparation Preparation;

        /// <summary>Why the page is not drawn from the copy made together with the others.</summary>
        public CopyRejection Rejection;

        /// <summary>The Windows function with which the device context refused to be prepared, if it did.</summary>
        public WindowsCallFailure? FailedCall;
    }

    /// <summary>What became of the one copy of a document's pages with form fields.</summary>
    private enum CopyOutcome
    {
        /// <summary>No page with fields has been drawn yet.</summary>
        NotAttempted,

        /// <summary>The copies were made.</summary>
        Made,

        /// <summary>None of the planned pages has form fields, so nothing was copied.</summary>
        NoPagesWithFields,

        /// <summary>The PDF is larger than the copy budget, so nothing was copied.</summary>
        OverBudget,

        /// <summary>Copying failed (or threw), so nothing usable was copied.</summary>
        Failed,
    }

    private void ValidatePageIndex(int pageIndex)
    {
        if ((uint)pageIndex >= (uint)PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex, $"The document has {PageCount} page(s); page indexes start at 0.");
        }
    }
}
