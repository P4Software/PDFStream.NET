namespace PDFStream.NET.Engine;

/// <summary>
/// Thrown instead of drawing a page whose content was changed when the form fields of another page were made part of
/// that page's content, or that cannot be shown to be unchanged: drawn, it could show the other page's field values,
/// or its own more than once. Also thrown for a page that shares its content with others and could not be given a
/// copy of its own (see the remarks of <see cref="PdfiumDocument"/>). It carries the page, so the print job can name
/// it in its message.
/// </summary>
/// <remarks>
/// Deliberately not an <see cref="InvalidOperationException"/>, which tells the painter that the device context
/// refused the page and that a bitmap may work, nor an <see cref="ArgumentException"/>, which the painter reads as a
/// bitmap that is too large. The page is just as wrong on every path, so this one has to reach the print job.
/// </remarks>
internal sealed class PageContentChangedException : Exception
{
    /// <summary>Creates the exception for a page.</summary>
    /// <param name="pageIndex">The zero-based index of the page that was not drawn.</param>
    /// <param name="reason">What was found, in English; it ends up in <see cref="PrintResult.Details"/>.</param>
    internal PageContentChangedException(int pageIndex, string reason)
        : base($"Page {pageIndex + 1} was not drawn, because form field values could be drawn wrongly on it: {reason}")
    {
        PageIndex = pageIndex;
    }

    /// <summary>The zero-based index of the page that was not drawn.</summary>
    public int PageIndex { get; }
}
