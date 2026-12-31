using System.Diagnostics;
using System.Runtime.InteropServices;
using PDFStream.NET.Tests.Localization;
using PDFStream.NET.Tests.Printing;
using Xunit;

namespace PDFStream.NET.Tests.Sample;

/// <summary>
/// Starts a copy of the test-print sample that has lost its pdfium.dll, in a process of its own, where somebody else
/// has put one: in the current directory and in a folder of PATH.
/// </summary>
/// <remarks>
/// The planted file is the real pdfium.dll, and the PDF is not a valid one. So the answer tells whether pdfium.dll was
/// loaded: only PDFium can find the PDF to be damaged. Nothing is ever printed.
/// </remarks>
public sealed class PlantedEngineTests
{
    private static readonly string[] SampleFiles =
    [
        "PDFStream.NET.TestPrint.dll",
        "PDFStream.NET.TestPrint.deps.json",
        "PDFStream.NET.TestPrint.runtimeconfig.json",
        "PDFStream.NET.dll",
        "System.Drawing.Common.dll",
        "System.Private.Windows.Core.dll",
        "System.Private.Windows.GdiPlus.dll",
        "Microsoft.Win32.SystemEvents.dll",
    ];

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void A_pdfium_dll_in_the_current_directory_or_in_PATH_is_not_loaded(bool inCurrentDirectory, bool inPath)
    {
        using ProgramFolder program = CreateProgram();
        using ProgramFolder planted = new();
        using ProgramFolder empty = new();
        CopyEngine(planted.Path);

        string output = Run(program, inCurrentDirectory ? planted.Path : empty.Path, inPath ? planted.Path : empty.Path);

        Assert.True(Says(PrintStatus.UnknownError, output) && output.Contains(nameof(DllNotFoundException)), output);
        Assert.False(Says(PrintStatus.InvalidPdf, output), output);
    }

    /// <summary>The counterpart: the same program with the same file in its own folder does load it.</summary>
    [Fact]
    public void The_same_pdfium_dll_in_the_folder_of_the_program_is_loaded()
    {
        using ProgramFolder program = CreateProgram();
        using ProgramFolder empty = new();
        CopyEngine(program.Path);

        string output = Run(program, empty.Path, empty.Path);

        Assert.True(Says(PrintStatus.InvalidPdf, output), output);
    }

    /// <summary>
    /// The program is its own worker. If it did not call TryRun, the library would refuse to start it, and the PDF would
    /// never be looked at.
    /// </summary>
    [Fact]
    public void The_program_prints_through_a_second_process_of_itself()
    {
        using ProgramFolder program = CreateProgram(worker: true);
        CopyEngine(program.Path);

        string output = Run(program, program.Path, program.Path);

        Assert.True(Says(PrintStatus.InvalidPdf, output), output);
        Assert.False(Says(PrintStatus.WorkerUnavailable, output), output);
    }

    /// <summary>Whether the program, which runs in English here, showed the message of a status.</summary>
    private static bool Says(PrintStatus status, string output) => output.Contains(UiCulture.Run("en", () => Messages.For(status)));

    /// <summary>A copy of the sample as it is after a build, without any pdfium.dll.</summary>
    private static ProgramFolder CreateProgram(bool worker = false)
    {
        // The sample checks that the printer is installed before it calls the library.
        TestPrinters.RequireMicrosoftPrintToPdf();

        ProgramFolder program = new();
        foreach (string file in SampleFiles)
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(program.Path, file));
        }

        program.CreateFile("test.pdf");
        program.WriteSettings($$"""{ "Language": "en", "PrinterName": "{{TestPrinters.MicrosoftPrintToPdf}}", "OutputFile": "never-written.pdf", "SeparateProcess": {{(worker ? "true" : "false")}}, "ReallyPrint": true }""");
        return program;
    }

    /// <summary>Copies the pdfium.dll for this process, which is next to the tests or, in a build for every architecture, under runtimes.</summary>
    private static void CopyEngine(string folder)
    {
        string beside = Path.Combine(AppContext.BaseDirectory, "pdfium.dll");
        string architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        string source = File.Exists(beside) ? beside : Path.Combine(AppContext.BaseDirectory, "runtimes", $"win-{architecture}", "native", "pdfium.dll");
        File.Copy(source, Path.Combine(folder, "pdfium.dll"));
    }

    /// <summary>Runs the program with the .NET this test runs on, and returns everything it showed.</summary>
    private static string Run(ProgramFolder program, string currentDirectory, string path)
    {
        // <dotnet>\shared\Microsoft.NETCore.App\<version>\ is the folder of the runtime, for this architecture.
        string dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
        ProcessStartInfo start = new(dotnet, [Path.Combine(program.Path, SampleFiles[0])])
        {
            WorkingDirectory = currentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["PATH"] = path + ";" + start.Environment["PATH"];

        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("The sample did not end within 60 seconds.");
        }

        return output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
    }
}
