using System.Drawing;
using System.Runtime.InteropServices;

namespace PDFStream.NET.Engine;

/// <summary>
/// Finds out whether the memory can be had that a page may need when PDFium draws it on a device context by way of
/// bitmaps. Neither PDFium nor GDI reports it when it cannot: the sheet stays blank and the call succeeds.
/// </summary>
internal static class DrawingMemory
{
    /// <summary>
    /// How many blocks of 4 bytes for every device pixel of the page have to be free at the same time. PDFium makes two
    /// bitmaps of that size for a printer (<c>FPDF_RenderPage</c> in fpdf_view.cpp). While it holds them it calls
    /// <c>StretchDIBits</c>, whose result it ignores, and GDI needs room of its own to pass the picture on. That part is
    /// measured, not documented: with room for two blocks an A4 page at 600 dpi was always blank, with three mostly, and
    /// with four it always printed (PDFium 162.0.8244, 32-bit process, Microsoft Print to PDF).
    /// </summary>
    internal const int Blocks = 4;

    /// <summary>
    /// The size from which PDFium refuses to allocate a block, whatever is free (<c>kMallocSizeLimit</c> in
    /// fx_memory_malloc.cpp).
    /// </summary>
    private const long PdfiumBlockLimit = int.MaxValue - 4096;

    /// <summary>
    /// Whether <see cref="Blocks"/> blocks for a page of this size can be had now. They are allocated, held together and
    /// released at once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// PDFium's bitmaps come from the C runtime's <c>malloc</c> (<c>FX_TryAlloc</c>; the bundled build has
    /// <c>pdf_use_partition_alloc = false</c>), and that takes them from the process heap.
    /// <see cref="Marshal.AllocHGlobal(IntPtr)"/> takes its blocks from the same heap, which asks Windows for a block this
    /// large directly. So the check fails when a 32-bit process has no gap that is large enough, and also when the system
    /// or a limit on the process has no memory left to promise. Nothing is written to the blocks, so they never take up
    /// physical memory.
    /// </para>
    /// <para>
    /// Call it with the lock held that every PDFium call is made under, and keep the lock until the page is drawn.
    /// Otherwise the check for one job could take the very memory the drawing of another job needs at that moment.
    /// </para>
    /// </remarks>
    /// <param name="page">The size of the whole page as placed, in device pixels.</param>
    public static bool IsAvailableFor(Size page)
    {
        // PDFium asks for four bytes more than the pixels.
        long bytes = (4L * page.Width * page.Height) + 4;
        if (bytes >= PdfiumBlockLimit)
        {
            return false;
        }

        var held = new IntPtr[Blocks];
        try
        {
            for (int i = 0; i < held.Length; i++)
            {
                held[i] = Marshal.AllocHGlobal((IntPtr)bytes);
            }

            return true;
        }
        catch (OutOfMemoryException)
        {
            return false;
        }
        finally
        {
            foreach (IntPtr block in held)
            {
                Marshal.FreeHGlobal(block);
            }
        }
    }
}
