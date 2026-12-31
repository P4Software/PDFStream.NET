namespace PDFStream.NET.Engine;

/// <summary>
/// Thrown instead of drawing a page on a device context when the memory for the bitmaps PDFium may need for it cannot be
/// had. It is an <see cref="InvalidOperationException"/>, the engine's signal that a page could not be drawn there and
/// that pictures may work, and a type of its own so that the painter can report why the page became pictures.
/// </summary>
internal sealed class NoDrawingMemoryException : InvalidOperationException
{
    /// <summary>Creates the exception for a page.</summary>
    /// <param name="pageIndex">The zero-based index of the page.</param>
    internal NoDrawingMemoryException(int pageIndex)
        : base($"There is not enough memory to draw page {pageIndex + 1} on the device context.")
    {
    }
}
