using System.Drawing;
using System.Runtime.InteropServices;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;
using PDFStream.NET.Tests.Printing;

namespace PDFStream.NET.TestWorker;

/// <summary>
/// Jobs onto bitmaps whose events must be the same in a worker process and in the calling one. The name of the job's
/// document says which one it is, so the same runner serves in both. They have three pages unless the name says otherwise.
/// </summary>
internal static class EventScenario
{
    /// <summary>The page is drawn as drawing commands, or as whatever the document itself needs.</summary>
    internal const string Plain = "plain";

    /// <summary>The device context takes nothing.</summary>
    internal const string Refused = "refused";

    /// <summary>There is no memory for the bitmaps PDFium may need.</summary>
    internal const string NoMemory = "no memory";

    /// <summary>There is no room for copies of form pages.</summary>
    internal const string SmallBudget = "small budget";

    /// <summary>The second page cannot be drawn either way, with an HRESULT.</summary>
    internal const string PageFails = "page fails";

    /// <summary>The queue of a printer that does not exist is looked at before a job that succeeds.</summary>
    internal const string QueueFails = "queue fails";

    /// <summary>The job is cancelled during the first page.</summary>
    internal const string Cancelled = "cancelled";

    /// <summary>The process ends with an access violation during the second page. Only for a worker.</summary>
    internal const string Crashes = "crashes";

    /// <summary>The second page never ends. Only for a worker.</summary>
    internal const string Hangs = "hangs";

    internal static readonly PrintJobRunner Runner = (doc, pages, settings, name, scale, token, report) =>
    {
        using var controller = new FakePrintController();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        IPdfDocument document = doc;
        switch (name)
        {
            case Refused:
                document = new FakePdfDocument(doc) { RefuseDeviceContext = true };
                break;

            case NoMemory:
                ((PdfiumDocument)doc).HasDrawingMemory = _ => false;
                break;

            case SmallBudget:
                ((PdfiumDocument)doc).CopyBudgetBytes = 1;
                break;

            case PageFails:
                document = new FakePdfDocument(doc)
                {
                    RefuseDeviceContext = true,
                    BitmapFailure = page => page == 1 ? new ExternalException("The page failed (test).", unchecked((int)0x80004005)) : null,
                };
                break;

            case QueueFails:
                PrinterStatusCheck.Check(WinspoolPrinterStatusProbe.Instance, "Not installed", out _, out _, report);
                break;

            case Cancelled:
                document = new FakePdfDocument(doc) { BeforeRender = _ => cancellation.Cancel() };
                break;

            case Crashes:
                document = new FakePdfDocument(doc) { BeforeRender = page => Second(page, () => Marshal.WriteByte(unchecked((nint)0x0001_0000), 1)) };
                break;

            case Hangs:
                document = new FakePdfDocument(doc) { BeforeRender = page => Second(page, () => Thread.Sleep(TimeSpan.FromMinutes(3))) };
                break;
        }

        return PrintJob.Run(document, pages, settings, name, scale, cancellation.Token, controller, report);
    };

    private static void Second(int page, Action action)
    {
        if (page == 1)
        {
            action();
        }
    }
}
