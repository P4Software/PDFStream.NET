using System.Reflection;

namespace PDFStream.NET.Workers;

/// <summary>What is known about the running program and the process it runs in, to decide whether it can start itself.</summary>
/// <param name="ProcessPath">The .exe of the process.</param>
/// <param name="AssemblyPath">The path of the program's .dll; empty in a single-file program, and <see langword="null"/> when
/// the process did not start as a .NET program.</param>
/// <param name="FirstArgument">The first element of <see cref="Environment.GetCommandLineArgs"/>: the .exe in a single-file
/// program, also when that unpacks itself into another folder, and the .dll in every other one.</param>
/// <param name="IsSetUp">Whether the program called <see cref="PdfPrintWorker.TryRun"/> from its <c>Main</c>.</param>
internal sealed record HostProgram(string? ProcessPath, string? AssemblyPath, string? FirstArgument, bool IsSetUp)
{
    private static volatile bool s_isSetUp;

    /// <summary>The program that runs now.</summary>
    internal static HostProgram Current =>
        new(Environment.ProcessPath, PathOf(Assembly.GetEntryAssembly()), Environment.GetCommandLineArgs().FirstOrDefault(), s_isSetUp);

    /// <summary>The arguments the process was really started with, without the program itself.</summary>
    internal static string[] Arguments => Environment.GetCommandLineArgs().Skip(1).ToArray();

    /// <summary>
    /// Remembers that this program calls <see cref="PdfPrintWorker.TryRun"/>. Only a call with the real arguments of the
    /// process counts. That is what <c>Main</c> passes, and it is no proof when something else in the process passes other
    /// ones, for example a test inside a test host, whose <c>Main</c> knows nothing about workers.
    /// </summary>
    internal static void RememberSetUp(string[] args)
    {
        if (Arguments.SequenceEqual(args))
        {
            s_isSetUp = true;
        }
    }

    /// <summary>
    /// How to start this program again, or <see langword="null"/> when the process is not its own: in IIS the program runs
    /// inside w3wp.exe, and a native program can host .NET as well. Starting those again would not start this program.
    /// </summary>
    internal WorkerCommand? OwnCommand()
    {
        // A native program that hosts .NET has the same first argument as a single-file program, but no assembly.
        if (ProcessPath is null || AssemblyPath is null)
        {
            return null;
        }

        // A single-file program is its own .exe. Its assembly has a path only when it unpacks itself.
        if (string.Equals(FirstArgument, ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            return new WorkerCommand(ProcessPath);
        }

        if (AssemblyPath.Length == 0)
        {
            return null;
        }

        // "dotnet app.dll"
        if (string.Equals(Path.GetFileName(ProcessPath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return new WorkerCommand(ProcessPath, AssemblyPath);
        }

        // The .exe the .NET SDK writes next to app.dll is app.exe.
        return string.Equals(Path.ChangeExtension(AssemblyPath, ".exe"), ProcessPath, StringComparison.OrdinalIgnoreCase)
            ? new WorkerCommand(ProcessPath)
            : null;
    }

    // In a single-file program the location is empty, which is what the analyser warns about, and what is wanted here.
#pragma warning disable IL3000
    private static string? PathOf(Assembly? assembly) => assembly?.Location;
#pragma warning restore IL3000
}
