// The tokens here cancel print jobs, not the test run.
#pragma warning disable xUnit1051

using System.Diagnostics;
using System.IO.Pipes;
using PDFStream.NET.TestWorker;
using PDFStream.NET.Tests.Fixtures;
using PDFStream.NET.Tests.Printing;
using PDFStream.NET.Workers;
using Xunit;

namespace PDFStream.NET.Tests.Workers;

/// <summary>
/// Workers that are broken, hostile, or too slow. Whatever they do, the call returns the right status, soon, and without
/// leaving the process behind.
/// </summary>
public sealed class WorkerFailureTests
{
    /// <summary>
    /// How long a call may take whose worker fails at once. It is generous for a busy build server, and still far below the
    /// time limit the jobs have, so waiting for that instead of noticing the failure would show.
    /// </summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(45);

    private static readonly TimeSpan LongTimeout = TimeSpan.FromMinutes(2);

    private const string CheckTheQueue = "check the print queue";

    private static readonly byte[] Pdf = FixtureFactory.CreatePdf(1);

    [Theory]
    [InlineData(nameof(Behaviour.SendsGarbageFirst), "not allowed")]
    [InlineData(nameof(Behaviour.ClaimsAHugeHello), "at most")]
    [InlineData(nameof(Behaviour.EndsBeforeHello), "exit code 23")]
    public void A_worker_that_fails_before_it_gets_the_job_is_WorkerUnavailable(string behaviour, string details)
    {
        PrintResult result = Print(behaviour, out _);

        Assert.Equal((PrintStatus.WorkerUnavailable, 0), (result.Status, result.PagesPrinted));
        Assert.Equal(Messages.WorkerUnavailable(), result.Message);
        Assert.Contains(details, result.Details);
    }

    [Theory]
    [InlineData(nameof(Behaviour.NeverConnects))]
    [InlineData(nameof(Behaviour.ConnectsAndStaysSilent))]
    public void A_worker_that_does_not_answer_is_ended_after_the_start_limit(string behaviour)
    {
        PrintResult result = Print(behaviour, out _, new WorkerTiming { StartLimit = TimeSpan.FromSeconds(1.5) });

        Assert.Equal(PrintStatus.WorkerUnavailable, result.Status);
        Assert.Contains("1.5 seconds", result.Details);
    }

    [Fact]
    public void A_worker_with_another_version_of_the_protocol_has_its_own_message()
    {
        PrintResult result = Print(nameof(Behaviour.HasAnotherVersion), out _);

        Assert.Equal((PrintStatus.WorkerUnavailable, Messages.WorkerVersionMismatch()), (result.Status, result.Message));
        Assert.Contains("999", result.Details);
    }

    /// <summary>A result a job cannot have is no result, and ending without one is none either.</summary>
    [Theory]
    [InlineData(nameof(Behaviour.SendsGarbage), "not allowed")]
    [InlineData(nameof(Behaviour.ClaimsAHugeReply), "at most")]
    [InlineData(nameof(Behaviour.CutsTheReplyShort), "claims")]
    [InlineData(nameof(Behaviour.LeavesBytesOver), "left over")]
    [InlineData(nameof(Behaviour.HasAnUndefinedStatus), "12345")]
    [InlineData(nameof(Behaviour.SaysWorkerUnavailable), "not a status")]
    [InlineData(nameof(Behaviour.SaysWorkerFailed), "not a status")]
    [InlineData(nameof(Behaviour.SaysTimedOut), "not a status")]
    [InlineData(nameof(Behaviour.HasNegativePages), "-1")]
    [InlineData(nameof(Behaviour.HasTooManyPages), "limit of 3")]
    [InlineData(nameof(Behaviour.HasPagesAfterAFailure), "cannot have printed 1")]
    [InlineData(nameof(Behaviour.HasNoPagesAfterASuccess), "cannot have printed 0")]
    [InlineData(nameof(Behaviour.ExitsWithACode), "exit code 23")]
    [InlineData(nameof(Behaviour.Crashes), "0xC0000005")]
    [InlineData(nameof(Behaviour.CrashesInNativeCode), "0xC0000005")]
    public void A_worker_that_fails_with_the_job_is_WorkerFailed(string behaviour, string details)
    {
        PrintResult result = Print(behaviour, out _);

        Assert.Equal((PrintStatus.WorkerFailed, 0), (result.Status, result.PagesPrinted));
        Assert.Contains(CheckTheQueue, result.Message);
        Assert.Contains(details, result.Details);
    }

    [Fact]
    public void A_message_that_is_too_long_is_cut()
    {
        PrintResult result = Print(nameof(Behaviour.SendsLongTexts), out _);

        Assert.Equal(PrintStatus.UnknownError, result.Status);
        Assert.Equal(new string('m', WorkerReply.LongestMessage), result.Message);
        Assert.Equal("details", result.Details);
    }

    [Fact]
    public void Control_characters_are_taken_out_and_only_the_details_keep_their_lines()
    {
        PrintResult result = Print(nameof(Behaviour.SendsControlCharacters), out _);

        Assert.Equal("onetwo[2Jthree", result.Message);
        Assert.Equal("a\r\n\tb[31mc", result.Details);
    }

    /// <summary>
    /// The limit holds for .NET and for native memory, and the program that prints does not feel it. Which of the two
    /// statuses comes out depends on what fails first in the worker.
    /// </summary>
    [Theory]
    [InlineData(nameof(Behaviour.TakesManagedMemory))]
    [InlineData(nameof(Behaviour.TakesNativeMemory))]
    public void A_worker_that_takes_all_the_memory_it_may_have_ends_in_a_failure(string behaviour)
    {
        PrintResult result = Print(behaviour, out _, memoryLimit: PrintWorkerOptions.MinimumMemoryLimitBytes);

        Assert.Contains(result.Status, new[] { PrintStatus.WorkerFailed, PrintStatus.UnknownError });
        Assert.Equal(0, result.PagesPrinted);
        Assert.NotNull(result.Details);
    }

    [Fact]
    public void A_job_that_runs_past_its_time_limit_is_TimedOut()
    {
        PrintResult result = Print(nameof(Behaviour.Hangs), out TimeSpan took, timeout: TimeSpan.FromSeconds(1));

        Assert.Equal((PrintStatus.TimedOut, 0), (result.Status, result.PagesPrinted));
        Assert.Contains(CheckTheQueue, result.Message);
        Assert.True(took >= TimeSpan.FromSeconds(1), $"{took}");
    }

    [Fact]
    public void A_worker_that_ignores_the_cancellation_is_ended_after_the_grace_period()
    {
        using var cancellation = new CancellationTokenSource();
        var timing = new WorkerTiming { CancelGrace = TimeSpan.FromSeconds(1), Sending = cancellation.Cancel };
        PrintResult result = Print(nameof(Behaviour.Hangs), out TimeSpan took, timing, cancellationToken: cancellation.Token);

        Assert.Equal((PrintStatus.Cancelled, 0), (result.Status, result.PagesPrinted));
        Assert.Equal(Messages.CancelledWorkerEnded(), result.Message);
        Assert.True(took >= TimeSpan.FromSeconds(1), $"{took}");
    }

    /// <summary>The time limit of the job still counts while a cancelled job finishes its page.</summary>
    [Fact]
    public void The_time_limit_ends_a_cancelled_job_before_the_grace_period_does()
    {
        using var cancellation = new CancellationTokenSource();
        PrintResult result = Print(
            nameof(Behaviour.Hangs),
            out _,
            new WorkerTiming { CancelGrace = LongTimeout, Sending = cancellation.Cancel },
            timeout: TimeSpan.FromSeconds(1),
            cancellationToken: cancellation.Token);

        Assert.Equal((PrintStatus.Cancelled, Messages.CancelledWorkerEnded()), (result.Status, result.Message));
    }

    /// <summary>Nothing was sent yet, so nothing can have been printed, and the message says no more than that.</summary>
    [Fact]
    public void Cancelling_while_the_worker_starts_ends_it_at_once()
    {
        using var cancellation = new CancellationTokenSource();
        PrintResult result = Print(
            nameof(Behaviour.NeverConnects),
            out _,
            new WorkerTiming { StartLimit = LongTimeout, Created = (_, _) => cancellation.CancelAfter(300) },
            cancellationToken: cancellation.Token);

        Assert.Equal((PrintStatus.Cancelled, Messages.Cancelled()), (result.Status, result.Message));
    }

    /// <summary>Another program of the account that reads the name of the channel does not get the job.</summary>
    [Fact]
    public void A_process_that_is_not_the_worker_is_refused()
    {
        NamedPipeClientStream? intruder = null;
        PrintResult result = Print(null, out _, new WorkerTiming
        {
            Created = (_, channel) =>
            {
                intruder = new NamedPipeClientStream(".", channel, PipeDirection.InOut, PipeOptions.Asynchronous);
                intruder.Connect(5000);
            },
        });
        intruder?.Dispose();

        Assert.Equal(PrintStatus.WorkerUnavailable, result.Status);
        Assert.Contains($"Process {Environment.ProcessId} connected", result.Details);
    }

    /// <summary>
    /// A process that is gone cannot be put into a job object, which stands for every reason that can fail. It must not
    /// run without its limits.
    /// </summary>
    [Fact]
    public void A_worker_that_cannot_be_put_into_its_job_object_is_WorkerUnavailable()
    {
        PrintResult result = Print(null, out _, new WorkerTiming { Created = (id, _) => WorkerFixture.Kill(id) });

        Assert.Equal(PrintStatus.WorkerUnavailable, result.Status);
        Assert.Contains("AssignProcessToJobObject", result.Details);
    }

    /// <summary>The program on that path is no program at all.</summary>
    [Fact]
    public void A_file_Windows_cannot_start_is_WorkerUnavailable()
    {
        string path = Path.Combine(Path.GetTempPath(), $"PDFStream.NET-{Guid.NewGuid():N}.exe");
        File.WriteAllText(path, "This is no program.");
        try
        {
            PrintResult result = PdfPrinter.Print(Pdf, new PrintOptions { PrinterName = "Not installed", Worker = new PrintWorkerOptions { ExecutablePath = path } });

            Assert.Equal((PrintStatus.WorkerUnavailable, Messages.WorkerUnavailable()), (result.Status, result.Message));
            Assert.Contains("CreateProcess", result.Details);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Two jobs have two processes: one that is ended from outside does not touch the other. The ended one is not printing,
    /// because Windows keeps the unfinished job of a process that ended in the queue, and a test must not leave one there.
    /// </summary>
    [Fact]
    public async Task Ending_one_of_two_workers_leaves_the_other_alone()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        string folder = Directory.CreateTempSubdirectory("PDFStream.NET-two-").FullName;
        try
        {
            using var hanging = new WorkerWatch();
            using var sent = new ManualResetEventSlim();
            Task<PrintResult> first = Task.Run(() => PdfPrinter.Print(
                Pdf,
                new PrintOptions { PrinterName = "Not installed", Worker = WorkerFixture.Options(Behaviour.Hangs) },
                hanging.Timing with { Sending = sent.Set }));
            using var second = new PausedJob(folder);
            Assert.True(sent.Wait(Soon), "The first worker never got its job.");
            second.WaitForPause();

            var clock = Stopwatch.StartNew();
            WorkerFixture.Kill(hanging.Process.Id);
            PrintResult ended = await first;
            Assert.True(clock.Elapsed < Soon, $"It took {clock.Elapsed}.");
            Assert.Equal((PrintStatus.WorkerFailed, 0), (ended.Status, ended.PagesPrinted));
            Assert.False(second.Result.IsCompleted);

            second.GoOn();
            PrintResult finished = await second.Result;
            Assert.True(finished.Succeeded, finished.Details);
            Assert.Equal(3, finished.PagesPrinted);
            hanging.AssertGone();
            second.Watch.AssertGone();
        }
        finally
        {
            WorkerPrintTests.TryDelete(folder);
        }
    }

    private static PrintResult Print(
        string? behaviour,
        out TimeSpan took,
        WorkerTiming? timing = null,
        long memoryLimit = 0,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        using var watch = new WorkerWatch(timing);
        Behaviour? part = behaviour is null ? null : Enum.Parse<Behaviour>(behaviour);
        var options = new PrintOptions
        {
            PrinterName = "Not installed",
            MaxPagesPerJob = 3,
            Worker = WorkerFixture.Options(part, memoryLimit, timeout ?? LongTimeout),
        };

        var clock = Stopwatch.StartNew();
        PrintResult result = PdfPrinter.Print(Pdf, options, watch.Timing, cancellationToken);
        took = clock.Elapsed;

        watch.AssertGone();
        Assert.True(took < Soon, $"It took {took}: {result.Status}, {result.Details}");
        return result;
    }

    /// <summary>A real job in a worker that stops after its first page until it is told to go on.</summary>
    private sealed class PausedJob : IDisposable
    {
        private readonly string _name = "PDFStream.NET-test-" + Guid.NewGuid().ToString("N");
        private readonly EventWaitHandle _reached;
        private readonly EventWaitHandle _go;

        public PausedJob(string folder)
        {
            _reached = new EventWaitHandle(false, EventResetMode.ManualReset, _name);
            _go = new EventWaitHandle(false, EventResetMode.ManualReset, _name + "-go");
            Result = Task.Run(() => PdfPrinter.Print(
                FixtureFactory.CreatePdf(3),
                new PrintOptions
                {
                    PrinterName = TestPrinters.MicrosoftPrintToPdf,
                    OutputFile = Path.Combine(folder, _name + ".pdf"),
                    DocumentName = _name,
                    Worker = WorkerFixture.Options(Behaviour.PausesAfterTheFirstPage),
                },
                Watch.Timing));
        }

        public WorkerWatch Watch { get; } = new();

        public Task<PrintResult> Result { get; }

        public void WaitForPause() => Assert.True(_reached.WaitOne(Soon), Result.IsCompleted ? Result.Result.Details : "It never printed its first page.");

        public void GoOn() => _go.Set();

        public void Dispose()
        {
            _go.Set();
            _reached.Dispose();
            _go.Dispose();
            Watch.Dispose();
        }
    }
}
