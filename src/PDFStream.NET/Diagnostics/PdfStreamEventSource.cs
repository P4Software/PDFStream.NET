using System.Diagnostics.Tracing;
using System.Drawing;
using PDFStream.NET.Engine;

namespace PDFStream.NET.Diagnostics;

/// <summary>
/// The diagnostic events of the library, for the standard .NET tools (an <see cref="EventListener"/> in the program,
/// dotnet-trace, PerfView). Nothing is recorded or sent anywhere unless one of them listens.
/// </summary>
/// <remarks>
/// <para>
/// The name of the source, and the number, name and payload of every event, are described in docs/usage.md
/// ("Diagnostics"), and people write filters for them. So a number is never used for something else, a payload only grows
/// at its end (with a higher <see cref="EventAttribute.Version"/>), and an event that has to change otherwise gets a new
/// number. JobStart and JobStop have to stay next to each other: EventSource takes such a pair for the beginning and the
/// end of an activity.
/// </para>
/// <para>
/// Privacy. No event may ever contain a printer name, a document name, a path, a password, anything read from the PDF
/// but its size and page count, or the text of a message or an exception. Numbers, names of enum values, names of types
/// and names of Windows functions are allowed. The events take their payload from <see cref="JobReport"/> and from the
/// arguments of the methods below, none of which is a text from outside the library. What a worker process sends is
/// checked for that before it gets here.
/// </para>
/// <para>
/// Cost. A job gets a <see cref="JobReport"/> only when something is listening at the moment it starts
/// (<see cref="TryBeginJob"/>). Without one, the code that would raise an event finds <see langword="null"/> and does
/// nothing. It also means that a job that was running when the first listener came is left out whole. A listener that
/// comes while another one is listening can still get the rest of a running job without its start.
/// </para>
/// <para>
/// A listener in the program runs on the thread that prints, inside the call that raises the event. So no event is raised
/// while the PDFium lock is held: a slow listener delays its own job and not the others. An exception from a listener does
/// not come out of these methods; EventSource catches it.
/// </para>
/// </remarks>
[EventSource(Name = SourceName)]
internal sealed class PdfStreamEventSource : EventSource, IJobEvents
{
    /// <summary>The name to listen for.</summary>
    internal const string SourceName = "PDFStream.NET";

    /// <summary>The one instance.</summary>
    internal static readonly PdfStreamEventSource Log = new();

    private static long s_lastJob;

    private PdfStreamEventSource()
    {
    }

    /// <inheritdoc/>
    public bool WantsFailures => IsEnabled(EventLevel.Warning, EventKeywords.None);

    /// <inheritdoc/>
    public bool WantsPages => IsEnabled(EventLevel.Verbose, EventKeywords.None);

    // ---- What the library calls ----

    /// <summary>
    /// Starts reporting a job: gives it a number and raises <see cref="JobStart(long, int, bool, string, string, string, string)"/>.
    /// </summary>
    /// <param name="input">How the PDF came in.</param>
    /// <param name="options">The options as the caller gave them, not checked yet; may be <see langword="null"/>.</param>
    /// <returns>The report to fill in and to hand to <see cref="EndJob"/>, or <see langword="null"/> when nothing is
    /// listening.</returns>
    [NonEvent]
    internal JobReport? TryBeginJob(PdfInput input, PrintOptions? options)
    {
        if (!IsEnabled())
        {
            return null;
        }

        var report = new JobReport(Interlocked.Increment(ref s_lastJob), this);
        if (IsEnabled(EventLevel.Informational, EventKeywords.None))
        {
            string color = options?.Color switch
            {
                true => "Color",
                false => "BlackAndWhite",
                null => "PrinterDefault",
            };
            JobStart(
                report.Job,
                options?.Copies ?? 0,
                options?.OutputFile is not null,
                input.ToString(),
                (options?.Scale ?? default).ToString(),
                (options?.Duplex ?? default).ToString(),
                color);
        }

        return report;
    }

    /// <summary>
    /// Reports the end of a job from its record alone: <see cref="JobFailed(long, int, int, string, string)"/> when it
    /// failed (a cancelled job did not), <see cref="WorkerEnded(long, long, double, long, string, string)"/> when it had a worker
    /// process, then the one stop event.
    /// </summary>
    /// <param name="report">The complete report.</param>
    [NonEvent]
    internal void EndJob(JobReport report)
    {
        if (report.Status is not (PrintStatus.Ok or PrintStatus.Cancelled) && WantsFailures)
        {
            JobFailed(report.Job, report.FailedPage, report.ErrorCode, report.Status.ToString(), report.FailureType);
        }

        if (IsEnabled(EventLevel.Informational, EventKeywords.None))
        {
            if (report.Worker is { } worker)
            {
                WorkerEnded(
                    report.Job,
                    (long?)worker.ExitCode ?? JobReport.Unknown,
                    worker.Start?.TotalMilliseconds ?? JobReport.Unknown,
                    worker.PeakMemory ?? JobReport.Unknown,
                    worker.Outcome.ToString(),
                    worker.PrintJob.ToString());
            }

            JobStop(
                report.Job,
                report.PagesPrinted,
                report.Duration.TotalMilliseconds,
                report.PdfBytes,
                report.PageCount,
                report.PagesAsCommands,
                report.PagesAsPictures,
                report.Status.ToString(),
                report.CopiesMadeBy.ToString());
        }
    }

    /// <inheritdoc/>
    [NonEvent]
    public void PagePainted(long job, int pageIndex, PictureReason why, int bands, Size size, TimeSpan duration)
    {
        if (WantsPages)
        {
            PagePainted(
                job,
                pageIndex + 1,
                bands,
                size.Width,
                size.Height,
                duration.TotalMilliseconds,
                why == PictureReason.None ? "DrawingCommands" : "Pictures",
                why.ToString());
        }
    }

    /// <inheritdoc/>
    [NonEvent]
    public void FormPagePrepared(long job, int pageIndex, PagePreparation how, CopyRejection why)
    {
        if (WantsPages)
        {
            FormPagePrepared(job, pageIndex + 1, how.ToString(), why.ToString());
        }
    }

    /// <inheritdoc/>
    [NonEvent]
    public void WindowsCallFailed(long job, WindowsCallFailure failure)
    {
        if (WantsFailures)
        {
            WindowsCallFailed(job, failure.ErrorCode, failure.Call);
        }
    }

    // ---- The events ----
    // Numbers come before texts in every payload, as Microsoft advises. Enum values are written as their names, so that
    // every tool shows them readably and their numbers stay free to change.

    /// <summary>A print call started.</summary>
    [Event(1, Level = EventLevel.Informational)]
    private void JobStart(long job, int copies, bool toFile, string input, string scale, string duplex, string color) =>
        WriteEvent(1, job, copies, toFile, input, scale, duplex, color);

    /// <summary>A print call returned.</summary>
    [Event(2, Level = EventLevel.Informational)]
    private void JobStop(long job, int pagesPrinted, double durationMs, long pdfBytes, int pageCount, int pagesAsCommands, int pagesAsPictures, string status, string copiesMadeBy) =>
        WriteEvent(2, job, pagesPrinted, durationMs, pdfBytes, pageCount, pagesAsCommands, pagesAsPictures, status, copiesMadeBy);

    /// <summary>A page was put on a sheet.</summary>
    [Event(3, Level = EventLevel.Verbose)]
    private void PagePainted(long job, int page, int bands, int widthPixels, int heightPixels, double durationMs, string method, string pictureReason) =>
        WriteEvent(3, job, page, bands, widthPixels, heightPixels, durationMs, method, pictureReason);

    /// <summary>A page with form fields was prepared for printing.</summary>
    [Event(4, Level = EventLevel.Verbose)]
    private void FormPagePrepared(long job, int page, string preparation, string copyRejection) =>
        WriteEvent(4, job, page, preparation, copyRejection);

    /// <summary>A Windows function failed. The job may go on.</summary>
    [Event(5, Level = EventLevel.Warning)]
    private void WindowsCallFailed(long job, int errorCode, string call) =>
        WriteEvent(5, job, errorCode, call);

    /// <summary>A job failed.</summary>
    [Event(6, Level = EventLevel.Warning)]
    private void JobFailed(long job, int page, int errorCode, string status, string failureType) =>
        WriteEvent(6, job, page, errorCode, status, failureType);

    /// <summary>
    /// The worker process of a job is gone. The name must not end in "Start" or "Stop", which EventSource would take for an
    /// activity. The exit code is a 64-bit number, so that a crash shows as the positive number Windows and
    /// <see cref="PrintResult.Details"/> give, and -1 is free for "not known".
    /// </summary>
    [Event(7, Level = EventLevel.Informational)]
    private void WorkerEnded(long job, long exitCode, double startMs, long peakMemoryBytes, string outcome, string printJob) =>
        WriteEvent(7, job, exitCode, startMs, peakMemoryBytes, outcome, printJob);
}
