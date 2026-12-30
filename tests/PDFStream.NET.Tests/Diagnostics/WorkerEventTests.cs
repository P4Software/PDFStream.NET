// The tokens here cancel print jobs, not the test run.
#pragma warning disable xUnit1051

using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;
using PDFStream.NET.Tests.Fixtures;
using PDFStream.NET.Tests.Printing;
using PDFStream.NET.Tests.Workers;
using PDFStream.NET.TestWorker;
using PDFStream.NET.Workers;
using Xunit;

namespace PDFStream.NET.Tests.Diagnostics;

/// <summary>
/// The events of a job in a worker process. They are raised in the program that prints, on the thread that made the call,
/// and are those of the same job without a worker, with one more about the process.
/// </summary>
public sealed class WorkerEventTests
{
    private const string Printer = TestPrinters.MicrosoftPrintToPdf;

    /// <summary>One job of every sort: the scenario, and the values of its events that show that it was really played.</summary>
    public static TheoryData<string, string, string> Jobs => new()
    {
        { EventScenario.Plain, "plain", "3 3 3" },
        { EventScenario.Plain, "copies", "3 3 3 3 3 3" },
        { EventScenario.Plain, "form", "4 3 3" },
        { EventScenario.Plain, "shared", "4 3 4 3" },
        { EventScenario.Plain, "far larger", "3" },
        { EventScenario.Plain, "locked", "6" },
        { EventScenario.Plain, "not a PDF", "6" },
        { EventScenario.Plain, "no such printer", "6" },
        { EventScenario.Refused, "plain", "3 3 3" },
        { EventScenario.NoMemory, "mask", "3" },
        { EventScenario.SmallBudget, "form", "4 3 3" },
        { EventScenario.PageFails, "plain", "3 6" },
        { EventScenario.QueueFails, "plain", "5 3 3 3" },
        { EventScenario.Cancelled, "plain", "3" },
    };

    /// <summary>The same events, in the same order, with the same values except for the times, which only a clock knows.</summary>
    [Theory]
    [MemberData(nameof(Jobs))]
    public void A_job_in_a_worker_gives_the_events_it_gives_without_one(string scenario, string input, string expected)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var listener = new DiagnosticListener();
        byte[] pdf = input switch
        {
            "form" => FormFixtureFactory.Create(),
            "shared" => SharedResourceFixtureFactory.Create(2, images: 1, withFields: true, SharedResources.Inherited, sharedContentArray: true),
            "far larger" => PlacementFixtureFactory.Create(14400, 14400),
            "mask" => PlacementFixtureFactory.Create(595, 842, PlacedContent.ImageMask),
            "locked" => FixtureFactory.CreatePdf(1, userPassword: "secret"),
            "not a PDF" => [1, 2, 3],
            _ => FixtureFactory.CreatePdf(3),
        };
        PrintOptions Options(PrintWorkerOptions? worker) => new()
        {
            PrinterName = input == "no such printer" ? "Not installed" : Printer,
            DocumentName = scenario,
            Copies = input is "copies" or "form" ? 2 : 1,
            Scale = input == "far larger" ? ScaleMode.ActualSize : ScaleMode.FitToPage,
            Worker = worker,
        };

        PrintResult? here = null;
        PrintResult? there = null;
        IReadOnlyList<RecordedEvent> without = listener.Record(() => here = PdfPrinter.Print(pdf, Options(null), new PdfiumEngine(), SystemPrinterCatalog.Instance, EventScenario.Runner));
        IReadOnlyList<RecordedEvent> with = listener.Record(() => there = PdfPrinter.Print(pdf, Options(WorkerFixture.Options(Behaviour.PlaysAScenario))));

        Assert.Equal((here!.Status, here.PagesPrinted, here.Message), (there!.Status, there.PagesPrinted, there.Message));
        Assert.Equal(expected, string.Join(' ', without.Where(e => e.Id is not (1 or 2)).Select(e => e.Id)));
        Assert.Equal(without.Select(Describe), with.Where(e => e.Id != 7).Select(Describe));

        // One number for the whole job, and the process is the last thing before the stop.
        Assert.Single(with.Select(e => e["job"]).Distinct());
        Assert.Equal([1, 7, 2], new[] { with[0].Id, with[^2].Id, with[^1].Id });
        AssertWorker(with[^2], WorkerOutcome.Answered, 0);
        Assert.All(with.Where(e => e.Id == 3), e => Assert.InRange((double)e["durationMs"]!, 0.0001, (double)with[^1]["durationMs"]!));
    }

    /// <summary>A job cancelled from the calling program, over the channel, between two pages.</summary>
    [Fact]
    public void A_job_that_is_cancelled_from_outside_gives_the_same_events_too()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var listener = new DiagnosticListener();
        string folder = Directory.CreateTempSubdirectory("PDFStream.NET-events-").FullName;
        IReadOnlyList<RecordedEvent> Run(bool inWorker)
        {
            string name = "PDFStream.NET-test-" + Guid.NewGuid().ToString("N");
            using var reached = new EventWaitHandle(false, EventResetMode.ManualReset, name);
            using var go = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-go");
            using var cancellation = new CancellationTokenSource();
            RegisteredWaitHandle waiting = ThreadPool.RegisterWaitForSingleObject(reached, (_, _) => cancellation.Cancel(), null, TimeSpan.FromMinutes(1), executeOnlyOnce: true);
            var options = new PrintOptions
            {
                PrinterName = Printer,
                OutputFile = Path.Combine(folder, name + ".pdf"),
                DocumentName = name,
                Worker = inWorker ? WorkerFixture.Options(Behaviour.PausesAfterTheFirstPage) : null,
            };
            byte[] pdf = FixtureFactory.CreatePdf(3);
            IReadOnlyList<RecordedEvent> events = listener.Record(() => _ = inWorker
                ? PdfPrinter.Print(pdf, options, cancellation.Token)
                : PdfPrinter.Print(pdf, options, new PdfiumEngine(), SystemPrinterCatalog.Instance, PausingJob.Runner, cancellation.Token));
            waiting.Unregister(null);
            return events;
        }

        try
        {
            IReadOnlyList<RecordedEvent> without = Run(inWorker: false);
            IReadOnlyList<RecordedEvent> with = Run(inWorker: true);

            Assert.Equal([1, 3, 2], without.Select(e => e.Id));
            Assert.Equal(("Cancelled", 1), (without[^1]["status"], without[^1]["pagesPrinted"]));
            Assert.Equal(without.Select(Describe), with.Where(e => e.Id != 7).Select(Describe));
        }
        finally
        {
            WorkerPrintTests.TryDelete(folder);
        }
    }

    /// <summary>
    /// What happened before a worker crashed or was ended is reported all the same, then the failure, the process and the
    /// stop. How many pages were put on sheets is not known then.
    /// </summary>
    [Theory]
    [InlineData(EventScenario.Crashes, "WorkerFailed", WorkerOutcome.Failed)]
    [InlineData(EventScenario.Hangs, "TimedOut", WorkerOutcome.TimedOut)]
    [InlineData(EventScenario.Hangs, "Cancelled", WorkerOutcome.EndedAfterCancel)]
    internal void The_events_before_the_end_of_a_worker_arrive(string scenario, string status, WorkerOutcome outcome)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var cancellation = new CancellationTokenSource();
        using var listener = new DiagnosticListener();

        // The event of the first page leaves the worker three seconds to start the page that hangs.
        using var canceller = new ActionListener(e =>
        {
            if (status == "Cancelled" && e.EventId == 3)
            {
                cancellation.CancelAfter(TimeSpan.FromSeconds(3));
            }
        });
        var options = new PrintOptions
        {
            PrinterName = Printer,
            DocumentName = scenario,
            Worker = WorkerFixture.Options(Behaviour.PlaysAScenario, timeout: status == "TimedOut" ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(2)),
        };

        IReadOnlyList<RecordedEvent> events = listener.Record(() =>
            PdfPrinter.Print(FixtureFactory.CreatePdf(3), options, new WorkerTiming { CancelGrace = TimeSpan.FromSeconds(1) }, cancellation.Token));

        Assert.Equal(status == "Cancelled" ? [1, 3, 7, 2] : [1, 3, 6, 7, 2], events.Select(e => e.Id));
        Assert.Equal((1, "DrawingCommands"), (events[1]["page"], events[1]["method"]));
        AssertWorker(events[^2], outcome, scenario == EventScenario.Crashes ? 0xC0000005 : 1);
        Assert.Equal((status, 0, -1, -1, -1, "None"), (events[^1]["status"], events[^1]["pagesPrinted"], events[^1]["pageCount"], events[^1]["pagesAsCommands"], events[^1]["pagesAsPictures"], events[^1]["copiesMadeBy"]));
    }

    /// <summary>A worker that never gets the job says how far it came, and the job has printed nothing for certain.</summary>
    [Fact]
    public void A_worker_that_never_gets_the_job_is_reported_as_well()
    {
        using var listener = new DiagnosticListener();
        using var cancellation = new CancellationTokenSource();
        IReadOnlyList<RecordedEvent> Print(Behaviour behaviour, WorkerTiming timing) =>
            listener.Record(() => PdfPrinter.Print([1], new PrintOptions { PrinterName = "Not installed", Worker = WorkerFixture.Options(behaviour) }, timing, cancellation.Token));

        IReadOnlyList<RecordedEvent> ended = Print(Behaviour.EndsBeforeHello, WorkerTiming.Default);
        IReadOnlyList<RecordedEvent> silent = Print(Behaviour.NeverConnects, new WorkerTiming { StartLimit = TimeSpan.FromSeconds(1) });
        IReadOnlyList<RecordedEvent> stopped = Print(Behaviour.NeverConnects, new WorkerTiming { Created = (_, _) => cancellation.Cancel() });

        Assert.Equal([1, 6, 7, 2], ended.Select(e => e.Id));
        Assert.Equal((23L, -1.0, "JobNotSent", "None"), (ended[2]["exitCode"], ended[2]["startMs"], ended[2]["outcome"], ended[2]["printJob"]));
        Assert.Equal((1L, -1.0, "JobNotSent"), (silent[2]["exitCode"], silent[2]["startMs"], silent[2]["outcome"]));
        Assert.Equal([1, 7, 2], stopped.Select(e => e.Id));
        Assert.Equal((-1, 0, 0), (ended[^1]["pageCount"], ended[^1]["pagesAsCommands"], ended[^1]["pagesAsPictures"]));
    }

    /// <summary>The peak memory is that of the worker, also when it has no limit: this one takes all it may have.</summary>
    [Fact]
    public void The_peak_memory_is_that_of_the_worker()
    {
        using var listener = new DiagnosticListener();
        long Peak(Behaviour? behaviour, long limit) => (long)Assert.Single(
            listener.Record(() => PdfPrinter.Print([1], new PrintOptions { PrinterName = "Not installed", Worker = WorkerFixture.Options(behaviour, limit) })), e => e.Id == 7)["peakMemoryBytes"]!;

        const long Megabyte = 1024 * 1024;
        Assert.InRange(Peak(null, 0), 2 * Megabyte, 500 * Megabyte);
        Assert.InRange(Peak(Behaviour.TakesNativeMemory, 200 * Megabyte), 150 * Megabyte, 200 * Megabyte);
    }

    /// <summary>Only what a listener takes is asked for: a worker for a listener of failures sends no pages.</summary>
    [Fact]
    public void A_worker_is_asked_for_what_is_listened_to()
    {
        // Another test can listen to everything at the same time, so this is about the report and not about the source.
        Assert.Equal(WantedEvents.None, WorkerEvents.WantedFor(null));
        using var all = new DiagnosticListener();
        using var warnings = new DiagnosticListener(EventLevel.Warning);
        var options = new PrintOptions { PrinterName = Printer, DocumentName = EventScenario.QueueFails, Worker = WorkerFixture.Options(Behaviour.PlaysAScenario) };
        TestPrinters.RequireMicrosoftPrintToPdf();

        IReadOnlyList<RecordedEvent> few = warnings.Record(() => PdfPrinter.Print(FixtureFactory.CreatePdf(1), options));

        Assert.Equal([5], few.Select(e => e.Id));
    }

    /// <summary>
    /// The code a worker runs raises nothing on the source of its own process, where a session that listens to the whole PC
    /// would get every event of the job a second time.
    /// </summary>
    [Fact]
    public void The_code_in_a_worker_raises_no_event_itself()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var listener = new DiagnosticListener();
        var channel = new MemoryStream();
        var report = new JobReport(0, new WorkerEvents.Sender(channel, WantedEvents.Record | WantedEvents.Failures | WantedEvents.Pages));
        PrintResult? result = null;

        IReadOnlyList<RecordedEvent> raised = listener.Record(() => result = PdfPrinter.PrintInWorker(
            FormFixtureFactory.Create(), new PrintOptions { PrinterName = Printer, DocumentName = EventScenario.QueueFails }, new PdfiumEngine(), SystemPrinterCatalog.Instance, EventScenario.Runner, CancellationToken.None, report));

        Assert.True(result!.Succeeded, result.Details);
        Assert.Empty(raised);
        Assert.True(channel.Length > 0);
        Assert.Equal((1, 1), (report.PageCount, report.PagesAsCommands));
    }

    // ---------------------------------------------------------------- Workers that are not honest

    public static TheoryData<string> HostileCases => [.. HostileEvents.Events.Keys, .. HostileEvents.Records.Keys];

    /// <summary>
    /// An event or a record that no job can have breaks the protocol, like a reply that is none. None of the texts the
    /// worker sent gets into an event, and the call returns at once.
    /// </summary>
    [Theory]
    [MemberData(nameof(HostileCases))]
    public void What_a_hostile_worker_reports_ends_the_job_and_gets_into_no_event(string name)
    {
        using var listener = new DiagnosticListener();
        PrintResult? result = null;
        var options = new PrintOptions { PrinterName = "Not installed", DocumentName = name, MaxPagesPerJob = 3, Worker = WorkerFixture.Options(Behaviour.SendsHostileEvents, timeout: TimeSpan.FromMinutes(2)) };

        IReadOnlyList<RecordedEvent> events = listener.Record(() => result = PdfPrinter.Print([1], options));

        Assert.True(result!.Status == PrintStatus.WorkerFailed, $"{result.Status}: {result.Details}");
        Assert.Contains("not allowed", result.Details);
        AssertNoText(events);
        int before = HostileEvents.Events.TryGetValue(name, out byte[][]? frames) ? frames.Length - 1 : 0;
        Assert.Equal([1, .. Enumerable.Repeat(name switch { "flood of pages" => 3, "flood of form pages" => 4, "flood of failures" => 5, _ => 0 }, before), 6, 7, 2], events.Select(e => e.Id));
        Assert.Equal(("Failed", typeof(WorkerProtocolException).FullName), (events[^2]["outcome"], events[^3]["failureType"]));
        Assert.Equal(-1, events[^1]["pagesAsCommands"]);
    }

    /// <summary>The texts of a reply that is accepted may hold anything; they are in the result and in no event.</summary>
    [Fact]
    public void The_texts_of_a_reply_get_into_no_event()
    {
        using var listener = new DiagnosticListener();
        PrintResult? result = null;
        var options = new PrintOptions { PrinterName = "Printer", DocumentName = HostileEvents.Marker, Password = HostileEvents.Marker, Worker = WorkerFixture.Options(Behaviour.AnswersWithTheMarker) };

        IReadOnlyList<RecordedEvent> events = listener.Record(() => result = PdfPrinter.Print([1], options));

        Assert.Equal((HostileEvents.Marker, HostileEvents.Marker), (result!.Message, result.Details));
        Assert.Equal([1, 6, 7, 2], events.Select(e => e.Id));
        Assert.Equal("Answered", events[2]["outcome"]);
        AssertNoText(events);
    }

    /// <summary>The reply is the last thing that is read, so whatever follows it is as if it had never been sent.</summary>
    [Fact]
    public void An_event_after_the_reply_is_not_read()
    {
        using var listener = new DiagnosticListener();
        PrintResult? result = null;
        var options = new PrintOptions { PrinterName = "Printer", Worker = WorkerFixture.Options(Behaviour.SendsAnEventAfterTheReply) };

        IReadOnlyList<RecordedEvent> events = listener.Record(() => result = PdfPrinter.Print([1], options, new WorkerTiming { ExitGrace = TimeSpan.FromMilliseconds(200) }));

        Assert.Equal(PrintStatus.UnknownError, result!.Status);
        Assert.Equal([1, 6, 7, 2], events.Select(e => e.Id));
        Assert.Equal("Answered", events[2]["outcome"]);
    }

    /// <summary>
    /// A listener that is slower than the pages fills the channel. Neither the cancellation nor the time limit waits until
    /// it is empty.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_slow_listener_holds_up_neither_the_cancellation_nor_the_time_limit(bool cancel)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var cancellation = new CancellationTokenSource();
        int pages = 0;
        using var slow = new ActionListener(e =>
        {
            if (e.EventId == 3)
            {
                pages++;
                Thread.Sleep(100);
                if (cancel && pages == 2)
                {
                    cancellation.Cancel();
                }
            }
        });
        var options = new PrintOptions
        {
            PrinterName = Printer,
            DocumentName = EventScenario.Plain,
            Copies = 2000,
            Worker = WorkerFixture.Options(Behaviour.PlaysAScenario, timeout: cancel ? TimeSpan.FromMinutes(2) : TimeSpan.FromSeconds(10)),
        };

        PrintResult result = PdfPrinter.Print(FixtureFactory.CreatePdf(1), options, WorkerTiming.Default, cancellation.Token);

        Assert.Equal(cancel ? PrintStatus.Cancelled : PrintStatus.TimedOut, result.Status);

        // All of them would take more than three minutes. How many came in time depends on how busy the PC is.
        Assert.InRange(pages, 1, 1500);
    }

    /// <summary>
    /// A channel that is always full, and a listener that would need almost a minute for what is in it. The call
    /// still returns: the events in the channel are given a few seconds after the end of the process, all together.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_full_channel_and_a_slow_listener_do_not_keep_the_call(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        int pages = 0;
        using var slow = new ActionListener(e =>
        {
            if (e.EventId == 3)
            {
                Thread.Sleep(30);
                if (++pages == 20 && cancel)
                {
                    cancellation.Cancel();
                }
            }
        });
        var options = new PrintOptions { PrinterName = "Printer", Worker = WorkerFixture.Options(Behaviour.SendsPagesWithoutEnd, timeout: cancel ? TimeSpan.FromMinutes(2) : TimeSpan.FromSeconds(5)) };

        var clock = Stopwatch.StartNew();
        PrintResult result = PdfPrinter.Print([1], options, new WorkerTiming { CancelGrace = TimeSpan.FromSeconds(1) }, cancellation.Token);

        Assert.Equal(cancel ? PrintStatus.Cancelled : PrintStatus.TimedOut, result.Status);
        Assert.True(pages >= 20, $"{pages} pages");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(35), $"It took {clock.Elapsed}, for {pages} pages.");
    }

    private static void AssertWorker(RecordedEvent worker, WorkerOutcome outcome, long exitCode)
    {
        Assert.Equal((7, "WorkerEnded", EventLevel.Informational), (worker.Id, worker.Name, worker.Level));
        Assert.Equal((outcome.ToString(), exitCode), (worker["outcome"], worker["exitCode"]));
        Assert.Equal(outcome == WorkerOutcome.Answered, worker["printJob"] is "None");
        Assert.InRange((double)worker["startMs"]!, 1, 30_000);
        Assert.InRange((long)worker["peakMemoryBytes"]!, 1024 * 1024, 4L * 1024 * 1024 * 1024);
    }

    private static void AssertNoText(IReadOnlyList<RecordedEvent> events)
    {
        Assert.All(events, e => Assert.All(e.Text, text => Assert.DoesNotContain(HostileEvents.Marker, text, StringComparison.OrdinalIgnoreCase)));
        Assert.All(events, e => Assert.All(e.Payload.Values.OfType<string>(), text => Assert.True(DiagnosticEventTests.IsOwnName(text), $"{e.Name} says '{text}'.")));
    }

    /// <summary>An event with everything but the number of the job and the times.</summary>
    private static string Describe(RecordedEvent recorded) =>
        $"{recorded.Id} {recorded.Level} " + string.Join(", ", recorded.Payload.Where(value => value.Key is not ("job" or "durationMs")).Select(value => string.Create(CultureInfo.InvariantCulture, $"{value.Key}={value.Value}")));

    /// <summary>Runs something at every event raised on the thread that made it; other tests print on others.</summary>
    private sealed class ActionListener : EventListener
    {
        private readonly Action<EventWrittenEventArgs> _action;
        private readonly int _thread = Environment.CurrentManagedThreadId;

        public ActionListener(Action<EventWrittenEventArgs> action)
        {
            _action = action;
            EnableEvents(PdfStreamEventSource.Log, EventLevel.Verbose);
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (Environment.CurrentManagedThreadId == _thread)
            {
                _action(eventData);
            }
        }
    }
}
