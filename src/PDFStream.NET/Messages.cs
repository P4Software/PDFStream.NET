using System.Globalization;
using System.Resources;

namespace PDFStream.NET;

/// <summary>
/// The plain-language text for every <see cref="PrintStatus"/>. Each message says what happened and,
/// for a failure, ends with what to do next, so it can be shown to an end user as it is. Technical text,
/// such as an exception's message, never goes in here; it belongs in <see cref="PrintResult.Details"/>.
/// </summary>
/// <remarks>
/// <para>
/// The texts are in the resource files <c>Resources/Strings.resx</c> (English) and <c>Resources/Strings.es.resx</c>
/// (Spanish), one entry per method here, and every text exists in both. A message is written in the language of
/// <see cref="CultureInfo.CurrentUICulture"/> at the moment its method is called: Spanish for any Spanish culture
/// (es-PA, es-MX, es-ES, ...), English for every other one.
/// </para>
/// <para>
/// A message is always one whole text from one file, never put together from parts, so it cannot be half in one
/// language and half in the other.
/// </para>
/// </remarks>
internal static class Messages
{
    /// <summary>Finds the texts. English is inside the library itself, Spanish in <c>es/PDFStream.NET.resources.dll</c>.</summary>
    private static readonly ResourceManager Texts = new("PDFStream.NET.Resources.Strings", typeof(Messages).Assembly);

    /// <summary>Returns the standard message for a status.</summary>
    /// <param name="status">The status to describe.</param>
    internal static string For(PrintStatus status) => status switch
    {
        PrintStatus.Ok => Ok(),
        PrintStatus.FileNotFound => FileNotFound(),
        PrintStatus.InvalidPdf => InvalidPdf(),
        PrintStatus.PasswordRequired => PasswordRequired(),
        PrintStatus.PasswordInvalid => PasswordInvalid(),
        PrintStatus.PrinterNotFound => PrinterNotFound(),
        PrintStatus.PrinterUnavailable => PrinterUnavailable(),
        PrintStatus.InvalidPageRange => InvalidPageRange(),
        PrintStatus.PageNotFound => PageNotFound(),
        PrintStatus.InvalidOptions => InvalidOptions(),
        PrintStatus.Cancelled => Cancelled(),
        PrintStatus.UnknownError => UnknownError(),
        PrintStatus.LimitExceeded => LimitExceeded(),
        PrintStatus.WorkerUnavailable => WorkerUnavailable(),
        PrintStatus.WorkerFailed => WorkerFailed(),
        PrintStatus.TimedOut => TimedOut(),

        // A status added to the enum without a message must fail loudly in the tests rather than
        // reach a user with an empty text.
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "No message is defined for this status."),
    };

    /// <summary>The job printed.</summary>
    internal static string Ok() =>
        Text(nameof(Ok));

    /// <summary>The file is missing or unreadable.</summary>
    internal static string FileNotFound() =>
        Text(nameof(FileNotFound));

    /// <summary>The bytes are not a usable PDF.</summary>
    internal static string InvalidPdf() =>
        Text(nameof(InvalidPdf));

    /// <summary>A protected PDF without a password.</summary>
    internal static string PasswordRequired() =>
        Text(nameof(PasswordRequired));

    /// <summary>A protected PDF with the wrong password.</summary>
    internal static string PasswordInvalid() =>
        Text(nameof(PasswordInvalid));

    /// <summary>No installed printer has that name.</summary>
    internal static string PrinterNotFound() =>
        Text(nameof(PrinterNotFound));

    /// <summary>The printer cannot be opened or rejects the settings.</summary>
    internal static string PrinterUnavailable() =>
        Text(nameof(PrinterUnavailable));

    /// <summary>The page range text is malformed.</summary>
    internal static string InvalidPageRange() =>
        Text(nameof(InvalidPageRange));

    /// <summary>The page range names a page the PDF does not have.</summary>
    internal static string PageNotFound() =>
        Text(nameof(PageNotFound));

    /// <summary>The options themselves are unusable.</summary>
    internal static string InvalidOptions() =>
        Text(nameof(InvalidOptions));

    /// <summary>
    /// The requested paper source (tray) is not one of the printer's. No existing status text can
    /// name the printer's real trays, which is what lets the caller fix the setting, so this one
    /// takes them as a list.
    /// </summary>
    /// <param name="requested">The paper source name the caller asked for.</param>
    /// <param name="available">The paper source names the printer reports; may be empty.</param>
    internal static string UnknownPaperSource(string requested, IReadOnlyList<string> available) =>
        available.Count == 0
            ? Text("UnknownPaperSourceNoneAvailable", requested)
            : Text(nameof(UnknownPaperSource), requested, string.Join(", ", available));

    /// <summary>
    /// The output file cannot be written to: the path is malformed, names a folder, or its folder
    /// does not exist. Reported before printing so no job is started that is bound to fail.
    /// </summary>
    /// <param name="path">The output file path the caller gave.</param>
    internal static string InvalidOutputFile(string path) =>
        Text(nameof(InvalidOutputFile), path);

    /// <summary>The printer queue is paused in Windows.</summary>
    /// <param name="printerName">The printer, as Windows lists it.</param>
    internal static string PrinterPaused(string printerName) =>
        Text(nameof(PrinterPaused), printerName);

    /// <summary>The printer is set to "Use printer offline" in Windows.</summary>
    /// <param name="printerName">The printer, as Windows lists it.</param>
    internal static string PrinterWorkOffline(string printerName) =>
        Text(nameof(PrinterWorkOffline), printerName);

    /// <summary>Windows reports the printer as not available.</summary>
    /// <param name="printerName">The printer, as Windows lists it.</param>
    internal static string PrinterNotAvailable(string printerName) =>
        Text(nameof(PrinterNotAvailable), printerName);

    /// <summary>The printer is being removed from Windows.</summary>
    /// <param name="printerName">The printer, as Windows lists it.</param>
    internal static string PrinterPendingDeletion(string printerName) =>
        Text(nameof(PrinterPendingDeletion), printerName);

    /// <summary>Windows could not open the printer's queue, for a reason other than a stopped spooler.</summary>
    /// <param name="printerName">The printer, as Windows lists it.</param>
    internal static string PrinterCannotBeOpened(string printerName) =>
        Text(nameof(PrinterCannotBeOpened), printerName);

    /// <summary>The Windows Print Spooler service is not running.</summary>
    internal static string SpoolerNotRunning() =>
        Text(nameof(SpoolerNotRunning));

    /// <summary>The job was stopped.</summary>
    internal static string Cancelled() =>
        Text(nameof(Cancelled));

    /// <summary>Anything else.</summary>
    internal static string UnknownError() =>
        Text(nameof(UnknownError));

    /// <summary>
    /// A page could not be drawn by either print path, so the job was stopped. The job is aborted
    /// rather than finished, so no half-drawn sheet should come out; the text says "may have been
    /// withdrawn" because the print system, not this library, removes an aborted job from the queue.
    /// </summary>
    /// <param name="pageNumber">The page that failed, counted from 1.</param>
    internal static string PageFailed(int pageNumber) =>
        Text(nameof(PageFailed), pageNumber);

    /// <summary>
    /// The page had to be sent as pictures (the printer refused it as drawing commands, or it is far larger than the
    /// sheet) and there was no memory for even one of them. The size of the page has no part in it.
    /// </summary>
    /// <param name="pageNumber">The page that failed, counted from 1.</param>
    internal static string PageTooLarge(int pageNumber) =>
        Text(nameof(PageTooLarge), pageNumber);

    /// <summary>
    /// The page shares its content with another page of the PDF, and that page's form field values could have been
    /// printed on it, or its own more than once (a see-through field then comes out too dark), so the job was stopped
    /// instead. Both ways out always work: every job opens the PDF afresh and
    /// prepares only the pages it prints, so a page printed alone carries no other page's fields, and in a PDF whose
    /// fields are already part of the pages there is nothing left to prepare.
    /// </summary>
    /// <param name="pageNumber">The page that was not printed, counted from 1.</param>
    internal static string PageSharesContent(int pageNumber) =>
        Text(nameof(PageSharesContent), pageNumber);

    /// <summary>The job is over a limit, whichever one it is. The three messages below say which, and are used instead.</summary>
    internal static string LimitExceeded() =>
        Text(nameof(LimitExceeded));

    /// <summary>
    /// The PDF is over the size limit of the calling program. Only the limit is named: the size of the PDF is not known
    /// for every stream, and rounded it could look the same as the limit. The exact sizes are in the details.
    /// </summary>
    /// <param name="maxBytes">The limit, in bytes.</param>
    internal static string PdfTooLarge(long maxBytes) =>
        Text(nameof(PdfTooLarge), Size(maxBytes));

    /// <summary>The PDF does not fit in one .NET array, so the library cannot open it whatever the options say.</summary>
    internal static string PdfTooLargeToOpen() =>
        Text(nameof(PdfTooLargeToOpen));

    /// <summary>The job has more pages than the calling program allows.</summary>
    /// <param name="pages">The pages of the job, every copy counted.</param>
    /// <param name="maxPages">The limit, in pages.</param>
    internal static string TooManyPages(Int128 pages, int maxPages) =>
        Text(nameof(TooManyPages), pages, maxPages);

    /// <summary>The settings for the worker process are unusable.</summary>
    /// <param name="minimumMemoryBytes">The lowest memory limit that is accepted, in bytes.</param>
    internal static string InvalidWorkerOptions(long minimumMemoryBytes) =>
        Text(nameof(InvalidWorkerOptions), Size(minimumMemoryBytes));

    /// <summary>The worker process could not be started or did not answer, for a reason only the details can name.</summary>
    internal static string WorkerUnavailable() =>
        Text(nameof(WorkerUnavailable));

    /// <summary>
    /// The program cannot be its own worker: it does not call <see cref="PdfPrintWorker.TryRun"/>, or it runs inside
    /// another program, such as IIS.
    /// </summary>
    internal static string WorkerNotSetUp() =>
        Text(nameof(WorkerNotSetUp));

    /// <summary>
    /// The worker program is not there. The path is not named: it is a setting of the program and no business of the
    /// person who prints. The details have it.
    /// </summary>
    internal static string WorkerProgramNotFound() =>
        Text(nameof(WorkerProgramNotFound));

    /// <summary>The calling thread impersonates an account, and a worker process would print as another one.</summary>
    internal static string WorkerImpersonation() =>
        Text(nameof(WorkerImpersonation));

    /// <summary>The worker program contains another version of this library, with another protocol.</summary>
    internal static string WorkerVersionMismatch() =>
        Text(nameof(WorkerVersionMismatch));

    /// <summary>The worker process ended or answered wrongly after it got the job.</summary>
    internal static string WorkerFailed() =>
        Text(nameof(WorkerFailed));

    /// <summary>The job took longer than its time limit.</summary>
    internal static string TimedOut() =>
        Text(nameof(TimedOut));

    /// <summary>The job was cancelled, and the worker process had to be ended for it, so the number of pages is not known.</summary>
    internal static string CancelledWorkerEnded() =>
        Text(nameof(CancelledWorkerEnded));

    /// <summary>
    /// Writes a size as a whole number of MB, KB or bytes (1 MB is 1024 x 1024 bytes, as Windows counts), which reads
    /// the same in both languages. It is rounded down, so a PDF over the limit is always "larger than" the result, and
    /// a unit is used only when it is exact or the number has at least two digits, so the rounding stays small.
    /// </summary>
    private static string Size(long bytes)
    {
        const long KB = 1024;
        const long MB = 1024 * KB;
        (long value, string unit) = bytes switch
        {
            >= 10 * MB => (bytes / MB, "MB"),
            >= MB when bytes % MB == 0 => (bytes / MB, "MB"),
            >= 10 * KB => (bytes / KB, "KB"),
            >= KB when bytes % KB == 0 => (bytes / KB, "KB"),
            _ => (bytes, "bytes"),
        };
        return string.Create(CultureInfo.InvariantCulture, $"{value} {unit}");
    }

    /// <summary>Reads one text in the current UI language and fills in its placeholders.</summary>
    /// <param name="name">The name of the text in the resource files.</param>
    /// <param name="values">What goes into <c>{0}</c>, <c>{1}</c> and so on.</param>
    private static string Text(string name, params object[] values)
    {
        // Numbers are written as plain digits in every language, so the format never depends on the culture.
        string text = Read(name, CultureInfo.CurrentUICulture);
        return values.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, values);
    }

    /// <summary>Reads one text in the given language, or in English when that language is not available.</summary>
    private static string Read(string name, CultureInfo culture)
    {
        string? text = null;
        try
        {
            text = Texts.GetString(name, culture);
        }
        catch (Exception)
        {
            // A missing Spanish file is not an error for .NET (it gives the English text), but a damaged one can be.
            // The print methods promise a result and never an exception, so the English text below has to do.
        }

        // The tests check that every name used here exists, so the last part is never reached.
        return text
            ?? Texts.GetString(name, CultureInfo.InvariantCulture)
            ?? throw new MissingManifestResourceException($"The message text '{name}' is missing.");
    }
}
