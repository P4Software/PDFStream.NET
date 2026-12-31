namespace PDFStream.NET.Workers;

/// <summary>The time limits of the library's own, which are not options, and two places where tests can look in.</summary>
internal sealed record WorkerTiming
{
    /// <summary>What every print call uses outside the tests.</summary>
    internal static readonly WorkerTiming Default = new();

    /// <summary>
    /// The longest from starting the process to its first word. It takes a tenth to a quarter of a second; the limit is for a
    /// server that has just been started and is busy, a virus scanner that reads the program first, or a single-file
    /// program that unpacks itself. Being generous costs nothing in the usual failures: a process that ends is noticed at
    /// once. Only a program that is no worker, and just goes on running, takes this long to be found out.
    /// </summary>
    internal TimeSpan StartLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a cancelled job may take to finish the page in progress before the process is ended. Most pages take well
    /// under a second. A .NET host gives its services 30 seconds to stop, so a service that cancels its jobs then still
    /// gets every result.
    /// </summary>
    internal TimeSpan CancelGrace { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a worker may take to end by itself after its reply. It is better than ending it, because the printer
    /// driver in it is then unloaded in the normal way; the result is known already and does not change.
    /// </summary>
    internal TimeSpan ExitGrace { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long to wait for the print spooler when the print job of a worker that ended without a result is removed. It
    /// takes some milliseconds, unless the queue is on a print server that does not answer.
    /// </summary>
    internal TimeSpan RemovalLimit { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Called with the process id of a new worker that does not run yet and is in no job object, and with the name of its
    /// channel.
    /// </summary>
    internal Action<int, string>? Created { get; init; }

    /// <summary>Called when the job is about to be sent to the worker.</summary>
    internal Action? Sending { get; init; }
}
