namespace PDFStream.NET;

/// <summary>
/// The settings for one print job. Every property is init-only: build the object once with an
/// object initializer and pass it to the print call. Anything left out keeps the printer's own
/// setting, except where a default is stated.
/// </summary>
public sealed class PrintOptions
{
    /// <summary>
    /// The printer to print to, exactly as Windows lists it, including network names such as
    /// <c>\\server\printer</c>. Required: an empty name makes the print call return
    /// <see cref="PrintStatus.InvalidOptions"/> instead of printing.
    /// </summary>
    /// <remarks>
    /// It defaults to an empty string rather than being a C# "required" member so that a
    /// forgotten name becomes a normal result with a message, not a compile-time wall for callers
    /// who fill the options from a settings file.
    /// </remarks>
    public string PrinterName { get; init; } = string.Empty;

    /// <summary>The name shown for the job in the print queue. <see langword="null"/> lets the library choose one.</summary>
    public string? DocumentName { get; init; }

    /// <summary>The password of a protected PDF. <see langword="null"/> or empty means the PDF has no password.</summary>
    public string? Password { get; init; }

    /// <summary>
    /// The pages to print, counted from 1, for example <c>"1-5, 8, 10-12"</c>. Pages print in the
    /// order written. <see langword="null"/> or empty means every page.
    /// </summary>
    public string? Pages { get; init; }

    /// <summary>How many copies to print. Must be at least 1; the default is 1.</summary>
    public int Copies { get; init; } = 1;

    /// <summary>Single-sided or double-sided printing. The default leaves the printer's own setting.</summary>
    public DuplexMode Duplex { get; init; }

    /// <summary>
    /// Colour or black and white. <see langword="null"/> (the default) keeps the printer's own colour setting,
    /// <see langword="true"/> asks the printer for colour and <see langword="false"/> for black and white.
    /// </summary>
    /// <remarks>
    /// The default changes nothing on purpose: a program that sets no colour gets what the printer is set up to
    /// do, as it would printing from any other application. A printer that cannot print in colour prints in
    /// black and white whatever is asked.
    /// </remarks>
    public bool? Color { get; init; }

    /// <summary>How pages are sized onto the paper. The default fits each page to the paper.</summary>
    public ScaleMode Scale { get; init; } = ScaleMode.FitToPage;

    /// <summary>The paper source (tray) name as the printer reports it. <see langword="null"/> keeps the printer's default tray.</summary>
    public string? PaperSource { get; init; }

    /// <summary>
    /// When set, the job is written to this file instead of being sent to the printer's port. It
    /// is how a "print to file" printer such as Microsoft Print to PDF runs without showing a Save As dialog.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The folder must already exist; a relative path is taken from the current folder of the process. An
    /// existing file is replaced. An empty or blank text is not the same as leaving the option out: it returns
    /// <see cref="PrintStatus.InvalidOptions"/>.
    /// </para>
    /// <para>
    /// The print system may still be writing the file when the print call returns: Microsoft Print to PDF
    /// finishes it a moment later. A program that opens the file straight afterwards must wait until the file
    /// can be opened on its own (try again every half second or so, for a few seconds) instead of reading it at once.
    /// </para>
    /// </remarks>
    public string? OutputFile { get; init; }

    /// <summary>
    /// The largest PDF the call accepts, in bytes. A larger one is refused with
    /// <see cref="PrintStatus.LimitExceeded"/>. 0 (the default) means no limit; a negative number returns
    /// <see cref="PrintStatus.InvalidOptions"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It protects memory: the whole PDF is held in memory while it prints. A PDF of exactly this size is accepted.
    /// A file over the limit is not read. A stream that reports its length is refused before it is read; any other
    /// stream is read until one byte more than the limit has arrived, and no further. For a stream only the
    /// bytes from its current position count.
    /// </para>
    /// <para>
    /// Whatever the limit, a file or stream of 2 GB or more cannot be opened, because it does not fit in one .NET
    /// array (at most 2,147,483,591 bytes). It is refused with <see cref="PrintStatus.LimitExceeded"/> as well.
    /// </para>
    /// </remarks>
    public long MaxPdfBytes { get; init; }

    /// <summary>
    /// The most pages one call may send to the printer, copies included. A job with more is refused with
    /// <see cref="PrintStatus.LimitExceeded"/> before anything is printed. 0 (the default) means no limit; a
    /// negative number returns <see cref="PrintStatus.InvalidOptions"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It protects paper and the print queue. The number compared with the limit is the pages of
    /// <see cref="Pages"/> (every page of the PDF when that is empty; a page written twice counts twice) multiplied
    /// by <see cref="Copies"/>. It counts pages, not sheets, so <see cref="Duplex"/> makes no difference. A job of
    /// exactly this many pages is accepted.
    /// </para>
    /// <para>
    /// The copies count whoever makes them. <see cref="PrintResult.PagesPrinted"/> is different: when the printer
    /// driver makes the copies, each page is sent once and counted once, so it can be lower than the number compared
    /// here. It is never higher.
    /// </para>
    /// </remarks>
    public int MaxPagesPerJob { get; init; }

    /// <summary>
    /// Prints in a worker process: a process of its own that opens the PDF, prints it and ends. <see langword="null"/>
    /// (the default) prints in the calling process.
    /// </summary>
    /// <remarks>
    /// Use it for PDFs you do not trust. A PDF that crashes or hangs the PDF engine, or takes all its memory, then ends that
    /// process and not your program. Starting a process makes each job take some tenths of a second longer. The program
    /// has to be prepared for it; see <see cref="PrintWorkerOptions"/>.
    /// </remarks>
    public PrintWorkerOptions? Worker { get; init; }

    /// <summary>
    /// <see cref="OutputFile"/> as a full path, for a worker process, whose current folder is another one.
    /// <see langword="null"/> means it is worked out from <see cref="OutputFile"/>, which every message names in any case.
    /// </summary>
    internal string? OutputFileFullPath { get; init; }
}
