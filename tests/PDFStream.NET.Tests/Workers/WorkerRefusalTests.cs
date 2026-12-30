using System.Security.Principal;
using PDFStream.NET.TestWorker;
using PDFStream.NET.Tests.Fixtures;
using PDFStream.NET.Workers;
using Xunit;

namespace PDFStream.NET.Tests.Workers;

/// <summary>When no worker is started, and which program is started when one is.</summary>
/// <remarks>
/// No test here calls <see cref="PdfPrintWorker.TryRun"/> with the arguments of the test host: the host would then count as
/// a program that can be started as a worker, for every test after it.
/// </remarks>
public sealed class WorkerRefusalTests
{
    private const string Folder = @"C:\Program Files\Señal";

    // ---------------------------------------------------------------- through the public call

    /// <summary>
    /// What the process was started with counts, whatever the program passes on. A program that passes on nothing would
    /// otherwise do its normal work a second time in the process that was started to print.
    /// </summary>
    [Fact]
    public void A_worker_is_recognised_also_when_the_program_does_not_pass_its_arguments_on()
    {
        string[] worker = [WorkerCommand.Marker, "channel"];
        string[] normal = ["print", WorkerCommand.Marker];

        Assert.Same(worker, WorkerCommand.ArgumentsOfWorker(worker, normal));
        Assert.Same(worker, WorkerCommand.ArgumentsOfWorker([], worker));
        Assert.Same(worker, WorkerCommand.ArgumentsOfWorker(null, worker));
        Assert.Same(worker, WorkerCommand.ArgumentsOfWorker(["program.exe", .. worker], worker));
        Assert.Null(WorkerCommand.ArgumentsOfWorker(normal, normal));
        Assert.Null(WorkerCommand.ArgumentsOfWorker(null, []));
    }

    [Fact]
    public void A_program_that_never_called_TryRun_is_refused()
    {
        PrintResult result = Print(new PrintWorkerOptions());

        Assert.Equal((PrintStatus.WorkerUnavailable, Messages.WorkerNotSetUp()), (result.Status, result.Message));
        Assert.Contains("TryRun", result.Details);
    }

    /// <summary>A call from inside another program says nothing about what that program does when it starts.</summary>
    [Fact]
    public void TryRun_with_other_arguments_than_those_of_the_process_does_not_count()
    {
        Assert.False(PdfPrintWorker.TryRun(["not", "the", "arguments", "of", "the", "test", "host"], out int code));
        Assert.Equal(0, code);
        Assert.False(PdfPrintWorker.TryRun(null!, out _));

        Assert.Equal(Messages.WorkerNotSetUp(), Print(new PrintWorkerOptions()).Message);
    }

    [Theory]
    [InlineData("--pdfstream-net-print-worker")]
    [InlineData("--pdfstream-net-print-worker", "one", "two")]
    public void TryRun_never_lets_a_worker_start_normally(params string[] args)
    {
        Assert.True(PdfPrintWorker.TryRun(args, out int code));
        Assert.NotEqual(0, code);
    }

    [Theory]
    [InlineData(@"C:\no such folder\worker.exe")]
    [InlineData("no such worker.exe")]
    [InlineData("PDFStream.NET.TestWorker.dll")]
    [InlineData("bad\0name.exe")]
    [InlineData(@"C:\Windows\System32")]
    public void A_worker_program_that_is_not_there_is_refused(string path)
    {
        PrintResult result = Print(new PrintWorkerOptions { ExecutablePath = path });

        Assert.Equal((PrintStatus.WorkerUnavailable, Messages.WorkerProgramNotFound()), (result.Status, result.Message));
        Assert.NotNull(result.Details);
    }

    /// <summary>A name alone is looked for next to the program, never in PATH, where cmd.exe is.</summary>
    [Fact]
    public void A_relative_path_is_taken_from_the_folder_of_the_program_only()
    {
        Assert.Equal(PrintStatus.PrinterNotFound, Print(new PrintWorkerOptions { ExecutablePath = "PDFStream.NET.TestWorker.exe" }).Status);
        Assert.Equal(Messages.WorkerProgramNotFound(), Print(new PrintWorkerOptions { ExecutablePath = "cmd.exe" }).Message);
    }

    [Fact]
    public void The_path_of_this_very_program_does_not_get_round_the_check()
    {
        PrintResult result = Print(new PrintWorkerOptions { ExecutablePath = Environment.ProcessPath });

        Assert.Equal((PrintStatus.WorkerUnavailable, Messages.WorkerNotSetUp()), (result.Status, result.Message));
    }

    [Fact]
    public void A_thread_that_impersonates_is_refused()
    {
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        PrintResult result = WindowsIdentity.RunImpersonated(self.AccessToken, () => Print(WorkerFixture.Options()));

        Assert.Equal((PrintStatus.WorkerUnavailable, Messages.WorkerImpersonation()), (result.Status, result.Message));
        Assert.Equal(PrintStatus.PrinterNotFound, Print(WorkerFixture.Options()).Status);
    }

    /// <summary>The check comes before the PDF is read, so a mistake in the program shows with any file.</summary>
    [Fact]
    public void A_refusal_comes_before_the_file_is_read_and_after_the_cancellation()
    {
        var options = new PrintOptions { PrinterName = "Not installed", Worker = new PrintWorkerOptions() };

        Assert.Equal(PrintStatus.WorkerUnavailable, PdfPrinter.Print("missing.pdf", options, TestContext.Current.CancellationToken).Status);
        Assert.Equal(PrintStatus.Cancelled, PdfPrinter.Print("missing.pdf", options, new CancellationToken(true)).Status);
    }

    [Theory]
    [InlineData(-1, 0, "worker.exe")]
    [InlineData(1, 0, "worker.exe")]
    [InlineData(PrintWorkerOptions.MinimumMemoryLimitBytes - 1, 0, "worker.exe")]
    [InlineData(0, -1, "worker.exe")]
    [InlineData(0, 0, " ")]
    public void Unusable_worker_settings_are_InvalidOptions(long memoryLimit, int timeoutMilliseconds, string path)
    {
        PrintResult result = Print(new PrintWorkerOptions { MemoryLimitBytes = memoryLimit, Timeout = TimeSpan.FromMilliseconds(timeoutMilliseconds), ExecutablePath = path });

        Assert.Equal(PrintStatus.InvalidOptions, result.Status);
        Assert.Contains("128 MB", result.Message);
    }

    [Fact]
    public void The_largest_settings_are_accepted()
    {
        PrintResult result = Print(WorkerFixture.Options(memoryLimit: long.MaxValue, timeout: TimeSpan.MaxValue));

        Assert.True(result.Status == PrintStatus.PrinterNotFound, $"{result.Status}: {result.Details}");
    }

    [Fact]
    public void Printing_in_the_calling_process_is_the_default()
    {
        Assert.Null(new PrintOptions().Worker);
        Assert.Equal((null, 0L, TimeSpan.Zero), (new PrintWorkerOptions().ExecutablePath, new PrintWorkerOptions().MemoryLimitBytes, new PrintWorkerOptions().Timeout));
    }

    // ---------------------------------------------------------------- the rule for every kind of host

    public static TheoryData<string, string?, string?, string?, string?> Hosts => new()
    {
        { "app.exe", $@"{Folder}\app.exe", $@"{Folder}\app.dll", $@"{Folder}\app.dll", $"\"{Folder}\\app.exe\" --pdfstream-net-print-worker C" },
        { "dotnet app.dll", @"C:\Program Files\dotnet\dotnet.exe", $@"{Folder}\app.dll", $@"{Folder}\app.dll", $"\"C:\\Program Files\\dotnet\\dotnet.exe\" \"{Folder}\\app.dll\" --pdfstream-net-print-worker C" },
        { "single file", $@"{Folder}\app.exe", "", $@"{Folder}\app.exe", $"\"{Folder}\\app.exe\" --pdfstream-net-print-worker C" },
        { "single file that unpacks itself", $@"{Folder}\app.exe", @"C:\Temp\.net\app\x\app.dll", $@"{Folder}\app.exe", $"\"{Folder}\\app.exe\" --pdfstream-net-print-worker C" },
        { "IIS", @"C:\Windows\System32\inetsrv\w3wp.exe", $@"{Folder}\app.dll", $@"{Folder}\app.dll", null },
        { "IIS Express", @"C:\Program Files\IIS Express\iisexpress.exe", $@"{Folder}\app.dll", $@"{Folder}\app.dll", null },
        { "test host", $@"{Folder}\testhost.exe", $@"{Folder}\tests.dll", $@"{Folder}\tests.dll", null },
        { "same name in another folder", @"C:\Other\app.exe", $@"{Folder}\app.dll", $@"{Folder}\app.dll", null },
        { "native host without an entry assembly", $@"{Folder}\native.exe", null, "native", null },
        { "native host whose first argument is its own path", $@"{Folder}\native.exe", null, $@"{Folder}\native.exe", null },
        { "dotnet without an entry assembly", @"C:\Program Files\dotnet\dotnet.exe", null, "x", null },
        { "unknown process", null, $@"{Folder}\app.dll", $@"{Folder}\app.dll", null },
    };

    /// <summary>
    /// A program is started again only when the process is its own. For IIS and the others only this rule is tested, not the
    /// real host.
    /// </summary>
    [Theory]
    [MemberData(nameof(Hosts))]
    public void Only_a_process_that_is_the_program_itself_is_started_again(string host, string? process, string? assembly, string? firstArgument, string? commandLine)
    {
        Assert.Equal((host, commandLine), (host, new HostProgram(process, assembly, firstArgument, IsSetUp: true).OwnCommand()?.CommandLine("C")));

        PrintResult? refused = WorkerCommand.Find(null, Folder, new HostProgram(process, assembly, firstArgument, IsSetUp: true), out WorkerCommand? command);
        Assert.Equal(commandLine is null, refused is not null);
        Assert.Equal(commandLine is null, command is null);
        Assert.NotNull(WorkerCommand.Find(null, Folder, new HostProgram(process, assembly, firstArgument, IsSetUp: false), out _));
    }

    /// <summary>A path with spaces and letters outside ASCII reaches Windows as it is.</summary>
    [Fact]
    public void A_worker_program_in_a_folder_with_spaces_and_accents_is_started()
    {
        string folder = Directory.CreateTempSubdirectory("PDFStream.NET señal 測試 -").FullName;
        try
        {
            foreach (string file in Directory.GetFiles(AppContext.BaseDirectory, "PDFStream.NET.TestWorker.*").Where(f => !f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Append(WorkerFixture.Path))
            {
                File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
            }

            File.Copy(Path.Combine(AppContext.BaseDirectory, "PDFStream.NET.dll"), Path.Combine(folder, "PDFStream.NET.dll"));
            string worker = Path.Combine(folder, $"PDFStream.NET.TestWorker.{Behaviour.DescribesItself}.exe");
            File.Copy(WorkerFixture.Path, worker);

            PrintResult result = Print(new PrintWorkerOptions { ExecutablePath = worker });

            Assert.True(result.Status == PrintStatus.UnknownError, $"{result.Status}: {result.Details}");
            Assert.Contains(Path.GetFileName(folder), result.Details);
        }
        finally
        {
            WorkerPrintTests.TryDelete(folder);
        }
    }

    private static PrintResult Print(PrintWorkerOptions worker) =>
        PdfPrinter.Print(FixtureFactory.CreatePdf(1), new PrintOptions { PrinterName = "Not installed", Worker = worker }, TestContext.Current.CancellationToken);
}
