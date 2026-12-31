// Every Print call here takes an optional CancellationToken that cancels the print job, not the test run, so
// the analyzer's advice to pass the test's own token does not apply.
#pragma warning disable xUnit1051

using System.ComponentModel;
using System.Diagnostics.Tracing;
using System.Drawing;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Text;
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
/// The events the library raises for whoever listens: what a job, a page and a failure say, that every print call has
/// one start and one stop, and that no event ever contains anything private. A test that has to get past the printer
/// check uses the installed "Microsoft Print to PDF" printer (it is never printed to) and skips when it is missing.
/// </summary>
public sealed class DiagnosticEventTests
{
    /// <summary>In every private value of <see cref="No_event_contains_anything_private"/>.</summary>
    private const string Marker = "MARKER-7f3a";

    private const string Printer = TestPrinters.MicrosoftPrintToPdf;

    private static readonly byte[] AnyBytes = [1, 2, 3];

    // ---------------------------------------------------------------- Jobs

    /// <summary>A job with nothing special about it: every value of its events, and the order they come in.</summary>
    [Fact]
    public void A_successful_job_reports_its_start_its_pages_and_its_stop()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var listener = new DiagnosticListener();
        byte[] pdf = FixtureFactory.CreatePdf(3);

        (PrintResult result, IReadOnlyList<RecordedEvent> events) = Print(listener, pdf, new PrintOptions { PrinterName = Printer, Pages = "1,3" }, new PdfiumEngine());

        Assert.True(result.Succeeded, result.Details);
        Assert.Equal(["JobStart", "PagePainted", "PagePainted", "JobStop"], events.Select(e => e.Name));

        RecordedEvent start = events[0];
        Assert.Equal(EventLevel.Informational, start.Level);
        Assert.Equal((1, false, "Bytes", "FitToPage", "PrinterDefault", "PrinterDefault"), (start["copies"], start["toFile"], start["input"], start["scale"], start["duplex"], start["color"]));

        Assert.Equal([1, 3], events.Where(e => e.Id == 3).Select(e => (int)e["page"]!));
        foreach (RecordedEvent page in events.Where(e => e.Id == 3))
        {
            Assert.Equal(EventLevel.Verbose, page.Level);
            Assert.Equal(("DrawingCommands", "None", 0), (page["method"], page["pictureReason"], page["bands"]));
            Assert.InRange((int)page["widthPixels"]!, 700, 850);
            Assert.InRange((int)page["heightPixels"]!, 1000, 1100);
            Assert.InRange((double)page["durationMs"]!, 0.0001, 60_000);
        }

        RecordedEvent stop = events[^1];
        Assert.Equal(EventLevel.Informational, stop.Level);
        Assert.Equal(("Ok", 2, "None"), (stop["status"], stop["pagesPrinted"], stop["copiesMadeBy"]));
        Assert.Equal(((long)pdf.Length, 3), (stop["pdfBytes"], stop["pageCount"]));
        Assert.Equal((2, 0), (stop["pagesAsCommands"], stop["pagesAsPictures"]));
        Assert.InRange((double)stop["durationMs"]!, events.Where(e => e.Id == 3).Sum(e => (double)e["durationMs"]!), 60_000);
    }

    /// <summary>The start says how the PDF came in and what was asked for, also when the options are of no use.</summary>
    [Fact]
    public void The_start_reports_the_input_and_the_options_as_requested()
    {
        using var listener = new DiagnosticListener();
        var options = new PrintOptions { Copies = 7, Duplex = DuplexMode.LongEdge, Color = false, Scale = ScaleMode.ActualSize, OutputFile = "x.pdf", PrinterName = "Not installed" };

        RecordedEvent file = Assert.Single(listener.Record(() => PdfPrinter.Print("missing.pdf", options)), e => e.Id == 1);
        RecordedEvent stream = Assert.Single(listener.Record(() => PdfPrinter.Print(Stream.Null, new PrintOptions { Color = true })), e => e.Id == 1);
        RecordedEvent none = Assert.Single(listener.Record(() => PdfPrinter.Print(AnyBytes, null!)), e => e.Id == 1);

        Assert.Equal((7, true, "File", "ActualSize", "LongEdge", "BlackAndWhite"), (file["copies"], file["toFile"], file["input"], file["scale"], file["duplex"], file["color"]));
        Assert.Equal(("Stream", "Color"), (stream["input"], stream["color"]));
        Assert.Equal((0, false, "Bytes"), (none["copies"], none["toFile"], none["input"]));
    }

    /// <summary>The stop says who made the copies, and counts the pages of every copy the library sent.</summary>
    [Fact]
    public void The_stop_reports_who_made_the_copies()
    {
        using var listener = new DiagnosticListener();
        using var controller = new FakePrintController();

        // The printer of these settings is not installed, so its driver can make one copy only.
        (_, IReadOnlyList<RecordedEvent> events) = Run(listener, FakePdfDocument.Letter(2), controller, TestPrinters.Settings(copies: 3));

        Assert.Equal(("Library", 6), (events[^1]["copiesMadeBy"], events[^1]["pagesAsCommands"]));
        Assert.Equal(CopyMaker.Driver, PrintJob.MakerOf(repetitions: 1, driverCopies: 3));
        Assert.Equal(CopyMaker.Library, PrintJob.MakerOf(repetitions: 3, driverCopies: 1));
        Assert.Equal(CopyMaker.None, PrintJob.MakerOf(repetitions: 1, driverCopies: 1));
    }

    /// <summary>Jobs that run at the same time keep their events apart by their numbers.</summary>
    [Fact]
    public async Task Jobs_at_the_same_time_have_numbers_of_their_own()
    {
        using var listener = new DiagnosticListener();
        Task<IReadOnlyList<RecordedEvent>>[] jobs = Enumerable.Range(1, 8).Select(pages => Task.Factory.StartNew(
            () =>
            {
                using var controller = new FakePrintController(dpi: 20);
                return Run(listener, FakePdfDocument.Letter(pages), controller).Events;
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)).ToArray();
        IReadOnlyList<RecordedEvent>[] all = await Task.WhenAll(jobs);

        Assert.Equal(8, all.Select(events => Assert.Single(events.Select(e => e["job"]).Distinct())).Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 8), all.Select(events => events.Count(e => e.Id == 3)));
    }

    /// <summary>A cancelled job is not a failed one: it has a stop that says so, with the pages that were sent.</summary>
    [Fact]
    public void A_cancelled_job_stops_without_a_failure()
    {
        using var listener = new DiagnosticListener();
        using var cancel = new CancellationTokenSource();
        using var controller = new FakePrintController();
        var document = new FakePdfDocument(FakePdfDocument.Letter(5)) { BeforeRender = page => { if (page == 1) { cancel.Cancel(); } } };

        (PrintResult result, IReadOnlyList<RecordedEvent> events) = Run(listener, document, controller, token: cancel.Token);

        Assert.Equal(PrintStatus.Cancelled, result.Status);
        Assert.Equal(["JobStart", "PagePainted", "PagePainted", "JobStop"], events.Select(e => e.Name));
        Assert.Equal(("Cancelled", 2, 2), (events[^1]["status"], events[^1]["pagesPrinted"], events[^1]["pagesAsCommands"]));

        events = listener.Record(() => PdfPrinter.Print(AnyBytes, new PrintOptions { PrinterName = "P" }, new CancellationToken(canceled: true)));
        Assert.Equal(["JobStart", "JobStop"], events.Select(e => e.Name));
        Assert.Equal("Cancelled", events[^1]["status"]);
    }

    // ---------------------------------------------------------------- Failures

    /// <summary>The failures of a print call: name, how to cause it, and what the failure event has to say.</summary>
    private sealed record Failure(string Name, Func<PrintResult> Print, PrintStatus Status, int Page = 0, int ErrorCode = 0, Type? Type = null, bool NeedsPrinter = false, bool StartsWorker = false);

    /// <summary>
    /// Every status a print call can fail with, most of them in several ways. Everything private in these calls holds
    /// <see cref="Marker"/>, the texts of the exceptions included.
    /// </summary>
    private static IEnumerable<Failure> Failures(string folder)
    {
        const string Secret = "pass " + Marker;
        PrintOptions Options(string printer = "Printer " + Marker, string? file = null, string? pages = null, string? password = null, string? source = null, long maxBytes = 0, int maxPages = 0) => new()
        {
            PrinterName = printer,
            DocumentName = "Document " + Marker,
            OutputFile = file,
            Pages = pages,
            Password = password,
            PaperSource = source,
            MaxPdfBytes = maxBytes,
            MaxPagesPerJob = maxPages,
        };
        string missing = Path.Combine(folder, "missing.pdf");
        string locked = Path.Combine(folder, "locked.pdf");
        byte[] pdf = FixtureFactory.CreatePdf(2);
        byte[] encrypted = FixtureFactory.CreatePdf(1, userPassword: Secret);
        var letter = new Engine(() => FakePdfDocument.Letter(2));
        var installed = new Catalog("Printer " + Marker);

        PrintResult Job(FakePrintController controller, Func<IPdfDocument>? open = null)
        {
            using (controller)
            {
                return PdfPrinter.Print(AnyBytes, Options(Printer), new Engine(open ?? (() => FakePdfDocument.Letter(3))), SystemPrinterCatalog.Instance, Runner(controller));
            }
        }

        // The path opened while another handle holds the file. The runtime gives an IOException with ERROR_SHARING_VIOLATION.
        PrintResult Locked()
        {
            using var hold = new FileStream(locked, FileMode.Create, FileAccess.Write, FileShare.None);
            return PdfPrinter.Print(locked, Options());
        }

        return
        [
            new("no options", () => PdfPrinter.Print(pdf, null!), PrintStatus.InvalidOptions),
            new("unusable output file", () => PdfPrinter.Print(pdf, Options(file: Path.Combine(folder, "a\0b.pdf"))), PrintStatus.InvalidOptions, Type: typeof(ArgumentException)),
            new("missing file", () => PdfPrinter.Print(missing, Options()), PrintStatus.FileNotFound, ErrorCode: 2, Type: typeof(FileNotFoundException)),
            new("locked file", Locked, PrintStatus.FileNotFound, ErrorCode: 32, Type: typeof(IOException)),
            new("not a PDF", () => PdfPrinter.Print(Encoding.ASCII.GetBytes(Marker), Options()), PrintStatus.InvalidPdf),
            new("broken stream", () => PdfPrinter.Print(new BrokenStream(new IOException("Stream " + Marker)), Options()), PrintStatus.InvalidPdf, Type: typeof(IOException)),
            new("no password", () => PdfPrinter.Print(encrypted, Options()), PrintStatus.PasswordRequired),
            new("wrong password", () => PdfPrinter.Print(encrypted, Options(password: "wrong " + Marker)), PrintStatus.PasswordInvalid),
            new("too many bytes", () => PdfPrinter.Print(pdf, Options(maxBytes: 10)), PrintStatus.LimitExceeded),
            new("too many bytes in a stream", () => PdfPrinter.Print(new MemoryStream(pdf), Options(maxBytes: 10)), PrintStatus.LimitExceeded),
            new("too many pages", () => PdfPrinter.Print(pdf, Options(maxPages: 1)), PrintStatus.LimitExceeded),
            new("bad page range", () => PdfPrinter.Print(pdf, Options(pages: Marker)), PrintStatus.InvalidPageRange),
            new("page that is not there", () => PdfPrinter.Print(pdf, Options(pages: "9")), PrintStatus.PageNotFound),
            new("printer that is not there", () => PdfPrinter.Print(pdf, Options()), PrintStatus.PrinterNotFound),
            new("printer Windows cannot open", () => PdfPrinter.Print(AnyBytes, Options(), letter, installed, NoRunner), PrintStatus.PrinterUnavailable),
            new("printer list that fails", () => PdfPrinter.Print(AnyBytes, Options(), letter, new Catalog(new Win32Exception(5, "List " + Marker)), NoRunner), PrintStatus.PrinterUnavailable, ErrorCode: 5, Type: typeof(Win32Exception)),
            new("paper source that is not there", () => PdfPrinter.Print(pdf, Options(Printer, source: "Tray " + Marker)), PrintStatus.InvalidOptions, NeedsPrinter: true),
            new("engine that fails", () => PdfPrinter.Print(AnyBytes, Options(), new Engine(() => throw new DllNotFoundException("Engine " + Marker)), installed, NoRunner), PrintStatus.UnknownError, Type: typeof(DllNotFoundException)),
            new("worker that is not set up", () => PdfPrinter.Print(pdf, WorkerOptions(new PrintWorkerOptions())), PrintStatus.WorkerUnavailable),
            new("worker that ends", () => PdfPrinter.Print(pdf, WorkerOptions(WorkerFixture.Options(Behaviour.ExitsWithACode))), PrintStatus.WorkerFailed, StartsWorker: true),
            new("worker that takes too long", () => PdfPrinter.Print(pdf, WorkerOptions(WorkerFixture.Options(Behaviour.Hangs, timeout: TimeSpan.FromSeconds(1)))), PrintStatus.TimedOut, StartsWorker: true),
            new("worker that answers with private texts", () => PdfPrinter.Print(pdf, WorkerOptions(WorkerFixture.Options(Behaviour.AnswersWithTheMarker))), PrintStatus.UnknownError, StartsWorker: true),
            new("printer that is not there, in a worker", () => PdfPrinter.Print(pdf, WorkerOptions(WorkerFixture.Options())), PrintStatus.PrinterNotFound, StartsWorker: true),
            new("job that does not start", () => Job(new FakePrintController { ThrowOnStartPrint = new Win32Exception(1722, "Start " + Marker) }), PrintStatus.PrinterUnavailable, ErrorCode: 1722, Type: typeof(Win32Exception), NeedsPrinter: true),
            new("sheet that does not start", () => Job(new FakePrintController { ThrowOnStartPage = new Win32Exception(1223, "Sheet " + Marker), ThrowOnStartPageNumber = 2 }), PrintStatus.PrinterUnavailable, ErrorCode: 1223, Type: typeof(Win32Exception), NeedsPrinter: true),
            new("job that does not end", () => Job(new FakePrintController { ThrowOnEndPrint = new InvalidOperationException("End " + Marker) }), PrintStatus.UnknownError, Type: typeof(InvalidOperationException), NeedsPrinter: true),
            new("page that cannot be drawn", () => Job(new FakePrintController(), () => new FakePdfDocument(FakePdfDocument.Letter(3)) { RefuseDeviceContext = true, BitmapFailure = page => page == 1 ? new ExternalException("Page " + Marker, unchecked((int)0x80004005)) : null }), PrintStatus.UnknownError, Page: 2, ErrorCode: unchecked((int)0x80004005), Type: typeof(ExternalException), NeedsPrinter: true),
            new("page there is no memory for", () => Job(new FakePrintController(), () => new FakePdfDocument(FakePdfDocument.Letter(1)) { RefuseDeviceContext = true, BitmapFailure = _ => new OutOfMemoryException("Memory " + Marker) }), PrintStatus.UnknownError, Page: 1, Type: typeof(PagePainter.PageTooLargeException), NeedsPrinter: true),
            new("page with changed content", () => Job(new FakePrintController(), () => new FakePdfDocument(FakePdfDocument.Letter(1)) { BeforeRender = _ => throw new PageContentChangedException(0, "Content " + Marker) }), PrintStatus.UnknownError, Page: 1, Type: typeof(PageContentChangedException), NeedsPrinter: true),
        ];
    }

    /// <summary>
    /// Every way to fail gives one start, one failure and one stop, in that order at the ends, and the failure says the
    /// page, the type of the exception and its error code.
    /// </summary>
    [Fact]
    public void Every_kind_of_failure_reports_its_cause_between_one_start_and_one_stop()
    {
        using var folder = new Folder();
        using var listener = new DiagnosticListener();
        bool printer = HasPrinter();
        var statuses = new HashSet<PrintStatus>();
        Assert.All(Failures(folder.Path).Where(failure => printer || !failure.NeedsPrinter), failure =>
        {
            PrintResult? result = null;
            IReadOnlyList<RecordedEvent> events = listener.Record(() => result = failure.Print());
            string context = $"{failure.Name}: {result!.Status}, {result.Details}, {string.Join(" ", events.Select(e => e.Name))}";

            Assert.True(result.Status == failure.Status, context);

            // A worker process that was started is reported between the failure and the stop.
            RecordedEvent? worker = events.SingleOrDefault(e => e.Id == 7);
            Assert.True((worker is not null) == failure.StartsWorker, context);
            Assert.True(worker is null || ReferenceEquals(events[^2], worker), context);
            events = events.Where(e => e.Id != 7).ToArray();
            Assert.True(events[0].Id == 1 && events[^2].Id == 6 && events[^1].Id == 2, context);
            Assert.True(events.Count(e => e.Id is 1 or 2 or 6) == 3, context);
            Assert.Single(events.Select(e => e["job"]).Distinct());

            RecordedEvent failed = events[^2];
            Assert.Equal(EventLevel.Warning, failed.Level);
            Assert.Equal(
                (failure.Name, failure.Status.ToString(), failure.Page, failure.ErrorCode, failure.Type?.FullName ?? string.Empty),
                (failure.Name, failed["status"], failed["page"], failed["errorCode"], failed["failureType"]));
            Assert.Equal((failure.Status.ToString(), 0), (events[^1]["status"], events[^1]["pagesPrinted"]));
            statuses.Add(result.Status);
        });

        // The list above leaves no status out, so a new one has to be added to it.
        if (printer)
        {
            Assert.Equal(Enum.GetValues<PrintStatus>().Except([PrintStatus.Ok, PrintStatus.Cancelled]).Order(), statuses.Order());
        }
    }

    private static PrintOptions WorkerOptions(PrintWorkerOptions worker) => new() { PrinterName = "Printer " + Marker, Worker = worker };

    /// <summary>A Windows function that refuses to start or to limit a worker is named, with its error code.</summary>
    [Fact]
    public void A_worker_that_cannot_be_put_into_its_job_object_reports_the_function()
    {
        using var listener = new DiagnosticListener();
        PrintResult? result = null;
        IReadOnlyList<RecordedEvent> events = listener.Record(() => result = PdfPrinter.Print(
            AnyBytes, WorkerOptions(WorkerFixture.Options()), new WorkerTiming { Created = (id, _) => WorkerFixture.Kill(id) }));

        Assert.Equal(PrintStatus.WorkerUnavailable, result!.Status);
        (string call, int errorCode) = Assert.Single(Calls(events));
        Assert.Equal("AssignProcessToJobObject", call);
        Assert.NotEqual(0, errorCode);
        Assert.Equal(errorCode, events[^2]["errorCode"]);
    }

    /// <summary>The size and the page count of a PDF are in the stop as far as they became known.</summary>
    [Fact]
    public void The_stop_reports_the_size_and_page_count_only_when_they_are_known()
    {
        using var listener = new DiagnosticListener();
        byte[] pdf = FixtureFactory.CreatePdf(2);
        var options = new PrintOptions { PrinterName = "Not installed", MaxPdfBytes = 10 };

        (object?, object?) Known(Action print)
        {
            RecordedEvent stop = listener.Record(print)[^1];
            return (stop["pdfBytes"], stop["pageCount"]);
        }

        Assert.Equal((-1L, -1), Known(() => PdfPrinter.Print("missing.pdf", options)));
        Assert.Equal(((long)pdf.Length, -1), Known(() => PdfPrinter.Print(pdf, options)));
        Assert.Equal(((long)pdf.Length, -1), Known(() => PdfPrinter.Print(new MemoryStream(pdf), options)));
        Assert.Equal((3L, -1), Known(() => PdfPrinter.Print(AnyBytes, new PrintOptions { PrinterName = "Not installed" })));
        Assert.Equal(((long)pdf.Length, 2), Known(() => PdfPrinter.Print(pdf, new PrintOptions { PrinterName = "Not installed" })));
    }

    /// <summary>The code of an exception: Windows' own, also inside an HRESULT or an inner exception; else none.</summary>
    [Fact]
    public void The_error_code_of_an_exception_is_the_one_Windows_gave()
    {
        Assert.Equal(1722, JobReport.ErrorCodeOf(new Win32Exception(1722)));
        Assert.Equal(1722, JobReport.ErrorCodeOf(new InvalidOperationException("outer", new Win32Exception(1722))));
        Assert.Equal(32, JobReport.ErrorCodeOf(new IOException("in use", unchecked((int)0x80070020))));
        Assert.Equal(5, JobReport.ErrorCodeOf(new COMException("denied", unchecked((int)0x80070005))));
        Assert.Equal(unchecked((int)0x80004005), JobReport.ErrorCodeOf(new ExternalException("GDI+", unchecked((int)0x80004005))));
        Assert.Equal(0, JobReport.ErrorCodeOf(new InvalidOperationException("own")));
        Assert.Equal(0, JobReport.ErrorCodeOf(new IOException("own")));
        Assert.Equal(0, JobReport.ErrorCodeOf(new ArgumentException("own")));
        Assert.Equal(0, JobReport.ErrorCodeOf(new OutOfMemoryException("own")));
    }

    // ---------------------------------------------------------------- Windows calls

    /// <summary>
    /// A failed look at the queue says which function failed with which code, also when the status only could not be read
    /// and printing goes on.
    /// </summary>
    [Theory]
    [InlineData(0, 1722, "OpenPrinter", PrintStatus.PrinterUnavailable)]
    [InlineData(1, 5, "OpenPrinter", PrintStatus.PrinterUnavailable)]
    [InlineData(2, 122, "GetPrinter", PrintStatus.Ok)]
    public void A_failed_look_at_the_queue_reports_the_function_and_its_error_code(int kind, int errorCode, string call, PrintStatus status)
    {
        PrinterStatusReadOutcome outcome = new[] { PrinterStatusReadOutcome.SpoolerNotRunning, PrinterStatusReadOutcome.CannotOpen, PrinterStatusReadOutcome.Unreadable }[kind];
        using var listener = new DiagnosticListener();
        JobReport? report = null;
        string? details = null;
        IReadOnlyList<RecordedEvent> events = listener.Record(() =>
        {
            report = PdfStreamEventSource.Log.TryBeginJob(PdfInput.Bytes, null);
            Assert.Equal(status, PrinterStatusCheck.Check(new FakeStatusProbe(outcome) { ErrorCode = errorCode }, "Printer " + Marker, out _, out details, report));
        });

        Assert.Equal([(call, errorCode)], Calls(events));
        Assert.Equal(EventLevel.Warning, events[^1].Level);
        Assert.Equal(report!.Job, events[^1]["job"]);
        Assert.Equal(status == PrintStatus.Ok ? 0 : errorCode, report.ErrorCode);
        Assert.Equal(status == PrintStatus.Ok, details is null);
    }

    /// <summary>A printer missing from the list because the spooler is stopped reports the call that showed it.</summary>
    [Fact]
    public void A_stopped_spooler_behind_an_empty_printer_list_is_reported()
    {
        using var listener = new DiagnosticListener();
        JobReport? report = null;
        IReadOnlyList<RecordedEvent> events = listener.Record(() =>
        {
            report = PdfStreamEventSource.Log.TryBeginJob(PdfInput.Bytes, null);
            PrinterLocator.TryCreateSettings(
                new PrintOptions { PrinterName = "P" }, new Catalog(), new FakeStatusProbe(PrinterStatusReadOutcome.Read) { SpoolerStopped = true, ErrorCode = 1722 }, out _, out _, out _, report);
        });

        Assert.Equal([("OpenPrinter", 1722)], Calls(events));
        Assert.Equal(1722, report!.ErrorCode);

        // A list that fails with an exception keeps the type and the code of that exception together.
        events = listener.Record(() =>
        {
            report = PdfStreamEventSource.Log.TryBeginJob(PdfInput.Bytes, null);
            PrinterLocator.TryCreateSettings(
                new PrintOptions { PrinterName = "P" }, new Catalog(new Win32Exception(5)), new FakeStatusProbe(PrinterStatusReadOutcome.Read) { SpoolerStopped = true, ErrorCode = 1722 }, out _, out _, out _, report);
        });
        Assert.Equal([("OpenPrinter", 1722)], Calls(events));
        Assert.Equal((typeof(Win32Exception).FullName, 5), (report!.FailureType, report.ErrorCode));
    }

    /// <summary>A device context that takes neither the page nor a picture reports the GDI functions that failed.</summary>
    [Fact]
    public void A_device_context_that_does_not_work_reports_the_GDI_functions()
    {
        using var listener = new DiagnosticListener();
        using var document = Open(new PdfiumEngine(), FixtureFactory.CreatePdf(1));
        using var picture = new Bitmap(4, 4);
        IReadOnlyList<RecordedEvent> events = listener.Record(() =>
        {
            JobReport report = PdfStreamEventSource.Log.TryBeginJob(PdfInput.Bytes, null)!;
            document.ReportTo(report);
            Assert.Throws<InvalidOperationException>(() => document.RenderToDeviceContext(0, 1, new Rectangle(0, 0, 10, 10), forPrinting: true, quarterTurns: 0));
            Assert.Throws<InvalidOperationException>(() => GdiNative.DrawPicture(IntPtr.Zero, picture, new Rectangle(0, 0, 8, 8), report));
        });

        Assert.Equal(["SaveDC", "StretchDIBits"], Calls(events).Select(call => call.Call));
        Assert.Single(events.Select(e => e["job"]).Distinct());
    }

    // ---------------------------------------------------------------- Pages

    /// <summary>Every reason for pictures, with the fake document and with the real engine where it can give it.</summary>
    [Theory]
    [InlineData("refused by the fake", "DeviceContextRefused")]
    [InlineData("far larger, fake", "PageFarLargerThanSheet")]
    [InlineData("far larger, real", "PageFarLargerThanSheet")]
    [InlineData("no memory, real", "NoMemoryForBitmaps")]
    public void A_page_put_on_its_sheet_as_pictures_says_why(string name, string reason)
    {
        using var listener = new DiagnosticListener();
        using var controller = new FakePrintController();
        IPdfDocument document = name switch
        {
            "refused by the fake" => new FakePdfDocument(FakePdfDocument.Letter(1)) { RefuseDeviceContext = true },
            "far larger, fake" => new FakePdfDocument(new SizeF(14400, 14400)),
            "far larger, real" => Open(new PdfiumEngine(), PlacementFixtureFactory.Create(14400, 14400)),
            _ => Open(new PdfiumEngine(), PlacementFixtureFactory.Create(595, 842, PlacedContent.ImageMask)),
        };
        if (name == "no memory, real")
        {
            ((PdfiumDocument)document).HasDrawingMemory = _ => false;
        }

        using (document)
        {
            (PrintResult result, IReadOnlyList<RecordedEvent> events) = Run(listener, document, controller, scale: ScaleMode.ActualSize);

            Assert.True(result.Succeeded, result.Details);
            RecordedEvent page = Assert.Single(events, e => e.Id == 3);
            Assert.Equal(("Pictures", reason), (page["method"], page["pictureReason"]));
            Assert.InRange((int)page["bands"]!, 1, 1000);
            Assert.Equal((0, 1), (events[^1]["pagesAsCommands"], events[^1]["pagesAsPictures"]));
        }
    }

    /// <summary>The number of bands is the number of pictures the document was asked for.</summary>
    [Fact]
    public void The_page_event_counts_the_bands()
    {
        using var listener = new DiagnosticListener();
        using var controller = new FakePrintController(dpi: 600);
        var document = new FakePdfDocument(FakePdfDocument.Letter(1)) { RefuseDeviceContext = true };

        (_, IReadOnlyList<RecordedEvent> events) = Run(listener, document, controller);

        int bands = document.Calls.Count(call => call.Kind == RenderKind.Bitmap);
        Assert.True(bands > 1);
        Assert.Equal(bands, Assert.Single(events, e => e.Id == 3)["bands"]);
    }

    /// <summary>
    /// How a page with form fields was prepared, once per page and before the event of the page itself, also for a page
    /// that is then refused. A page without fields has nothing to report.
    /// </summary>
    [Fact]
    public void A_form_page_reports_how_it_was_prepared()
    {
        using var listener = new DiagnosticListener();
        PageCopier noCopy = (_, _, _) => false;
        PageFlattener noFlatten = (_, _) => 0;
        byte[] form = FormFixtureFactory.Create();
        byte[] sharing = SharedResourceFixtureFactory.Create(2, images: 1, withFields: true, SharedResources.Inherited, sharedContentArray: true);
        (string Name, byte[] Pdf, PdfiumEngine Engine, long? Budget, string[] Expected)[] cases =
        [
            ("copy", form, new PdfiumEngine(), null, ["1 Copy None", "painted"]),
            ("in place", form, new PdfiumEngine(null, noCopy), null, ["1 InPlace CopyFailed", "painted"]),
            ("over budget", form, new PdfiumEngine(), 1, ["1 InPlace OverBudget", "painted"]),
            ("as it is", form, new PdfiumEngine(noFlatten), null, ["1 DrawnAsItIs FlattenFailed", "painted"]),
            ("private copy", sharing, new PdfiumEngine(), null, ["1 Copy None", "painted", "2 PrivateCopy ObjectCountDiffers", "painted"]),
            ("refused", sharing, new PdfiumEngine(), sharing.Length, ["1 Copy None", "painted", "2 Refused OverBudget"]),
            ("no fields", FixtureFactory.CreatePdf(1), new PdfiumEngine(), null, ["painted"]),
        ];

        Assert.All(cases, test =>
        {
            using PdfiumDocument document = Open(test.Engine, test.Pdf);
            document.CopyBudgetBytes = test.Budget ?? document.CopyBudgetBytes;
            using var controller = new FakePrintController();

            (_, IReadOnlyList<RecordedEvent> events) = Run(listener, document, controller, copies: (short)(test.Name == "copy" ? 2 : 1));

            string[] seen = events.Where(e => e.Id is 3 or 4).Select(e => e.Id == 3 ? "painted" : $"{e["page"]} {e["preparation"]} {e["copyRejection"]}").ToArray();
            Assert.Equal(test.Name == "copy" ? [.. test.Expected, "painted"] : test.Expected, seen);
            Assert.All(events.Where(e => e.Id == 4), e => Assert.Equal(EventLevel.Verbose, e.Level));
        });
    }

    // ---------------------------------------------------------------- Privacy

    /// <summary>
    /// The rule that makes it safe to send a trace to somebody else: no event contains a printer name, a document name, a
    /// path, a password, a paper source, a page range, a value or text from the PDF, or the text of a message or an
    /// exception. Every one of those holds a marker here, in a job that succeeds and in every kind of failure, and the
    /// listener takes everything the source has.
    /// </summary>
    [Fact]
    public void No_event_contains_anything_private()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var folder = new Folder();
        using var listener = new DiagnosticListener();

        // A form whose field value and page text are known, protected by the marker password, read from a marked path and
        // "printed" to one, once as drawing commands and once as pictures.
        byte[] form = FormFixtureFactory.Create(new FormFixtureOptions { WithPageContent = true });
        int value = form.AsSpan().IndexOf("(HELLO)"u8);
        Assert.True(value > 0);
        "(MRK7F)"u8.CopyTo(form.AsSpan(value));
        string path = Path.Combine(folder.Path, "in.pdf");
        File.WriteAllBytes(path, FixtureFactory.Encrypt(form, "pass " + Marker));
        PrintResult Success(bool pictures)
        {
            using var controller = new FakePrintController();
            return PdfPrinter.Print(
                path,
                new PrintOptions { PrinterName = Printer, DocumentName = "Document " + Marker, OutputFile = Path.Combine(folder.Path, "out.pdf"), Password = "pass " + Marker, Copies = 2 },
                new PdfiumEngine(),
                SystemPrinterCatalog.Instance,
                (doc, pages, settings, name, scale, token, report) =>
                {
                    // The markers really get as far as the job.
                    Assert.Contains(Marker, name);
                    Assert.Contains(Marker, settings.PrintFileName);
                    return PrintJob.Run(pictures ? new FakePdfDocument(doc) { RefuseDeviceContext = true } : doc, pages, settings, name, scale, token, controller, report);
                });
        }

        var seen = new List<RecordedEvent>();
        void Check(string name, Func<PrintResult> print, PrintStatus expected)
        {
            PrintResult? result = null;
            IReadOnlyList<RecordedEvent> events = listener.Record(() => result = print());
            Assert.True(result!.Status == expected, $"{name}: {result.Status} {result.Details}");
            Assert.True(events[0].Id == 1 && events[^1].Id == 2, name);
            string[] forbidden = [Marker, "7f3a", folder.Path, Path.GetTempPath(), Printer, "MRK7F", "WWWW", result.Message, .. result.Details is null ? Array.Empty<string>() : [result.Details]];
            Assert.All(events, e => Assert.All(e.Text, text => Assert.All(forbidden, secret => Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase))));

            // And not only these secrets: every text is one of the library's own names, or the name of a type.
            Assert.All(events, e => Assert.All(e.Payload.Values.OfType<string>(), text => Assert.True(IsOwnName(text), $"{name}: {e.Name} says '{text}'.")));
            seen.AddRange(events);
        }

        Check("commands", () => Success(pictures: false), PrintStatus.Ok);
        Check("pictures", () => Success(pictures: true), PrintStatus.Ok);
        foreach (Failure failure in Failures(folder.Path))
        {
            Check(failure.Name, failure.Print, failure.Status);
        }

        // The queue that cannot be opened: Windows is really asked for a printer with the marked name.
        Check(
            "queue",
            () => PdfPrinter.Print(AnyBytes, new PrintOptions { PrinterName = Printer }, new Engine(() => FakePdfDocument.Letter(1)), SystemPrinterCatalog.Instance, (_, _, _, _, _, _, report) =>
            {
                PrintStatus status = PrinterStatusCheck.Check(WinspoolPrinterStatusProbe.Instance, "Printer " + Marker, out string message, out string? details, report);
                Assert.NotNull(details);
                return PrintResult.Failure(status, message, details: details);
            }),
            PrintStatus.PrinterUnavailable);

        // Without this, a source that raises nothing would pass.
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], seen.Select(e => e.Id).Distinct().Order());
    }

    /// <summary>Whether a text is empty, the name of an enum value or a Windows function, or the full name of a type.</summary>
    internal static bool IsOwnName(string text)
    {
        Type[] enums = [typeof(PdfInput), typeof(ScaleMode), typeof(DuplexMode), typeof(PrintStatus), typeof(CopyMaker), typeof(PictureReason), typeof(PagePreparation), typeof(CopyRejection), typeof(WorkerOutcome), typeof(PrintJobEnd)];
        string[] others = ["", "Color", "BlackAndWhite", "DrawingCommands", "Pictures", .. WindowsCallFailure.WhilePrinting];
        return others.Contains(text)
            || enums.Any(type => Enum.GetNames(type).Contains(text))
            || AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetType(text) is not null);
    }

    // ---------------------------------------------------------------- Listeners

    /// <summary>A listener that wants failures only gets those, and the others are not raised for it.</summary>
    [Fact]
    public void The_levels_leave_out_what_was_not_asked_for()
    {
        // Another test may listen to everything at the same time. EventSource gives each listener only its own level.
        using var listener = new DiagnosticListener(EventLevel.Warning);
        Assert.Equal([6], listener.Record(() => PdfPrinter.Print(AnyBytes, null!)).Select(e => e.Id));
        using var informational = new DiagnosticListener(EventLevel.Informational);
        using var controller = new FakePrintController();
        Assert.Equal([1, 2], Run(informational, FakePdfDocument.Letter(1), controller).Events.Select(e => e.Id));
    }

    /// <summary>The listener shown in docs/usage.md hears the source, whether that exists already or not, and writes its lines.</summary>
    [Fact]
    public void The_listener_from_the_documentation_works()
    {
        var lines = new List<string>();
        int thread = Environment.CurrentManagedThreadId;
        using var diagnostics = new PrintDiagnostics(line =>
        {
            // Other tests print at the same time, on threads of their own.
            if (Environment.CurrentManagedThreadId == thread)
            {
                lines.Add(line);
            }
        });

        PdfPrinter.Print(AnyBytes, null!);

        Assert.Equal(3, lines.Count);
        Assert.Matches("^JobStart job=[0-9]+, copies=0, toFile=False, input=Bytes, scale=FitToPage, duplex=PrinterDefault, color=PrinterDefault$", lines[0]);
        Assert.Matches("^JobFailed job=[0-9]+, page=0, errorCode=0, status=InvalidOptions, failureType=$", lines[1]);
        Assert.StartsWith("JobStop job=", lines[2]);
    }

    /// <summary>A listener that throws does not break the promise that a print call never does, nor change its result.</summary>
    [Fact]
    public void A_listener_that_throws_does_not_change_the_result()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var listener = new ThrowingListener(Environment.CurrentManagedThreadId);
        using var controller = new FakePrintController();

        PrintResult result = PdfPrinter.Print(FormFixtureFactory.Create(), new PrintOptions { PrinterName = Printer }, new PdfiumEngine(), SystemPrinterCatalog.Instance, Runner(controller));

        Assert.True(result.Succeeded, result.Details);
        Assert.Equal(1, result.PagesPrinted);
        Assert.Equal(4, listener.Thrown);
    }

    // ---------------------------------------------------------------- Helpers

    /// <summary>The functions and codes of the events about failed Windows calls.</summary>
    private static (string Call, int ErrorCode)[] Calls(IReadOnlyList<RecordedEvent> events) =>
        events.Where(e => e.Id == 5).Select(e => ((string)e["call"]!, (int)e["errorCode"]!)).ToArray();

    private static bool HasPrinter() => SystemPrinterCatalog.Instance.GetInstalledPrinterNames().Contains(Printer, StringComparer.OrdinalIgnoreCase);

    private static PdfiumDocument Open(PdfiumEngine engine, byte[] pdf)
    {
        Assert.Equal(PdfLoadStatus.Ok, engine.TryLoad(pdf, null, out IPdfDocument? document));
        return (PdfiumDocument)document!;
    }

    private static PrintJobRunner Runner(FakePrintController controller) =>
        (doc, pages, settings, name, scale, token, report) => PrintJob.Run(doc, pages, settings, name, scale, token, controller, report);

    /// <summary>For a print that has to end before its job.</summary>
    private static PrintResult NoRunner(IPdfDocument doc, IReadOnlyList<int> pages, PrinterSettings settings, string name, ScaleMode scale, CancellationToken token, JobReport? report) =>
        throw new InvalidOperationException("The job must not start (test).");

    /// <summary>A whole print call onto bitmaps, through the real check of the printer.</summary>
    private static (PrintResult Result, IReadOnlyList<RecordedEvent> Events) Print(DiagnosticListener listener, byte[] pdf, PrintOptions options, IPdfEngine engine)
    {
        using var controller = new FakePrintController();
        PrintResult? result = null;
        IReadOnlyList<RecordedEvent> events = listener.Record(() => result = PdfPrinter.Print(pdf, options, engine, SystemPrinterCatalog.Instance, Runner(controller)));
        return (result!, events);
    }

    /// <summary>
    /// A job without the steps before it, for settings no installed printer gives. It reports the end the way the facade
    /// does: from the record alone.
    /// </summary>
    private static (PrintResult Result, IReadOnlyList<RecordedEvent> Events) Run(
        DiagnosticListener listener, IPdfDocument document, FakePrintController controller, PrinterSettings? settings = null, ScaleMode scale = ScaleMode.FitToPage, short copies = 1, CancellationToken token = default)
    {
        PrintResult? result = null;
        IReadOnlyList<RecordedEvent> events = listener.Record(() =>
        {
            JobReport report = PdfStreamEventSource.Log.TryBeginJob(PdfInput.Bytes, new PrintOptions())!;
            result = PrintJob.Run(document, Enumerable.Range(0, document.PageCount).ToArray(), settings ?? TestPrinters.Settings(copies), "Job", scale, token, controller, report);
            report.Status = result.Status;
            report.PagesPrinted = result.PagesPrinted;
            PdfStreamEventSource.Log.EndJob(report);
        });
        return (result!, events);
    }

    /// <summary>An engine that hands out a prepared document, or throws.</summary>
    private sealed class Engine(Func<IPdfDocument> open) : IPdfEngine
    {
        public PdfLoadStatus TryLoad(byte[] pdf, string? password, out IPdfDocument? document)
        {
            document = open();
            return PdfLoadStatus.Ok;
        }
    }

    /// <summary>A printer list with fixed names, or one that cannot be read.</summary>
    private sealed class Catalog(params string[] names) : IPrinterCatalog
    {
        private readonly Exception? _failure;

        public Catalog(Exception failure)
            : this([]) => _failure = failure;

        public IReadOnlyList<string> GetInstalledPrinterNames() => _failure is null ? names : throw _failure;
    }

    /// <summary>A stream that cannot be read.</summary>
    private sealed class BrokenStream(Exception failure) : MemoryStream(new byte[10])
    {
        public override int Read(byte[] buffer, int offset, int count) => throw failure;

        public override int Read(Span<byte> buffer) => throw failure;
    }

    /// <summary>The class from docs/usage.md ("Listening in your program"), as it is there.</summary>
    private sealed class PrintDiagnostics(Action<string> write) : EventListener
    {
        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "PDFStream.NET")
            {
                // Informational: one start and one stop for every job, and what failed. Verbose adds the pages.
                EnableEvents(eventSource, EventLevel.Verbose);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventSource.Name == "PDFStream.NET")
            {
                var values = eventData.PayloadNames!.Zip(eventData.Payload!, (name, value) => $"{name}={value}");
                write($"{eventData.EventName} {string.Join(", ", values)}");
            }
        }
    }

    /// <summary>A listener that throws at every event of one thread.</summary>
    private sealed class ThrowingListener : EventListener
    {
        private readonly int _thread;

        public ThrowingListener(int thread)
        {
            _thread = thread;
            EnableEvents(PdfStreamEventSource.Log, EventLevel.Verbose);
        }

        public int Thrown { get; private set; }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            // EventSource reports each exception from a listener as event 0, which comes here too.
            if (Environment.CurrentManagedThreadId == _thread && eventData.EventId != 0)
            {
                Thrown++;
                throw new InvalidOperationException("The listener is broken (test).");
            }
        }
    }

    /// <summary>A temporary folder with the marker in its name.</summary>
    private sealed class Folder : IDisposable
    {
        public Folder() => Directory.CreateDirectory(Path);

        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pdfstream.net-{Marker}-{Guid.NewGuid():N}");

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
