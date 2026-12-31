using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;
using PDFStream.NET.TestWorker;
using PDFStream.NET.Tests.Diagnostics;
using PDFStream.NET.Tests.Fixtures;
using PDFStream.NET.Tests.Printing;
using PDFStream.NET.Workers;
using Xunit;
using DiagnosticListener = PDFStream.NET.Tests.Diagnostics.DiagnosticListener;

namespace PDFStream.NET.Tests.Workers;

/// <summary>
/// The print job that a worker leaves behind when it ends without a result: the worker names it only when it is certain,
/// and the program that prints removes it only when it is certainly that one. Each test ends or removes what it prints.
/// </summary>
public sealed class UnfinishedJobTests : IDisposable
{
    private const string Printer = TestPrinters.MicrosoftPrintToPdf;
    private const string Document = "Document";
    private const string Account = "account";

    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(60);
    private static readonly DateTime Start = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = Start.AddMinutes(1);

    private readonly List<string> _names = [];

    private readonly string _folder = Directory.CreateTempSubdirectory("PDFStream.NET-unfinished-").FullName;

    private static readonly HashSet<string> Accounts = new(StringComparer.OrdinalIgnoreCase) { Account };

    /// <summary>
    /// Waits until the jobs of the test are out of the queue. In a 32-bit process Windows writes the file a moment after the
    /// job ended, and a job whose folder is gone by then would stay in the queue with an error.
    /// </summary>
    public void Dispose()
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Soon && _names.Any(name => Queue(name).Any(job => !job.Status.HasFlag(QueuedJobStatus.Deleting))))
        {
            Thread.Sleep(100);
        }

        WorkerPrintTests.TryDelete(_folder);
    }

    // ---------------------------------------------------------------- the worker names its job

    [Fact]
    public void Exactly_one_new_job_of_the_account_with_the_name_is_named()
    {
        QueuedJob old = Job(1);
        QueuedJob own = Job(2);
        QueuedJob otherName = Job(3) with { Document = "document" };
        QueuedJob otherAccount = Job(4) with { Account = "somebody else" };
        QueuedJob nameless = Job(5) with { Document = null, Account = null };
        QueuedJob otherComputer = Job(7) with { Machine = @"\\another-server" };

        uint? Find(params QueuedJob[] after) => ClaimingPrintController.FindNew([old], after, Document, Accounts);

        Assert.Equal(2u, Find(old, own));
        Assert.Equal(2u, Find(own with { Account = "ACCOUNT" }));
        Assert.Equal(2u, Find(otherName, own, otherAccount, nameless, otherComputer));
        Assert.Null(Find(old));
        Assert.Null(Find());
        Assert.Null(Find(old, otherName, otherAccount, nameless, otherComputer));
        Assert.Null(Find(old, own, Job(6)));
    }

    /// <summary>The number is the one the job really has, and it is known before the first page is drawn.</summary>
    [Fact]
    public void A_real_job_is_named_before_its_first_page()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        var claims = new List<uint>();
        uint[] inQueue = [];
        (PrintResult result, string name) = PrintClaiming(claims.Add, null, PrintQueue.List, document => inQueue = [.. Queue(document).Select(job => job.Id)]);

        Assert.True(result.Succeeded, result.Details);
        Assert.Equal(inQueue, claims);
        Assert.Single(claims);
        Assert.NotNull(name);
    }

    /// <summary>A queue that cannot be listed, or only once, gives no number and does not disturb the job.</summary>
    [Theory]
    [InlineData("fails", 1)]
    [InlineData("fails the second time", 1)]
    [InlineData("throws", 0)]
    [InlineData("too long", 0)]
    public void A_job_prints_without_a_number_when_the_queue_cannot_be_listed(string how, int failures)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        var claims = new List<uint>();
        var events = new CallRecorder();
        int calls = 0;
        IReadOnlyList<QueuedJob>? List(string printer, out WindowsCallFailure failure)
        {
            Assert.Equal(Printer, printer);
            failure = default;
            calls++;
            if (how == "fails the second time" && calls == 1)
            {
                return PrintQueue.List(printer, out failure);
            }

            failure = how.StartsWith("fails", StringComparison.Ordinal) ? new WindowsCallFailure("EnumJobs", 5) : default;
            return how == "throws" ? throw new OutOfMemoryException("The test has no memory.") : null;
        }

        (PrintResult result, _) = PrintClaiming(claims.Add, new JobReport(1, events), List);

        Assert.True(result.Succeeded, result.Details);
        Assert.Equal(1, result.PagesPrinted);
        Assert.Empty(claims);
        Assert.Equal(Enumerable.Repeat(new WindowsCallFailure("EnumJobs", 5), failures), events.Calls);
    }

    [Fact]
    public void A_job_prints_when_its_number_cannot_be_told()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();

        (PrintResult result, _) = PrintClaiming(_ => throw new IOException("The channel is broken (test)."), null, PrintQueue.List);

        Assert.True(result.Succeeded, result.Details);
    }

    /// <summary>A job in the calling program keeps .NET's own controller; the other one derives from it, so the type is compared.</summary>
    [Fact]
    public void A_job_in_the_calling_program_has_the_controller_it_always_had() =>
        Assert.Equal(typeof(StandardPrintController), PrintJob.DefaultController().GetType());

    [Fact]
    public void A_queue_that_does_not_exist_says_which_function_failed()
    {
        Assert.Null(PrintQueue.List("Not installed " + Guid.NewGuid(), out WindowsCallFailure failure));
        Assert.Equal(("OpenPrinter", 1801), (failure.Call, failure.ErrorCode));
    }

    [Fact]
    public void A_queue_with_more_jobs_than_the_limit_is_not_listed()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var own = new OwnJob(_folder, NewName());
        own.Start();

        Assert.Null(PrintQueue.List(Printer, 0, out WindowsCallFailure failure));
        Assert.Equal(default, failure);
        Assert.NotEmpty(PrintQueue.List(Printer, PrintQueue.MostJobs, out failure)!);
        Assert.Equal(default, failure);
    }

    // ---------------------------------------------------------------- the checks before a job is removed

    [Fact]
    public void Only_a_job_that_looks_like_the_one_that_was_sent_is_of_the_worker()
    {
        bool IsOf(QueuedJob job) => UnfinishedJob.IsOfWorker(job, Document, Accounts, Start, End);

        Assert.True(IsOf(Job(1)));
        Assert.True(IsOf(Job(1) with { Submitted = Start - UnfinishedJob.ClockAllowance }));
        Assert.True(IsOf(Job(1) with { Submitted = End + UnfinishedJob.ClockAllowance }));
        Assert.False(IsOf(Job(1) with { Submitted = Start - UnfinishedJob.ClockAllowance - TimeSpan.FromMilliseconds(1) }));
        Assert.False(IsOf(Job(1) with { Submitted = End + UnfinishedJob.ClockAllowance + TimeSpan.FromMilliseconds(1) }));
        Assert.False(IsOf(Job(1) with { Submitted = DateTime.MinValue }));
        Assert.False(IsOf(Job(1) with { Document = "DOCUMENT" }));
        Assert.False(IsOf(Job(1) with { Document = null }));
        Assert.False(IsOf(Job(1) with { Account = "somebody else" }));
        Assert.False(IsOf(Job(1) with { Account = null }));
        Assert.True(IsOf(Job(1) with { Machine = Environment.MachineName.ToLowerInvariant() }));
        Assert.False(IsOf(Job(1) with { Machine = @"\\another-server" }));
        Assert.False(IsOf(Job(1) with { Machine = @"\\" }));
        Assert.False(IsOf(Job(1) with { Machine = null }));
    }

    /// <summary>The numbers are those of JOB_STATUS_*: 8 is spooling, 0x10 printing, 0x2000 retained.</summary>
    [Theory]
    [InlineData(0x8, true)]
    [InlineData(0x2018, true)]
    [InlineData(0x8 | 0x1 | 0x2 | 0x20 | 0x40 | 0x200 | 0x400 | 0x800, true)]
    [InlineData(0, false)]
    [InlineData(0x2010, false)]
    [InlineData(0x8 | 0x4, false)]
    [InlineData(0x8 | 0x80, false)]
    [InlineData(0x8 | 0x100, false)]
    [InlineData(0x8 | 0x1000, false)]
    public void Only_a_job_that_is_still_spooled_is_unfinished(uint status, bool unfinished)
    {
        QueuedJob job = Job(1) with { Status = (QueuedJobStatus)status };

        Assert.Equal(unfinished, UnfinishedJob.IsUnfinished(job));
        Assert.False(UnfinishedJob.IsUnfinished(job with { StatusText = "A text of the driver" }));
    }

    // ---------------------------------------------------------------- the removal

    /// <summary>
    /// A worker that is ended in the middle of a page. In a 32-bit one the job would stay; in a 64-bit one Windows removes
    /// it as well, and either of the two can be first.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_job_of_a_worker_that_was_ended_does_not_stay(bool timeUp)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        string name = NewName();
        using var reached = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        using var go = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-go");
        using var listener = new DiagnosticListener();
        using var watch = new WorkerWatch();
        var options = new PrintOptions
        {
            // Spaces around the name of a printer are allowed.
            PrinterName = $" {Printer} ",
            OutputFile = Path.Combine(_folder, name + ".pdf"),
            DocumentName = name,
            Worker = WorkerFixture.Options(Behaviour.PausesAfterTheFirstPage, timeout: timeUp ? TimeSpan.FromSeconds(15) : TimeSpan.FromMinutes(2)),
        };
        RegisteredWaitHandle waiting = ThreadPool.RegisterWaitForSingleObject(reached, (_, _) => EndUnless(timeUp, watch), null, Soon, executeOnlyOnce: true);

        PrintResult? result = null;
        IReadOnlyList<RecordedEvent> events = listener.Record(() => result = PdfPrinter.Print(FixtureFactory.CreatePdf(3), options, watch.Timing, TestContext.Current.CancellationToken));
        waiting.Unregister(null);

        Assert.True(reached.WaitOne(0), $"It never printed its first page: {result!.Details}");
        Assert.Equal(timeUp ? PrintStatus.TimedOut : PrintStatus.WorkerFailed, result!.Status);
        Assert.Contains("check the print queue", result.Message);
        string printJob = (string)Assert.Single(events, e => e.Id == 7)["printJob"]!;
        if (RuntimeInformation.ProcessArchitecture == Architecture.X86 && Environment.Is64BitOperatingSystem)
        {
            Assert.Equal("Removed", printJob);
        }

        Assert.Contains(printJob switch { "Removed" => "was removed from the print queue", "AlreadyEnded" => "print job", _ => "?" }, result.Details, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(events, e => e.Id == 5);
        AssertNotPrinting(name);
    }

    /// <summary>
    /// A hostile worker names a job that this process prints, which looks just like its own: only the end of the worker
    /// makes the difference. It shows that the tests below would notice a removal.
    /// </summary>
    [Theory]
    [InlineData("end", "Removed", "was removed")]
    [InlineData("answer", "None", "answered")]
    [InlineData("claim again", "Removed", "a second time")]
    public void A_job_is_only_removed_when_the_worker_gave_no_result(string then, string printJob, string details)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var own = new OwnJob(_folder, NewName());

        // It is printed once the worker is there, so its time fits.
        (PrintResult result, string outcome) = PrintClaimed(own, own.Name, then, sending: own.Start);

        Assert.Equal(printJob, outcome);
        Assert.Contains(details, result.Details);
        Assert.Equal(printJob == "Removed", own.IsBeingDeleted());
    }

    /// <summary>A job with another name, and one of the time before the worker, belong to somebody else.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_job_of_somebody_else_is_left_alone(bool otherName)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var own = new OwnJob(_folder, NewName());
        Action? sending = otherName ? own.Start : null;
        if (!otherName)
        {
            own.Start();
            Thread.Sleep(UnfinishedJob.ClockAllowance + TimeSpan.FromSeconds(1));
        }

        (PrintResult result, string outcome) = PrintClaimed(own, otherName ? "Another document" : own.Name, "end", sending);

        Assert.Equal((PrintStatus.WorkerFailed, "NotIdentified"), (result.Status, outcome));
        Assert.Contains("exit code 23", result.Details);
        Assert.Contains("which is not the job it was given", result.Details);
        Assert.False(own.IsBeingDeleted());
    }

    /// <summary>A function that fails while the job is removed is in the result and in an event.</summary>
    [Fact]
    public void A_removal_that_fails_is_reported()
    {
        using var listener = new DiagnosticListener();
        PrintResult? result = null;
        var options = new PrintOptions
        {
            PrinterName = "Not installed",
            Worker = WorkerFixture.Options(Behaviour.ClaimsAJob, timeout: TimeSpan.FromMinutes(2)),
        };

        IReadOnlyList<RecordedEvent> events = listener.Record(() => result = PdfPrinter.Print([1], options, new WorkerTiming { ExitGrace = TimeSpan.Zero }));

        Assert.Equal(PrintStatus.WorkerFailed, result!.Status);
        Assert.Contains("Print job 1 could not be removed from the print queue. OpenPrinter failed with Win32 error 1801", result.Details);
        Assert.Equal("NotRemoved", Assert.Single(events, e => e.Id == 7)["printJob"]);
        RecordedEvent failed = Assert.Single(events, e => e.Id == 5);
        Assert.Equal(("OpenPrinter", 1801), (failed["call"], failed["errorCode"]));
    }

    /// <summary>The second time the job is on its way out, and nothing is sent to Windows any more.</summary>
    [Fact]
    public void A_job_that_is_already_being_deleted_is_left_alone()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var own = new OwnJob(_folder, NewName());
        DateTime start = DateTime.UtcNow;
        own.Start();
        uint id = Assert.Single(Queue(own.Name)).Id;

        UnfinishedJob first = UnfinishedJob.Remove(Printer, own.Name, id, start, Soon);
        UnfinishedJob second = UnfinishedJob.Remove(Printer, own.Name, id, start, Soon);

        Assert.Equal(PrintJobEnd.Removed, first.Outcome);
        Assert.Equal(PrintJobEnd.AlreadyEnded, second.Outcome);
        Assert.Contains("so it was left alone", second.Details);
    }

    [Fact]
    public void A_number_that_no_job_has_and_a_printer_that_is_gone_are_said_so()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        UnfinishedJob nobody = UnfinishedJob.Remove(Printer, Document, null, Start, Soon);
        UnfinishedJob none = UnfinishedJob.Remove(Printer, Document, uint.MaxValue, Start, Soon);
        UnfinishedJob nowhere = UnfinishedJob.Remove("Not installed", Document, 1, Start, Soon);

        // The real removal can be done before anybody looks, however short the limit is. This one waits for the test.
        using var release = new ManualResetEvent(false);
        using var ended = new ManualResetEvent(false);
        UnfinishedJob late;
        try
        {
            late = UnfinishedJob.WaitFor(
                () =>
                {
                    release.WaitOne();
                    ended.Set();
                    return new UnfinishedJob(PrintJobEnd.Removed, "Too late (test).");
                },
                uint.MaxValue,
                TimeSpan.Zero);
        }
        finally
        {
            release.Set();
        }

        Assert.True(ended.WaitOne(Soon), "The work never ended.");
        Assert.Equal((PrintJobEnd.NotIdentified, null), (nobody.Outcome, nobody.Failure));
        Assert.Equal((PrintJobEnd.AlreadyEnded, null), (none.Outcome, none.Failure));
        Assert.Equal((PrintJobEnd.NotRemoved, new WindowsCallFailure("OpenPrinter", 1801)), (nowhere.Outcome, nowhere.Failure));
        Assert.Contains("OpenPrinter failed with Win32 error 1801", nowhere.Details);
        Assert.Equal(PrintJobEnd.NotRemoved, late.Outcome);
        Assert.Contains("did not answer", late.Details);
    }

    /// <summary>The sizes the C declarations on learn.microsoft.com have with the packing of the Windows SDK.</summary>
    [Fact]
    public void The_structures_have_the_size_Windows_expects()
    {
        bool is64Bit = Environment.Is64BitProcess;

        Assert.Equal(16, Marshal.SizeOf<PrintQueue.SystemTime>());
        Assert.Equal(is64Bit ? 96 : 64, Marshal.SizeOf<PrintQueue.JobInfo1>());
        Assert.Equal(is64Bit ? 56 : 28, (int)Marshal.OffsetOf<PrintQueue.JobInfo1>(nameof(PrintQueue.JobInfo1.Status)));
        Assert.Equal(is64Bit ? 76 : 48, (int)Marshal.OffsetOf<PrintQueue.JobInfo1>(nameof(PrintQueue.JobInfo1.Submitted)));
    }

    private static QueuedJob Job(uint id) => new(id, Account, Document, null, QueuedJobStatus.Spooling, Start.AddSeconds(5), @"\\" + Environment.MachineName);

    private string NewName()
    {
        _names.Add("PDFStream.NET-test-" + Guid.NewGuid().ToString("N"));
        return _names[^1];
    }

    private static IEnumerable<QueuedJob> Queue(string document) =>
        (PrintQueue.List(Printer, out WindowsCallFailure failure) ?? throw new InvalidOperationException($"{failure}")).Where(job => job.Document == document);

    private static void EndUnless(bool timeUp, WorkerWatch watch)
    {
        if (!timeUp)
        {
            WorkerFixture.Kill(watch.Process.Id);
        }
    }

    /// <summary>Waits until the job is gone or marked for deletion, which is all there is to see while splwow64.exe holds it.</summary>
    private static void AssertNotPrinting(string document)
    {
        var clock = Stopwatch.StartNew();
        QueuedJob[] left;
        while ((left = [.. Queue(document).Where(job => !job.Status.HasFlag(QueuedJobStatus.Deleting))]).Length > 0)
        {
            Assert.True(clock.Elapsed < Soon, $"The job is still in the queue: {left[0]}");
            Thread.Sleep(100);
        }
    }

    /// <summary>Prints a page to a file in this process, with the controller of a worker.</summary>
    private (PrintResult Result, string Name) PrintClaiming(Action<uint> claim, JobReport? report, PrintQueueLister list, Action<string>? inPage = null)
    {
        string name = NewName();
        PrintJobRunner runner = (doc, pages, settings, documentName, scale, token, _) =>
            PrintJob.Run(new FakePdfDocument(doc) { BeforeRender = _ => inPage?.Invoke(name) }, pages, settings, documentName, scale, token, new ClaimingPrintController(claim, report, list), report);
        var options = new PrintOptions { PrinterName = Printer, OutputFile = Path.Combine(_folder, name + ".pdf"), DocumentName = name };
        return (PdfPrinter.Print(FixtureFactory.CreatePdf(1), options, new PdfiumEngine(), SystemPrinterCatalog.Instance, runner, TestContext.Current.CancellationToken), name);
    }

    /// <summary>A job for a worker that names <paramref name="own"/> as its job.</summary>
    private static (PrintResult Result, string PrintJob) PrintClaimed(OwnJob own, string document, string then, Action? sending)
    {
        using var listener = new DiagnosticListener();
        PrintResult? result = null;
        var options = new PrintOptions
        {
            PrinterName = Printer,
            DocumentName = document,
            Password = own.Name,
            Pages = then,
            Worker = WorkerFixture.Options(Behaviour.ClaimsAJob, timeout: TimeSpan.FromMinutes(2)),
        };
        IReadOnlyList<RecordedEvent> events = listener.Record(() =>
            result = PdfPrinter.Print(FixtureFactory.CreatePdf(1), options, new WorkerTiming { Sending = sending, ExitGrace = TimeSpan.Zero }, TestContext.Current.CancellationToken));
        return (result!, (string)Assert.Single(events, e => e.Id == 7)["printJob"]!);
    }

    /// <summary>A job of this process that waits after its first page, and is finished when the test is over.</summary>
    private sealed class OwnJob(string folder, string name) : IDisposable
    {
        private readonly EventWaitHandle _reached = new(false, EventResetMode.ManualReset, null);
        private readonly EventWaitHandle _go = new(false, EventResetMode.ManualReset, null);
        private Thread? _printing;

        public string Name => name;

        public void Start()
        {
            PrintJobRunner runner = (doc, pages, settings, documentName, scale, token, report) =>
                PdfPrinter.RealJob(new FakePdfDocument(doc) { BeforeRender = Pause }, pages, settings, documentName, scale, token, report);
            var options = new PrintOptions { PrinterName = Printer, OutputFile = Path.Combine(folder, Name + ".pdf"), DocumentName = Name };
            _printing = new Thread(() => PdfPrinter.Print(FixtureFactory.CreatePdf(1), options, new PdfiumEngine(), SystemPrinterCatalog.Instance, runner)) { IsBackground = true };
            _printing.Start();
            Assert.True(_reached.WaitOne(Soon), "The job of the test never started.");
        }

        public bool IsBeingDeleted()
        {
            QueuedJob[] found = [.. Queue(Name)];
            return found.Length == 0 || found[0].Status.HasFlag(QueuedJobStatus.Deleting);
        }

        public void Dispose()
        {
            _go.Set();
            _printing?.Join(Soon);
            _reached.Dispose();
            _go.Dispose();
        }

        private void Pause(int page)
        {
            _reached.Set();
            _go.WaitOne(Soon);
        }
    }

    private sealed class CallRecorder : IJobEvents
    {
        public List<WindowsCallFailure> Calls { get; } = [];

        public bool WantsFailures => true;

        public bool WantsPages => false;

        public void PagePainted(long job, int pageIndex, PictureReason why, int bands, Size size, TimeSpan duration)
        {
        }

        public void FormPagePrepared(long job, int pageIndex, PagePreparation how, CopyRejection why)
        {
        }

        public void WindowsCallFailed(long job, WindowsCallFailure failure) => Calls.Add(failure);
    }
}
