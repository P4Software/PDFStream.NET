namespace PDFStream.NET;

/// <summary>
/// The outcome of a print call. Every failure reason has its own value so a caller can react in
/// code; <see cref="PrintResult.Message"/> carries the same reason in plain language.
/// </summary>
public enum PrintStatus
{
    /// <summary>The pages were rendered and sent to the printer.</summary>
    Ok,

    /// <summary>The PDF file does not exist or could not be read.</summary>
    FileNotFound,

    /// <summary>The data is not a PDF, or the PDF is damaged and cannot be opened.</summary>
    InvalidPdf,

    /// <summary>The PDF is protected and no password was supplied.</summary>
    PasswordRequired,

    /// <summary>The PDF is protected and the supplied password is wrong.</summary>
    PasswordInvalid,

    /// <summary>No printer with the given name is installed.</summary>
    PrinterNotFound,

    /// <summary>The printer exists but could not be opened, or the requested settings are not valid for it.</summary>
    PrinterUnavailable,

    /// <summary>The page range text is malformed, for example "5-2", "0" or "abc".</summary>
    InvalidPageRange,

    /// <summary>The page range is well formed but names a page the PDF does not have.</summary>
    PageNotFound,

    /// <summary>The print options are not usable, for example a missing printer name or fewer than one copy.</summary>
    InvalidOptions,

    /// <summary>Printing was cancelled before it finished; some pages may already have been sent.</summary>
    Cancelled,

    /// <summary>Something unexpected went wrong that none of the other values describes.</summary>
    UnknownError,

    // New values go at the end: compiled programs contain the numbers of the existing ones.

    /// <summary>
    /// The job was refused before anything was sent to the printer, because it exceeds a limit set in the options
    /// (<see cref="PrintOptions.MaxPdfBytes"/> or <see cref="PrintOptions.MaxPagesPerJob"/>) or because the PDF is
    /// larger than the library can open at all (about 2 GB).
    /// </summary>
    LimitExceeded,

    /// <summary>
    /// The job was to be printed in a worker process (<see cref="PrintOptions.Worker"/>) and never reached one, so nothing
    /// was printed: the program is not prepared for it, the worker program was not found or could not be started, or it
    /// did not answer.
    /// </summary>
    WorkerUnavailable,

    /// <summary>
    /// The worker process got the job and ended, or answered wrongly, before it reported a result. A PDF that crashes the
    /// PDF engine ends like this. Pages may already have reached the printer: check the print queue before printing again.
    /// </summary>
    WorkerFailed,

    /// <summary>
    /// The job took longer than <see cref="PrintWorkerOptions.Timeout"/>, and the worker process was ended. Pages may
    /// already have reached the printer: check the print queue before printing again.
    /// </summary>
    TimedOut,
}
