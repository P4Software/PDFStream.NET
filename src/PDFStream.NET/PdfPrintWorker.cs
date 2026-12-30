using PDFStream.NET.Workers;

namespace PDFStream.NET;

/// <summary>
/// Lets a program be started as the worker process of a print job (see <see cref="PrintOptions.Worker"/>).
/// </summary>
public static class PdfPrintWorker
{
    /// <summary>
    /// Runs one print job when the program was started as a worker process. Call it as the first thing in <c>Main</c>,
    /// before a host is built or anything else is started, and leave <c>Main</c> when it returns <see langword="true"/>.
    /// </summary>
    /// <param name="args">
    /// The arguments of the program, as <c>Main</c> received them. The program counts as one that can be started as a
    /// worker only when they are the arguments the process was really started with. A <c>Main</c> without parameters passes
    /// <c>Environment.GetCommandLineArgs().Skip(1).ToArray()</c>, because the first element is the program itself.
    /// </param>
    /// <param name="exitCode">What the program must return from <c>Main</c> when the result is <see langword="true"/>: 0
    /// when the job was run and its result was delivered, also when it did not print, and another number when that was not
    /// possible.</param>
    /// <returns>
    /// <see langword="true"/> when the program was started as a worker process. The job is then over, and the program must
    /// end. <see langword="false"/> when it was started normally; it then goes on, and can use
    /// <see cref="PrintOptions.Worker"/> without an <see cref="PrintWorkerOptions.ExecutablePath"/>.
    /// </returns>
    /// <remarks>
    /// No exception is thrown. The method is quick when the program was started normally: it only looks at the arguments.
    /// </remarks>
    /// <example>
    /// <code>
    /// public static int Main(string[] args)
    /// {
    ///     if (PdfPrintWorker.TryRun(args, out int code)) return code;
    ///
    ///     // The normal start of the program.
    ///     return 0;
    /// }
    /// </code>
    /// </example>
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (WorkerCommand.ArgumentsOfWorker(args, HostProgram.Arguments) is { } forWorker)
        {
            exitCode = WorkerHost.Run(forWorker);
            return true;
        }

        if (args is not null)
        {
            HostProgram.RememberSetUp(args);
        }

        return false;
    }
}
