// The tokens here cancel print jobs, not the test run.
#pragma warning disable xUnit1051

using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;
using PDFStream.NET.TestWorker;
using PDFStream.NET.Tests.Fixtures;
using PDFStream.NET.Tests.Localization;
using PDFStream.NET.Tests.Printing;
using Xunit;

namespace PDFStream.NET.Tests.Workers;

/// <summary>Jobs in a good worker process: they must end exactly as the same jobs in the calling process.</summary>
public sealed class WorkerPrintTests : IDisposable
{
    private const string Printer = TestPrinters.MicrosoftPrintToPdf;
    private const string Password = "open-sesame";

    private readonly string _folder = Directory.CreateTempSubdirectory("PDFStream.NET-worker-").FullName;

    public void Dispose() => TryDelete(_folder);

    /// <summary>Deletes a folder of test output; what the spooler still holds is left to the clean-up of the system.</summary>
    internal static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Harmless under the temporary folder.
        }
    }

    // ---------------------------------------------------------------- printing

    [Fact]
    public void A_worker_prints_the_same_pages_as_the_calling_process()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        byte[] pdf = FixtureFactory.CreatePdf(3, mixedSizes: true);
        string here = Path.Combine(_folder, "here.pdf");
        string there = Path.Combine(_folder, "there ñ.pdf");

        using var watch = new WorkerWatch();
        PrintResult inProcess = PdfPrinter.Print(pdf, new PrintOptions { PrinterName = Printer, OutputFile = here });
        PrintResult inWorker = PdfPrinter.Print(pdf, new PrintOptions { PrinterName = Printer, OutputFile = there, Worker = WorkerFixture.Options() }, watch.Timing);

        Assert.True(inWorker.Succeeded, inWorker.Details);
        AssertSame(inProcess, inWorker);
        watch.AssertGone();
        AssertSamePages(here, there);
    }

    /// <summary>The lowest memory limit is enough for an ordinary document.</summary>
    [Fact]
    public void A_worker_prints_with_the_lowest_memory_limit_and_a_time_limit()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        PrintResult result = PdfPrinter.Print(
            FixtureFactory.CreatePdf(3),
            new PrintOptions
            {
                PrinterName = Printer,
                OutputFile = Path.Combine(_folder, "limited.pdf"),
                Worker = WorkerFixture.Options(memoryLimit: PrintWorkerOptions.MinimumMemoryLimitBytes, timeout: TimeSpan.FromMinutes(2)),
            });

        Assert.True(result.Succeeded, result.Details);
        Assert.Equal(3, result.PagesPrinted);
    }

    /// <summary>
    /// The output file is meant from the current folder of the program that prints. The worker has another one: Windows'
    /// own, where an ordinary account may not write, so a path that is not sent whole would fail.
    /// </summary>
    [Fact]
    public void A_relative_output_file_is_taken_from_the_folder_of_the_caller()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        string relative = Path.GetRelativePath(Environment.CurrentDirectory, Path.Combine(_folder, "relative.pdf"));
        Assert.SkipWhen(Path.IsPathFullyQualified(relative), "The temporary folder is on another drive than the current folder.");

        PrintResult result = PdfPrinter.Print(FixtureFactory.CreatePdf(1), new PrintOptions { PrinterName = Printer, OutputFile = relative, Worker = WorkerFixture.Options() });

        Assert.True(result.Succeeded, result.Details);
        using IPdfDocument printed = Open(Path.Combine(_folder, "relative.pdf"));
        Assert.Equal(1, printed.PageCount);
    }

    /// <summary>
    /// The worker of a 32-bit test run is a 32-bit process, so that run really tests it. Its command line holds the marker
    /// and the channel only, and it starts in the folder of Windows.
    /// </summary>
    [Fact]
    public void The_worker_has_the_architecture_of_the_tests_and_a_command_line_without_secrets()
    {
        using var watch = new WorkerWatch();
        PrintResult result = UiCulture.Run("es-PA", () => PdfPrinter.Print(
            FixtureFactory.CreatePdf(1),
            new PrintOptions { PrinterName = "secret-printer", DocumentName = "secret-document", Password = "secret-password", OutputFile = @"C:\secret-file.pdf", Worker = WorkerFixture.Options(Behaviour.DescribesItself) },
            watch.Timing));

        string[] facts = result.Details!.Split('\n');
        Assert.Equal(RuntimeInformation.ProcessArchitecture.ToString(), facts[0]);
        Assert.Equal(watch.Process.Id.ToString(CultureInfo.InvariantCulture), facts[1]);
        Assert.Equal(Environment.SystemDirectory, facts[2], ignoreCase: true);
        Assert.DoesNotContain("secret", facts[3]);
        Assert.Matches("--pdfstream-net-print-worker PDFStream\\.NET-[0-9A-F]{32}$", facts[3]);
        Assert.Equal("es-PA", facts[4]);
        Assert.Equal(CultureInfo.CurrentCulture.Name, facts[5]);
        Assert.Equal(Environment.Version.Major, Version.Parse(facts[6].Split(' ')[^1]).Major);
    }

    // ---------------------------------------------------------------- the same results in both modes

    /// <summary>Every result a caller can cause, in both languages: only the place where it happens differs.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("es-PA")]
    public void Every_result_is_the_same_in_a_worker(string language)
    {
        byte[] pdf = FixtureFactory.CreatePdf(3);
        byte[] locked = FixtureFactory.CreatePdf(1, userPassword: Password);
        string missing = Path.Combine(_folder, "missing.pdf");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        PrintOptions Options(PrintWorkerOptions? worker, string? pages = null, string? password = null, int copies = 1, long maxBytes = 0, int maxPages = 0, string? output = null) =>
            new() { PrinterName = "Not installed ñ", Pages = pages, Password = password, Copies = copies, MaxPdfBytes = maxBytes, MaxPagesPerJob = maxPages, OutputFile = output, Worker = worker };

        (string Name, PrintStatus Status, Func<PrintWorkerOptions?, PrintResult> Print)[] scenarios =
        [
            ("file not found", PrintStatus.FileNotFound, worker => PdfPrinter.Print(missing, Options(worker))),
            ("null stream", PrintStatus.InvalidPdf, worker => PdfPrinter.Print((Stream)null!, Options(worker))),
            ("empty", PrintStatus.InvalidPdf, worker => PdfPrinter.Print(Array.Empty<byte>(), Options(worker))),
            ("invalid PDF", PrintStatus.InvalidPdf, worker => PdfPrinter.Print(new MemoryStream([1, 2, 3]), Options(worker))),
            ("password required", PrintStatus.PasswordRequired, worker => PdfPrinter.Print(locked, Options(worker))),
            ("password invalid", PrintStatus.PasswordInvalid, worker => PdfPrinter.Print(locked, Options(worker, password: "wrong ñ"))),
            ("password right", PrintStatus.PrinterNotFound, worker => PdfPrinter.Print(locked, Options(worker, password: Password))),
            ("printer not found", PrintStatus.PrinterNotFound, worker => PdfPrinter.Print(pdf, Options(worker))),
            ("invalid page range", PrintStatus.InvalidPageRange, worker => PdfPrinter.Print(pdf, Options(worker, pages: "3-1"))),
            ("page not found", PrintStatus.PageNotFound, worker => PdfPrinter.Print(pdf, Options(worker, pages: "9"))),
            ("invalid options", PrintStatus.InvalidOptions, worker => PdfPrinter.Print(pdf, Options(worker, copies: 0))),
            ("too large", PrintStatus.LimitExceeded, worker => PdfPrinter.Print(pdf, Options(worker, maxBytes: 10))),
            ("too many pages", PrintStatus.LimitExceeded, worker => PdfPrinter.Print(pdf, Options(worker, copies: 2, maxPages: 5))),
            ("cancelled before", PrintStatus.Cancelled, worker => PdfPrinter.Print(pdf, Options(worker), cancelled.Token)),
        ];

        Assert.All(scenarios, scenario =>
        {
            PrintResult here = UiCulture.Run(language, () => scenario.Print(null));
            PrintResult there = UiCulture.Run(language, () => scenario.Print(WorkerFixture.Options()));
            Assert.True(here.Status == scenario.Status, $"{scenario.Name}: {here.Status}");
            AssertSame(here, there);
        });
    }

    /// <summary>The results that need a printer: success, and an output file and a paper source that cannot be used.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("es-PA")]
    public void Results_with_a_real_printer_are_the_same_in_a_worker(string language)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        byte[] pdf = FixtureFactory.CreatePdf(3);
        int number = 0;
        Func<PrintWorkerOptions?, PrintResult>[] scenarios =
        [
            worker => PdfPrinter.Print(pdf, new PrintOptions { PrinterName = Printer, OutputFile = Path.Combine(_folder, $"ok{number++}.pdf"), Pages = "2-3", MaxPagesPerJob = 2, Worker = worker }),
            worker => PdfPrinter.Print(pdf, new PrintOptions { PrinterName = Printer, OutputFile = @"no such folder\file.pdf", Worker = worker }),
            worker => PdfPrinter.Print(pdf, new PrintOptions { PrinterName = Printer, OutputFile = _folder, Worker = worker }),
            worker => PdfPrinter.Print(pdf, new PrintOptions { PrinterName = Printer, PaperSource = "Bandeja ñ", OutputFile = Path.Combine(_folder, "tray.pdf"), Worker = worker }),
        ];

        Assert.All(scenarios, print => AssertSame(UiCulture.Run(language, () => print(null)), UiCulture.Run(language, () => print(WorkerFixture.Options()))));
    }

    /// <summary>A job cancelled between two pages ends by itself in a worker too, and says how many pages it printed.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("es-PA")]
    public void Cancelling_between_two_pages_reports_the_printed_pages_in_both_modes(string language)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        PrintResult Run(bool inWorker)
        {
            string name = "PDFStream.NET-test-" + Guid.NewGuid().ToString("N");
            using var reached = new EventWaitHandle(false, EventResetMode.ManualReset, name);
            using var go = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-go");
            using var cancellation = new CancellationTokenSource();
            RegisteredWaitHandle waiting = ThreadPool.RegisterWaitForSingleObject(reached, (_, _) => cancellation.Cancel(), null, TimeSpan.FromMinutes(1), executeOnlyOnce: true);
            var options = new PrintOptions
            {
                PrinterName = Printer,
                OutputFile = Path.Combine(_folder, name + ".pdf"),
                DocumentName = name,
                Worker = inWorker ? WorkerFixture.Options(Behaviour.PausesAfterTheFirstPage) : null,
            };
            byte[] pdf = FixtureFactory.CreatePdf(3);
            PrintResult result = inWorker
                ? PdfPrinter.Print(pdf, options, cancellation.Token)
                : PdfPrinter.Print(pdf, options, new PdfiumEngine(), SystemPrinterCatalog.Instance, PausingJob.Runner, cancellation.Token);
            waiting.Unregister(null);
            return result;
        }

        PrintResult here = UiCulture.Run(language, () => Run(inWorker: false));
        PrintResult there = UiCulture.Run(language, () => Run(inWorker: true));

        Assert.Equal((PrintStatus.Cancelled, 1), (here.Status, here.PagesPrinted));
        AssertSame(here, there);
    }

    // ---------------------------------------------------------------- the calling thread and the calling program

    /// <summary>
    /// The thread of a window or of an old web page runs one thing at a time. Nothing the call waits for may be left for
    /// that thread to do: its context here never runs anything.
    /// </summary>
    [Theory]
    [InlineData(null, PrintStatus.PrinterNotFound)]
    [InlineData(nameof(Behaviour.Hangs), PrintStatus.Cancelled)]
    public void A_call_on_a_thread_with_a_synchronisation_context_returns(string? behaviour, PrintStatus status)
    {
        var context = new StuckContext();
        PrintResult? result = null;
        using var cancellation = new CancellationTokenSource();
        Behaviour? part = behaviour is null ? null : Enum.Parse<Behaviour>(behaviour);
        var timing = new PDFStream.NET.Workers.WorkerTiming { CancelGrace = TimeSpan.FromMilliseconds(200), Sending = part is null ? null : cancellation.Cancel };
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(context);
            result = PdfPrinter.Print(FixtureFactory.CreatePdf(1), new PrintOptions { PrinterName = "Not installed", Worker = WorkerFixture.Options(part) }, timing, cancellation.Token);
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "The call did not return.");
        Assert.Equal(status, result!.Status);
        Assert.Equal(0, context.Posts);
    }

    /// <summary>A program that calls TryRun prints through itself, started by its .exe and by the dotnet command.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_program_that_is_set_up_prints_through_itself(bool byDotnet)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        string pdf = Path.Combine(_folder, "in ñ.pdf");
        File.WriteAllBytes(pdf, FixtureFactory.CreatePdf(2));

        string[] lines = RunProgram(byDotnet, "print", pdf, Path.Combine(_folder, "out.pdf"));

        Assert.Equal(["Ok", "2"], lines.Take(2));
        using IPdfDocument printed = Open(Path.Combine(_folder, "out.pdf"));
        Assert.Equal(2, printed.PageCount);
    }

    /// <summary>
    /// A service prints for months, so nothing may add up. One handle left behind by each job would show as 30 more.
    /// </summary>
    [Fact]
    public void Many_jobs_leave_no_handles_behind()
    {
        string pdf = Path.Combine(_folder, "in.pdf");
        File.WriteAllBytes(pdf, FixtureFactory.CreatePdf(1));

        string[] lines = RunProgram(false, "handles", pdf, "40");

        Assert.Equal(2, lines.Length);
        int before = int.Parse(lines[0], CultureInfo.InvariantCulture);
        int after = int.Parse(lines[1], CultureInfo.InvariantCulture);
        Assert.True(after - before < 15, $"{before} handles after 10 jobs, {after} after 40.");
    }

    /// <summary>A program that crashes or is ended cannot end its worker any more. Windows does, with the job object.</summary>
    [Fact]
    public void A_worker_ends_with_the_program_that_started_it()
    {
        var start = new ProcessStartInfo(WorkerFixture.Path) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("hang");
        start.ArgumentList.Add(WorkerFixture.PathOf(Behaviour.Hangs));
        using Process parent = Process.Start(start)!;
        try
        {
            using Process worker = Process.GetProcessById(int.Parse(parent.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture));
            _ = worker.SafeHandle;
            Assert.False(worker.HasExited);

            parent.Kill();

            Assert.True(worker.WaitForExit(TimeSpan.FromSeconds(30)), "The worker outlived its parent.");
        }
        finally
        {
            parent.Kill();
        }
    }

    private static string[] RunProgram(bool byDotnet, params string[] args)
    {
        // The dotnet command that belongs to the runtime of the tests, so it is of the same architecture.
        string dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
        var start = new ProcessStartInfo(byDotnet ? dotnet : WorkerFixture.Path) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        if (byDotnet)
        {
            start.ArgumentList.Add(Path.ChangeExtension(WorkerFixture.Path, ".dll"));
        }

        Array.ForEach(args, start.ArgumentList.Add);
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill();
            Assert.Fail("The program did not end.");
        }

        return output.Result.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    private static void AssertSame(PrintResult here, PrintResult there) =>
        Assert.Equal((here.Status, here.PagesPrinted, here.Message), (there.Status, there.PagesPrinted, there.Message));

    /// <summary>Compares the pages of two printed files as pictures; the files themselves hold the time of day.</summary>
    private static void AssertSamePages(string first, string second)
    {
        using IPdfDocument one = Open(first);
        using IPdfDocument two = Open(second);
        Assert.Equal(one.PageCount, two.PageCount);
        for (int page = 0; page < one.PageCount; page++)
        {
            using Bitmap expected = one.RenderToBitmap(page, 40, 0);
            using Bitmap actual = two.RenderToBitmap(page, 40, 0);
            Assert.Equal(expected.Size, actual.Size);
            int ink = 0;
            for (int y = 0; y < expected.Height; y++)
            {
                for (int x = 0; x < expected.Width; x++)
                {
                    Color colour = expected.GetPixel(x, y);
                    Assert.Equal(colour, actual.GetPixel(x, y));
                    ink += colour.GetBrightness() < 0.9f ? 1 : 0;
                }
            }

            Assert.True(ink > 50, $"Page {page + 1} is blank.");
        }
    }

    /// <summary>The driver finishes the file a moment after the print call returned.</summary>
    private static IPdfDocument Open(string path)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (new PdfiumEngine().TryLoad(File.ReadAllBytes(path), null, out IPdfDocument? document) == PdfLoadStatus.Ok)
                {
                    return document!;
                }
            }
            catch (IOException) when (clock.Elapsed < TimeSpan.FromSeconds(120))
            {
                // Still being written.
            }

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(120), $"{path} was never finished.");
            Thread.Sleep(100);
        }
    }

    /// <summary>A context whose thread is busy for ever, because the call under test occupies it.</summary>
    private sealed class StuckContext : SynchronizationContext
    {
        private int _posts;

        public int Posts => _posts;

        public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref _posts);

        public override void Send(SendOrPostCallback d, object? state) => Interlocked.Increment(ref _posts);
    }
}
