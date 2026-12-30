namespace PDFStream.NET;

/// <summary>
/// What a print call did. The library does not throw managed exceptions for bad input or printer problems; it
/// returns one of these instead. Check <see cref="Succeeded"/>, show <see cref="Message"/> to the person who started
/// the print, and write <see cref="Details"/> to a log together with it.
/// </summary>
public sealed class PrintResult
{
    private PrintResult(PrintStatus status, string message, int pagesPrinted, string? details)
    {
        Status = status;
        Message = message;
        PagesPrinted = pagesPrinted;
        Details = details;
    }

    /// <summary><see langword="true"/> when the pages were rendered and sent to the printer (<see cref="Status"/> is <see cref="PrintStatus.Ok"/>).</summary>
    public bool Succeeded => Status == PrintStatus.Ok;

    /// <summary>The outcome as a value to branch on.</summary>
    public PrintStatus Status { get; }

    /// <summary>
    /// The outcome in plain language, in English or Spanish: what happened and, for a failure, what to do next.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The message is always one of the library's own plain-language texts, so it can be shown to the person who
    /// started the print as it is. It never contains the text of an exception or other technical details; those are
    /// in <see cref="Details"/>. Apart from the fixed text it can contain page numbers and page counts, a size limit,
    /// values the caller passed in (the printer name, the output file path, the paper source name) and the paper
    /// source names the printer reports. Those values are not encoded for HTML, so a web page that shows the message
    /// must encode it like any other text. A public web page that must not repeat its own input, or name the printer's
    /// paper sources, should choose its text from <see cref="Status"/> instead.
    /// </para>
    /// <para>
    /// The language is that of <see cref="System.Globalization.CultureInfo.CurrentUICulture"/> while the print call
    /// runs: Spanish for any Spanish culture (es-PA, es-MX, es-ES, ...), English for every other one. To choose a
    /// language, set that property before the call, or
    /// <see cref="System.Globalization.CultureInfo.DefaultThreadCurrentUICulture"/> once when the program starts.
    /// The text of an existing result does not change afterwards. Branch on <see cref="Status"/>, never on the text.
    /// </para>
    /// </remarks>
    public string Message { get; }

    /// <summary>
    /// Technical text about the cause of a failure, for a log or a support ticket; <see langword="null"/> when there
    /// is nothing technical to add, and always <see langword="null"/> for a successful print.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For a failure caused by an exception it is the exception's type, message, inner exceptions and stack trace,
    /// usually several lines. For a failure known only from a Windows error code it is one line that names the
    /// Windows call and the code. For a job over a limit it is one line with the numbers of
    /// bytes or pages; the size of a stream that does not report its length is only given as "more than" the limit.
    /// </para>
    /// <para>
    /// It can name files, folders and internal parts of the program, so do not show it to end users or in a public
    /// web page. It is not part of <see cref="Message"/> and the library never translates it (a text that comes from
    /// Windows itself can be in the display language of Windows). Its exact text can change in any version, so do
    /// not parse it; branch on <see cref="Status"/>.
    /// </para>
    /// </remarks>
    public string? Details { get; }

    /// <summary>
    /// How many pages were sent to the printer. When the library makes the copies itself (it repeats the whole
    /// document in software because the driver cannot make that many) it is pages times copies; when the
    /// driver makes the copies, each page is sent once and it is the number of pages only. After a cancellation
    /// it is the exact number sent before printing stopped; the job is then finished normally, so those pages
    /// print. After a failure it is 0: the unfinished job is aborted and may have been withdrawn from the print
    /// queue by the print system, so pages drawn before the failure normally do not come out.
    /// It is also 0 when a worker process (<see cref="PrintOptions.Worker"/>) ended or had to be ended before it could
    /// report the number (<see cref="PrintStatus.WorkerFailed"/>, <see cref="PrintStatus.TimedOut"/>, and a cancellation
    /// the worker did not react to); pages may then have reached the printer all the same, and the message says so.
    /// </summary>
    public int PagesPrinted { get; }

    /// <summary>Creates the result of a job that printed.</summary>
    /// <param name="pagesPrinted">The number of pages sent to the printer.</param>
    internal static PrintResult Success(int pagesPrinted) =>
        new(PrintStatus.Ok, Messages.For(PrintStatus.Ok), pagesPrinted, details: null);

    /// <summary>Creates the result of a job that did not (fully) print.</summary>
    /// <param name="status">The reason. It must not be <see cref="PrintStatus.Ok"/>.</param>
    /// <param name="message">A more specific message than the standard one for the status. <see langword="null"/>, empty or blank means the standard one: a blank line is never shown to the user.</param>
    /// <param name="pagesPrinted">The exact pages sent when a cancellation ended the job normally; 0 (the default) after a failure, because an unfinished job is aborted and may have been withdrawn.</param>
    /// <param name="details">The technical cause, written by <see cref="TechnicalDetails"/>. <see langword="null"/>, empty or blank means there is none.</param>
    internal static PrintResult Failure(PrintStatus status, string? message = null, int pagesPrinted = 0, string? details = null)
    {
        // Succeeded is derived from Status, so a "failure" with the Ok status would claim success
        // while the caller meant the opposite. It is a programming error inside the library.
        if (status == PrintStatus.Ok)
        {
            throw new ArgumentException("A failure result cannot have the Ok status.", nameof(status));
        }

        return new PrintResult(
            status,
            string.IsNullOrWhiteSpace(message) ? Messages.For(status) : message,
            pagesPrinted,
            string.IsNullOrWhiteSpace(details) ? null : details);
    }
}
