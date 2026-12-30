using System.Drawing;
using PDFStream.NET.Diagnostics;

namespace PDFStream.NET.Engine;

/// <summary>
/// An open PDF document. Page indexes are zero-based. Dispose it as soon as it is no longer
/// needed: it holds native memory (the engine's copy of the file and the parsed document).
/// </summary>
/// <remarks>
/// Every member may be called from any thread. Implementations backed by a non-thread-safe
/// engine serialise the calls internally, so concurrent callers wait rather than fail.
/// </remarks>
internal interface IPdfDocument : IDisposable
{
    /// <summary>Number of pages in the document (zero or more).</summary>
    int PageCount { get; }

    /// <summary>
    /// Gets the size of a page in points (1/72 inch), as the page is displayed: if the PDF
    /// rotates the page by 90 or 270 degrees, width and height are already swapped.
    /// </summary>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <returns>The page width and height in points.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> is not a page of this document.</exception>
    SizeF GetPageSizePoints(int pageIndex);

    /// <summary>
    /// Tells the document which pages are about to be drawn, before the first of them is, so that it can prepare
    /// them together. Optional: a document that is never told still draws any page it is asked for. The default
    /// does nothing.
    /// </summary>
    /// <remarks>
    /// The PDFium document uses it to look for form fields only among the pages a print job will draw, and to
    /// copy those pages in one go (see <see cref="PdfiumDocument"/>). Repeated and out-of-range indexes are
    /// ignored; calls after the preparation has started change nothing.
    /// </remarks>
    /// <param name="pageIndices">The zero-based indexes of the pages about to be drawn.</param>
    void PlanToDraw(IReadOnlyList<int> pageIndices)
    {
    }

    /// <summary>
    /// Gives the document the report of the job it is drawn for, through which it reports what happens to single pages
    /// (see <see cref="IJobEvents"/>). Optional: a document that never gets one reports nothing. The default does nothing.
    /// </summary>
    /// <param name="report">The report of the job.</param>
    void ReportTo(JobReport report)
    {
    }

    /// <summary>
    /// Renders a page straight onto a Windows device context (for example a printer page),
    /// scaled to fill <paramref name="destinationPixels"/>. Vector content stays vector, which
    /// keeps print quality high and spool files small.
    /// </summary>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="hdc">The device context to draw on. The caller owns it.</param>
    /// <param name="destinationPixels">Where the page goes, in device pixels. The page is
    /// stretched to this rectangle, so the caller keeps the aspect ratio. When
    /// <paramref name="quarterTurns"/> is odd the rectangle has the turned page's proportions
    /// (a portrait page turned a quarter fills a landscape rectangle).</param>
    /// <param name="forPrinting"><see langword="true"/> to render as for paper: annotations
    /// marked "do not print" are left out and print-specific appearances are used. Form fields are drawn as
    /// they print whatever this says: the first time a page with fields is drawn, the PDFium implementation
    /// draws the fields, as they print, into a private copy of the page (or, when the copy would not look
    /// exactly like the page, into the page itself) and draws that from then on (see
    /// <see cref="PdfiumDocument"/>).</param>
    /// <param name="quarterTurns">Extra clockwise rotation in quarter turns, 0 to 3, applied on top
    /// of the page's own rotation: 0 draws the page as it is displayed, 1 turns it 90 degrees
    /// clockwise, 2 turns it upside down and 3 turns it 90 degrees counter-clockwise.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> is not a page of
    /// this document, the rectangle has no area, or <paramref name="quarterTurns"/> is not 0 to 3.</exception>
    /// <exception cref="ArgumentException"><paramref name="hdc"/> is zero.</exception>
    /// <exception cref="InvalidOperationException">The engine could not load or draw the page,
    /// for example because the device context refused the drawing calls or the memory it may need is not there (then it is a
    /// <see cref="NoDrawingMemoryException"/>). Callers that print can fall back to <see cref="RenderRegion"/>.</exception>
    /// <exception cref="PageContentChangedException">The page shares its content with another page and could show
    /// that page's form field values, or its own more than once, so it was not drawn. A bitmap would show the same, so
    /// callers must not fall back to one.</exception>
    void RenderToDeviceContext(int pageIndex, IntPtr hdc, Rectangle destinationPixels, bool forPrinting, int quarterTurns);

    /// <summary>
    /// Renders a page to a new bitmap on a white background, at the given resolution, as for paper
    /// (form fields included, as they print).
    /// </summary>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="dpi">Resolution in dots per inch; the bitmap is the page size in points
    /// times <c>dpi / 72</c>, and carries that resolution.</param>
    /// <param name="quarterTurns">Extra clockwise rotation in quarter turns, 0 to 3, applied on top
    /// of the page's own rotation (see <see cref="RenderToDeviceContext"/>). When it is odd the
    /// bitmap's width and height are swapped to hold the turned page.</param>
    /// <returns>A 32-bit ARGB bitmap the caller owns and must dispose.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> is not a page of
    /// this document, <paramref name="dpi"/> is not positive, <paramref name="quarterTurns"/> is not
    /// 0 to 3, or the page is too large to render at this resolution.</exception>
    /// <exception cref="ArgumentException">GDI+ cannot create a bitmap this large.</exception>
    /// <exception cref="OutOfMemoryException">There is not enough memory for the bitmap.</exception>
    /// <exception cref="InvalidOperationException">The engine could not load or draw the page.</exception>
    /// <exception cref="PageContentChangedException">The page shares its content with another page and could show
    /// that page's form field values, or its own more than once, so it was not drawn.</exception>
    Bitmap RenderToBitmap(int pageIndex, int dpi, int quarterTurns);

    /// <summary>
    /// Renders one rectangle of a page to a new bitmap on a white background, as for paper (form fields included, as
    /// they print). The memory it needs depends on the rectangle, not on the page, so any part of a page of any size
    /// can be drawn.
    /// </summary>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="pagePixels">The size the whole page would have in pixels, turned as
    /// <paramref name="quarterTurns"/> says. The page is stretched to it, so the caller keeps the proportions.</param>
    /// <param name="region">The part of that picture to render, in its pixels. What lies outside the page is white.</param>
    /// <param name="quarterTurns">Extra clockwise rotation in quarter turns, 0 to 3, applied on top
    /// of the page's own rotation (see <see cref="RenderToDeviceContext"/>).</param>
    /// <returns>A 32-bit ARGB bitmap the size of <paramref name="region"/>, which the caller owns and must dispose.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> is not a page of
    /// this document, the page size or the region has no area, or <paramref name="quarterTurns"/> is not 0 to 3.</exception>
    /// <exception cref="ArgumentException">GDI+ cannot create a bitmap this large.</exception>
    /// <exception cref="OutOfMemoryException">There is not enough memory for the bitmap.</exception>
    /// <exception cref="InvalidOperationException">The engine could not load or draw the page.</exception>
    /// <exception cref="PageContentChangedException">The page shares its content with another page and could show
    /// that page's form field values, or its own more than once, so it was not drawn.</exception>
    Bitmap RenderRegion(int pageIndex, Size pagePixels, Rectangle region, int quarterTurns);
}
