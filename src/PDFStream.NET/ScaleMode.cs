namespace PDFStream.NET;

/// <summary>How each PDF page is sized onto the paper.</summary>
public enum ScaleMode
{
    /// <summary>Shrink or enlarge the page to fit the printable area, centred, rotating it to match the paper when that makes it fit better.</summary>
    FitToPage,

    /// <summary>
    /// Print at the page's own size (100%) with no scaling, centred, rotating it to match the paper when that keeps more of
    /// it on the paper; anything outside the printable area is cut off.
    /// </summary>
    /// <remarks>
    /// A page that covers more than one and a half times the printable area is printed as a picture of its visible part at
    /// about 300 dpi, or at the printer's own resolution when that is lower, so that the memory it takes does not grow with
    /// the size of the page.
    /// </remarks>
    ActualSize,
}
