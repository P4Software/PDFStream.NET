namespace PDFStream.NET;

/// <summary>
/// The settings for printing in a worker process: a process of its own that opens the PDF, prints it and ends. Set
/// <see cref="PrintOptions.Worker"/> to use one.
/// </summary>
/// <remarks>
/// <para>
/// PDFium, the engine that reads the PDF, is native code. Inside your program, a PDF that makes it crash ends the
/// program, one that makes it loop never lets the print call return, and one that makes it allocate without end takes the
/// program's memory. In a worker process those three things happen to that process alone: the call returns
/// <see cref="PrintStatus.WorkerFailed"/> or <see cref="PrintStatus.TimedOut"/>, and your program goes on.
/// </para>
/// <para>
/// A worker process is not a sandbox. It runs with the rights of your program's account, so a PDF that manages to run code
/// of its own in it can do what that account can do.
/// </para>
/// <para>
/// By default the worker is your own program, started a second time. For that it has to call
/// <see cref="PdfPrintWorker.TryRun"/> as the first thing in its <c>Main</c>.
/// </para>
/// </remarks>
public sealed class PrintWorkerOptions
{
    /// <summary>
    /// The smallest <see cref="MemoryLimitBytes"/> that is accepted.
    /// </summary>
    internal const long MinimumMemoryLimitBytes = 128L * 1024 * 1024;

    /// <summary>
    /// The program to start as the worker: an .exe that calls <see cref="PdfPrintWorker.TryRun"/> as the first thing in its
    /// <c>Main</c>. <see langword="null"/> (the default) means this program itself.
    /// </summary>
    /// <remarks>
    /// Set it when the program that prints does not run in an executable of its own, above all in IIS. A relative path is
    /// taken from the folder of the program (<see cref="AppContext.BaseDirectory"/>), never from the current folder, and
    /// <c>PATH</c> is not searched. The program is started with the rights of your program's account, so the path must not
    /// come from outside, and nobody else may be able to change the file.
    /// </remarks>
    public string? ExecutablePath { get; init; }

    /// <summary>
    /// The most memory the worker process may use, in bytes. 0 (the default) means no limit; a negative number, or a limit
    /// below 128 MB (134,217,728 bytes), returns <see cref="PrintStatus.InvalidOptions"/>.
    /// </summary>
    /// <remarks>
    /// It covers everything the process commits: .NET, the PDF, which is held in memory whole, and what PDFium and the
    /// printer driver need to draw the pages. A worker that reaches it fails to get more memory; it is not ended by Windows.
    /// The job then normally ends with <see cref="PrintStatus.WorkerFailed"/> or <see cref="PrintStatus.UnknownError"/>.
    /// </remarks>
    public long MemoryLimitBytes { get; init; }

    /// <summary>
    /// The longest the job may take in the worker process. When it is over, the process is ended and the call returns
    /// <see cref="PrintStatus.TimedOut"/>. <see cref="TimeSpan.Zero"/> (the default) means no limit; a negative time
    /// returns <see cref="PrintStatus.InvalidOptions"/>.
    /// </summary>
    /// <remarks>
    /// It counts from the moment the job is sent to the process, so reading the PDF and starting the process are not part
    /// of it.
    /// </remarks>
    public TimeSpan Timeout { get; init; }

    /// <summary>Whether the values can be used. Whether the program exists is checked later, when it is to be started.</summary>
    internal bool AreUsable =>
        (ExecutablePath is null || !string.IsNullOrWhiteSpace(ExecutablePath))
        && (MemoryLimitBytes == 0 || MemoryLimitBytes >= MinimumMemoryLimitBytes)
        && Timeout >= TimeSpan.Zero;
}
