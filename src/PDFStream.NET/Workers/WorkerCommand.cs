namespace PDFStream.NET.Workers;

/// <summary>
/// The program to start as a worker, and its command line. The command line can be read by other programs of the computer,
/// so it holds only a marker and the name of the channel.
/// </summary>
/// <param name="Executable">The full path of the .exe to start.</param>
/// <param name="Assembly">The full path of the program's .dll when <paramref name="Executable"/> is the dotnet command;
/// otherwise <see langword="null"/>.</param>
internal sealed record WorkerCommand(string Executable, string? Assembly = null)
{
    /// <summary>The first argument of every worker. No program can have an argument like it by accident.</summary>
    internal const string Marker = "--pdfstream-net-print-worker";

    /// <summary>The arguments of a program that was started as a worker, or <see langword="null"/> when it was not.</summary>
    /// <param name="given">What the program passed on, which can be anything.</param>
    /// <param name="actual">
    /// What the process was started with. It counts as well: a program that passes on an empty list would otherwise do its
    /// normal work a second time in the process that was started to print.
    /// </param>
    internal static string[]? ArgumentsOfWorker(string[]? given, string[] actual) =>
        given is [Marker, ..] ? given
        : actual is [Marker, ..] ? actual
        : null;

    /// <summary>The whole command line, the program's own path first.</summary>
    /// <param name="channel">The name of the channel; letters, digits, dots and hyphens only.</param>
    /// <remarks>
    /// Quotation marks are all the paths need. Both are paths of existing files, so they neither contain a quotation mark
    /// nor end in a backslash, the two things that have to be written differently inside quotation marks.
    /// </remarks>
    internal string CommandLine(string channel) =>
        Assembly is null
            ? $"\"{Executable}\" {Marker} {channel}"
            : $"\"{Executable}\" \"{Assembly}\" {Marker} {channel}";

    /// <summary>
    /// Finds the program to start. It must be certain to run a print job and nothing else: starting a program that does not
    /// know the arguments would start it a second time in the normal way.
    /// </summary>
    /// <param name="executablePath">What the options say; <see langword="null"/> means this program.</param>
    /// <param name="baseDirectory">The folder a relative path is taken from.</param>
    /// <param name="self">The program that asks.</param>
    /// <param name="command">The program, when there is one to start.</param>
    /// <returns><see langword="null"/>, or why no worker can be started.</returns>
    internal static PrintResult? Find(string? executablePath, string baseDirectory, HostProgram self, out WorkerCommand? command)
    {
        command = null;
        if (executablePath is null)
        {
            if (!self.IsSetUp)
            {
                return Refuse(
                    Messages.WorkerNotSetUp(),
                    $"{nameof(PrintWorkerOptions)}.{nameof(PrintWorkerOptions.ExecutablePath)} is not set, and this program has not called {nameof(PdfPrintWorker)}.{nameof(PdfPrintWorker.TryRun)} with the arguments it was started with.");
            }

            command = self.OwnCommand();
            return command is null
                ? Refuse(
                    Messages.WorkerNotSetUp(),
                    $"{nameof(PrintWorkerOptions)}.{nameof(PrintWorkerOptions.ExecutablePath)} is not set, and this program runs inside {self.ProcessPath ?? "an unknown process"}, which is not its own executable, so it cannot be started again as a worker.")
                : null;
        }

        string full;
        try
        {
            full = Path.GetFullPath(executablePath.Trim(), baseDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return Refuse(Messages.WorkerProgramNotFound(), TechnicalDetails.Of(ex));
        }

        if (!full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            return Refuse(Messages.WorkerProgramNotFound(), $"There is no .exe file at {full} that this account can see.");
        }

        if (!self.IsSetUp && string.Equals(full, self.ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            return Refuse(
                Messages.WorkerNotSetUp(),
                $"{nameof(PrintWorkerOptions)}.{nameof(PrintWorkerOptions.ExecutablePath)} is this program itself, which has not called {nameof(PdfPrintWorker)}.{nameof(PdfPrintWorker.TryRun)} with the arguments it was started with.");
        }

        command = new WorkerCommand(full);
        return null;
    }

    private static PrintResult Refuse(string message, string details) =>
        PrintResult.Failure(PrintStatus.WorkerUnavailable, message, details: details);
}
