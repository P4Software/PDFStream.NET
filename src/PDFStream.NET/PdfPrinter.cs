using System.Diagnostics;
using System.Drawing.Printing;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;
using PDFStream.NET.Workers;

namespace PDFStream.NET;

/// <summary>
/// Runs one print job on a Windows printer. This is the delegate form of <see cref="PrintJob.Run"/>
/// without its optional print controller, so tests can replace the job and the facade can be checked
/// without a printer.
/// </summary>
/// <param name="doc">The open document.</param>
/// <param name="pages">Zero-based page indexes, in print order.</param>
/// <param name="settings">Ready printer settings.</param>
/// <param name="documentName">The name for the print queue; may be blank.</param>
/// <param name="scale">How each page is sized onto the paper.</param>
/// <param name="token">Cancels the job between pages.</param>
/// <param name="report">The report of the job to fill in, or <see langword="null"/> when nobody listens to its events.</param>
/// <returns>What the job did.</returns>
internal delegate PrintResult PrintJobRunner(
    IPdfDocument doc,
    IReadOnlyList<int> pages,
    PrinterSettings settings,
    string documentName,
    ScaleMode scale,
    CancellationToken token,
    JobReport? report);

/// <summary>
/// Silently prints a PDF on a Windows printer: no dialog, no PDF viewer and no command line. Pass the PDF
/// as a file path, a stream or a byte array together with the <see cref="PrintOptions"/>, and read the
/// returned <see cref="PrintResult"/>.
/// </summary>
/// <remarks>
/// <para>
/// None of the methods throws managed exceptions for bad input or printer problems (a missing file, a damaged
/// or protected PDF, a wrong printer name, a paused printer, a bad page range, even an unexpected internal
/// failure): each returns a <see cref="PrintResult"/> whose <see cref="PrintResult.Message"/> says in plain
/// language what happened and what to do next. The technical cause, when there is one, is in
/// <see cref="PrintResult.Details"/>, for a log.
/// </para>
/// <para>
/// Limits: PDFium runs inside the calling process without a sandbox, so a malformed or hostile PDF that causes a
/// memory fault inside it ends the whole process, which .NET cannot catch; print PDFs you do not trust in a
/// worker process (<see cref="PrintOptions.Worker"/>). One process-wide lock is held while a page is drawn, so a
/// printer driver that hangs stalls every print in the process, and cancellation is checked between pages only. The
/// "Security and limits" section of the usage guide (docs/usage.md) explains these.
/// </para>
/// <para>
/// The steps run in this order, and the first problem ends the call: the options are checked, the size of
/// the PDF is compared with <see cref="PrintOptions.MaxPdfBytes"/>, the PDF is opened, the page range is checked against
/// the real page count and the pages against <see cref="PrintOptions.MaxPagesPerJob"/>, the printer and its settings are
/// prepared, and then the job runs. A PDF that is protected only by an owner password (restrictions but
/// no open password) prints without any password.
/// </para>
/// <para>
/// PDFium, the engine that reads and draws the PDF, is not thread-safe, so every call into it is made under
/// one lock for the whole process. The lock is held for a single engine call (opening the PDF, measuring or
/// drawing one page, closing it), not for a whole job. The methods may therefore be called from several
/// threads at once: the jobs run side by side and their engine work takes turns, so they interleave at page
/// level and each takes longer than it would alone. Each call is still its own print job with its own pages
/// in their own order, and no call fails because another one is running.
/// </para>
/// </remarks>
public static class PdfPrinter
{
    /// <summary>The job runner used outside the tests: the real print job.</summary>
    internal static readonly PrintJobRunner RealJob = (doc, pages, settings, documentName, scale, token, report) =>
        PrintJob.Run(doc, pages, settings, documentName, scale, token, controller: null, report);

    /// <summary>The real print job in a worker process, which also tells the number the job has in the print queue.</summary>
    internal static PrintJobRunner RealJobOfWorker(Action<uint> claim) => (doc, pages, settings, documentName, scale, token, report) =>
        PrintJob.Run(doc, pages, settings, documentName, scale, token, new ClaimingPrintController(claim, report, PrintQueue.List), report);

    /// <summary>
    /// Gets the bytes of the PDF under the size limit from the options. When they could not be had, <c>message</c> is a
    /// more specific text than the standard one of the status and <c>details</c> is the technical cause, if there is one.
    /// </summary>
    private delegate PrintStatus PdfReader(long maxBytes, out byte[]? pdf, out string? message, out string? details, JobReport? report);

    /// <summary>Prints a PDF file.</summary>
    /// <param name="path">The path of the PDF file. A missing, unreadable or blank path returns
    /// <see cref="PrintStatus.FileNotFound"/>. A file over <see cref="PrintOptions.MaxPdfBytes"/>, or of 2 GB or more, is
    /// not read and returns <see cref="PrintStatus.LimitExceeded"/>.</param>
    /// <param name="options">What and where to print. <see langword="null"/> returns <see cref="PrintStatus.InvalidOptions"/>.</param>
    /// <param name="cancellationToken">
    /// Stops the job. It is checked before the PDF is opened and between pages; a job stopped between
    /// pages ends normally, so the pages already sent do print and <see cref="PrintResult.PagesPrinted"/> counts them.
    /// </param>
    /// <returns>
    /// The outcome. No managed exception is thrown for bad input or printer problems (see the class remarks for
    /// the limits). <see cref="PrintResult.Succeeded"/> is <see langword="true"/> only when every requested page
    /// was rendered and sent to the printer.
    /// </returns>
    /// <remarks>
    /// Safe to call from several threads at once. PDFium work is serialised one engine call at a time across the
    /// whole process, so concurrent calls run side by side and take turns page by page; each stays its own print job.
    /// </remarks>
    public static PrintResult Print(string path, PrintOptions options, CancellationToken cancellationToken = default) =>
        Print(path, options, new PdfiumEngine(), SystemPrinterCatalog.Instance, RealJob, cancellationToken);

    /// <summary>Prints a PDF read from a stream.</summary>
    /// <param name="pdf">
    /// A readable stream holding the whole PDF, read from its current position to its end. It does not need
    /// to support seeking and is left open: it belongs to the caller. <see langword="null"/>, an empty or an
    /// unreadable stream returns <see cref="PrintStatus.InvalidPdf"/>. One with more bytes left than
    /// <see cref="PrintOptions.MaxPdfBytes"/>, or with 2 GB or more, returns <see cref="PrintStatus.LimitExceeded"/>: a
    /// stream that reports its length is then not read at all, and any other one has been read up to one byte past the
    /// limit.
    /// </param>
    /// <param name="options">What and where to print. <see langword="null"/> returns <see cref="PrintStatus.InvalidOptions"/>.</param>
    /// <param name="cancellationToken">
    /// Stops the job. It is checked before the PDF is opened and between pages; a job stopped between
    /// pages ends normally, so the pages already sent do print and <see cref="PrintResult.PagesPrinted"/> counts them.
    /// </param>
    /// <returns>
    /// The outcome. No managed exception is thrown for bad input or printer problems (see the class remarks for
    /// the limits). <see cref="PrintResult.Succeeded"/> is <see langword="true"/> only when every requested page
    /// was rendered and sent to the printer.
    /// </returns>
    /// <remarks>
    /// Safe to call from several threads at once. PDFium work is serialised one engine call at a time across the
    /// whole process, so concurrent calls run side by side and take turns page by page; each stays its own print job.
    /// </remarks>
    public static PrintResult Print(Stream pdf, PrintOptions options, CancellationToken cancellationToken = default) =>
        Print(pdf, options, new PdfiumEngine(), SystemPrinterCatalog.Instance, RealJob, cancellationToken);

    /// <summary>Prints a PDF held in memory.</summary>
    /// <param name="pdf">The complete PDF file. <see langword="null"/> or empty returns <see cref="PrintStatus.InvalidPdf"/>, and
    /// more bytes than <see cref="PrintOptions.MaxPdfBytes"/> returns <see cref="PrintStatus.LimitExceeded"/>. The array is
    /// not changed or kept.</param>
    /// <param name="options">What and where to print. <see langword="null"/> returns <see cref="PrintStatus.InvalidOptions"/>.</param>
    /// <param name="cancellationToken">
    /// Stops the job. It is checked before the PDF is opened and between pages; a job stopped between
    /// pages ends normally, so the pages already sent do print and <see cref="PrintResult.PagesPrinted"/> counts them.
    /// </param>
    /// <returns>
    /// The outcome. No managed exception is thrown for bad input or printer problems (see the class remarks for
    /// the limits). <see cref="PrintResult.Succeeded"/> is <see langword="true"/> only when every requested page
    /// was rendered and sent to the printer.
    /// </returns>
    /// <remarks>
    /// Safe to call from several threads at once. PDFium work is serialised one engine call at a time across the
    /// whole process, so concurrent calls run side by side and take turns page by page; each stays its own print job.
    /// </remarks>
    public static PrintResult Print(byte[] pdf, PrintOptions options, CancellationToken cancellationToken = default) =>
        Print(pdf, options, new PdfiumEngine(), SystemPrinterCatalog.Instance, RealJob, cancellationToken);

    /// <summary>The file overload with the engine, the printer list and the job replaceable (for tests).</summary>
    internal static PrintResult Print(
        string path,
        PrintOptions options,
        IPdfEngine engine,
        IPrinterCatalog catalog,
        PrintJobRunner runner,
        CancellationToken cancellationToken = default) =>
        Execute(PdfInput.File, options, engine, catalog, runner, WorkerTiming.Default, cancellationToken, (long maxBytes, out byte[]? bytes, out string? message, out string? details, JobReport? report) =>
            PdfSource.Read(path, maxBytes, out bytes, out message, out details, report));

    /// <summary>The stream overload with the engine, the printer list and the job replaceable (for tests).</summary>
    internal static PrintResult Print(
        Stream pdf,
        PrintOptions options,
        IPdfEngine engine,
        IPrinterCatalog catalog,
        PrintJobRunner runner,
        CancellationToken cancellationToken = default) =>
        Execute(PdfInput.Stream, options, engine, catalog, runner, WorkerTiming.Default, cancellationToken, (long maxBytes, out byte[]? bytes, out string? message, out string? details, JobReport? report) =>
            PdfSource.Read(pdf, maxBytes, out bytes, out message, out details, report));

    /// <summary>The byte-array overload with the engine, the printer list and the job replaceable (for tests).</summary>
    internal static PrintResult Print(
        byte[] pdf,
        PrintOptions options,
        IPdfEngine engine,
        IPrinterCatalog catalog,
        PrintJobRunner runner,
        CancellationToken cancellationToken = default) =>
        Execute(PdfInput.Bytes, options, engine, catalog, runner, WorkerTiming.Default, cancellationToken, (long maxBytes, out byte[]? bytes, out string? message, out string? details, JobReport? report) =>
            PdfSource.Read(pdf, maxBytes, out bytes, out message, out details, report));

    /// <summary>The byte-array overload with the time limits of a worker process replaceable (for tests).</summary>
    internal static PrintResult Print(byte[] pdf, PrintOptions options, WorkerTiming timing, CancellationToken cancellationToken = default) =>
        Execute(PdfInput.Bytes, options, new PdfiumEngine(), SystemPrinterCatalog.Instance, RealJob, timing, cancellationToken, (long maxBytes, out byte[]? bytes, out string? message, out string? details, JobReport? report) =>
            PdfSource.Read(pdf, maxBytes, out bytes, out message, out details, report));

    /// <summary>
    /// Prints a job a worker process received. It raises no events: the call is reported in the process that made it, which
    /// gets what it needs for that through <paramref name="report"/>.
    /// </summary>
    internal static PrintResult PrintInWorker(
        byte[] pdf,
        PrintOptions options,
        IPdfEngine engine,
        IPrinterCatalog catalog,
        PrintJobRunner runner,
        CancellationToken cancellationToken,
        JobReport? report) =>
        Execute(options, engine, catalog, runner, WorkerTiming.Default, cancellationToken, (long maxBytes, out byte[]? bytes, out string? message, out string? details, JobReport? readReport) =>
            PdfSource.Read(pdf, maxBytes, out bytes, out message, out details, readReport), report);

    /// <summary>
    /// Runs one print call and reports it to whoever listens to <see cref="PdfStreamEventSource"/>: one start and one stop,
    /// whatever the call returns. When nobody listens it only runs it.
    /// </summary>
    private static PrintResult Execute(
        PdfInput input,
        PrintOptions options,
        IPdfEngine engine,
        IPrinterCatalog catalog,
        PrintJobRunner runner,
        WorkerTiming timing,
        CancellationToken cancellationToken,
        PdfReader read)
    {
        JobReport? report = PdfStreamEventSource.Log.TryBeginJob(input, options);
        if (report is null)
        {
            return Execute(options, engine, catalog, runner, timing, cancellationToken, read, report: null);
        }

        long started = Stopwatch.GetTimestamp();
        PrintResult result = Execute(options, engine, catalog, runner, timing, cancellationToken, read, report);
        report.Duration = Stopwatch.GetElapsedTime(started);
        report.Status = result.Status;
        report.PagesPrinted = result.PagesPrinted;
        PdfStreamEventSource.Log.EndJob(report);
        return result;
    }

    /// <summary>
    /// The steps every overload shares, in the order that reports the cheapest-to-fix problem first:
    /// options, cancellation, size limit, load, page range, page limit, printer settings, job. Nothing escapes as an exception.
    /// With a worker process, everything from opening the PDF on happens there, in the same order and by this method too.
    /// </summary>
    private static PrintResult Execute(
        PrintOptions options,
        IPdfEngine engine,
        IPrinterCatalog catalog,
        PrintJobRunner runner,
        WorkerTiming timing,
        CancellationToken cancellationToken,
        PdfReader read,
        JobReport? report)
    {
        IPdfDocument? document = null;
        try
        {
            // Options first: a wrong option should fail the same way whatever the file is, and before
            // any file or printer is touched.
            if (!PrinterLocator.AreOptionsUsable(options))
            {
                return PrintResult.Failure(PrintStatus.InvalidOptions);
            }

            if (options.Worker is { AreUsable: false })
            {
                return PrintResult.Failure(PrintStatus.InvalidOptions, Messages.InvalidWorkerOptions(PrintWorkerOptions.MinimumMemoryLimitBytes));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return PrintResult.Failure(PrintStatus.Cancelled);
            }

            WorkerCommand? worker = null;
            if (options.Worker is not null && WorkerClient.Check(options.Worker, out worker, report) is { } refused)
            {
                // Before the PDF is read: no file can change this, and it says something about the program.
                return refused;
            }

            PrintStatus loaded = read(options.MaxPdfBytes, out byte[]? pdf, out string? loadMessage, out string? loadDetails, report);
            if (loaded == PrintStatus.Ok && worker is not null)
            {
                return PrintInNewProcess(worker, pdf, options, timing, cancellationToken, report);
            }

            if (loaded == PrintStatus.Ok)
            {
                loaded = PdfSource.Open(engine, pdf, options.Password, out document, report);
            }

            if (loaded != PrintStatus.Ok || document is null)
            {
                return PrintResult.Failure(loaded == PrintStatus.Ok ? PrintStatus.InvalidPdf : loaded, loadMessage, details: loadDetails);
            }

            // Opening a big file can take a while, so a cancellation that arrived meanwhile is honoured
            // before the printer is touched.
            if (cancellationToken.IsCancellationRequested)
            {
                return PrintResult.Failure(PrintStatus.Cancelled);
            }

            // The range is checked against the real page count, which is only known now, and so is the page limit.
            // The limit is divided instead of the pages multiplied: rounding down gives the same answer, and the
            // parser can compare before it builds the list of pages.
            long maxPages = options.MaxPagesPerJob == 0 ? long.MaxValue : options.MaxPagesPerJob / options.Copies;
            if (!PageRangeParser.TryParse(options.Pages, document.PageCount, maxPages, out IReadOnlyList<int> pages, out long pageTotal, out PrintStatus rangeError))
            {
                if (rangeError == PrintStatus.LimitExceeded)
                {
                    return PrintResult.Failure(
                        rangeError,
                        Messages.TooManyPages((Int128)pageTotal * options.Copies, options.MaxPagesPerJob),
                        details: TechnicalDetails.OfPageLimit(pageTotal, options.Copies, options.MaxPagesPerJob));
                }

                return PrintResult.Failure(rangeError);
            }

            // The overload with a message, so the cause-specific text (paused queue, the list of paper
            // trays, a stopped Print Spooler) reaches the caller instead of the generic one.
            PrintStatus prepared = PrinterLocator.TryCreateSettings(
                options, catalog, WinspoolPrinterStatusProbe.Instance, out PrinterSettings? settings, out string message, out string? details, report);
            if (prepared != PrintStatus.Ok || settings is null)
            {
                return PrintResult.Failure(prepared == PrintStatus.Ok ? PrintStatus.PrinterUnavailable : prepared, message, details: details);
            }

            // The job's result is passed on as it is: it already counts 0 pages after any failure and the
            // exact number after a cancellation that ended the job normally. A null from a replaced job
            // runner is a bug in that runner and is reported like any other unexpected failure.
            return runner(document, pages, settings, options.DocumentName ?? string.Empty, options.Scale, cancellationToken, report)
                ?? PrintResult.Failure(PrintStatus.UnknownError, details: "The print job returned no result.");
        }
        catch (Exception ex)
        {
            // The promise of this class: no exception reaches the caller. The exception goes into the
            // details, for the person who looks after the program, and never into the message.
            report?.FailedWith(ex);
            return PrintResult.Failure(PrintStatus.UnknownError, details: TechnicalDetails.Of(ex));
        }
        finally
        {
            Release(document);
        }
    }

    /// <summary>
    /// Hands a PDF that was read to a worker process. This process never lets PDFium see it.
    /// </summary>
    private static PrintResult PrintInNewProcess(WorkerCommand worker, byte[]? pdf, PrintOptions options, WorkerTiming timing, CancellationToken cancellationToken, JobReport? report)
    {
        if (report is not null && pdf is not null)
        {
            report.PdfBytes = pdf.Length;
        }

        // What PdfSource.Open says about nothing at all; no process is needed for that.
        if (pdf is null || pdf.Length == 0)
        {
            return PrintResult.Failure(PrintStatus.InvalidPdf);
        }

        return cancellationToken.IsCancellationRequested
            ? PrintResult.Failure(PrintStatus.Cancelled)
            : WorkerClient.Print(worker, pdf, options, timing, cancellationToken, report);
    }

    /// <summary>
    /// Disposes the document on every path. A failure while releasing is swallowed: the outcome of the job
    /// is already decided, and an exception thrown from here would replace the result the caller is owed.
    /// </summary>
    private static void Release(IPdfDocument? document)
    {
        try
        {
            document?.Dispose();
        }
        catch (Exception)
        {
            // Nothing useful can be done with a failed release; the result stands.
        }
    }
}
