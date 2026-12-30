#pragma warning disable xUnit1051 // The token of these calls cancels the print job, not the test run.

using System.Diagnostics.Tracing;
using System.Reflection;
using System.Xml.Linq;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Printing;
using PDFStream.NET.Tests.Fixtures;
using PDFStream.NET.Tests.Localization;
using PDFStream.NET.Tests.Printing;
using PDFStream.NET.Tests.Workers;
using PDFStream.NET.TestWorker;
using PDFStream.NET.Workers;
using Xunit;

namespace PDFStream.NET.Tests.Diagnostics;

/// <summary>The collection of the tests that need a process in which nothing listens. It runs after the parallel ones.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NothingListensCollection
{
    /// <summary>The collection's name.</summary>
    public const string Name = "Nothing listens to the events, run alone";
}

/// <summary>
/// The definition of the event source: people and tools depend on its name, numbers, levels and payloads, and the
/// documentation lists them.
/// </summary>
[Collection(NothingListensCollection.Name)]
public sealed class EventSourceTests
{
    /// <summary>Every event as documented: number, name, level and payload in order.</summary>
    private static readonly string[] Definition =
    [
        "1 JobStart Informational: job, copies, toFile, input, scale, duplex, color",
        "2 JobStop Informational: job, pagesPrinted, durationMs, pdfBytes, pageCount, pagesAsCommands, pagesAsPictures, status, copiesMadeBy",
        "3 PagePainted Verbose: job, page, bands, widthPixels, heightPixels, durationMs, method, pictureReason",
        "4 FormPagePrepared Verbose: job, page, preparation, copyRejection",
        "5 WindowsCallFailed Warning: job, errorCode, call",
        "6 JobFailed Warning: job, page, errorCode, status, failureType",
        "7 WorkerEnded Informational: job, exitCode, startMs, peakMemoryBytes, outcome, printJob",
    ];

    /// <summary>
    /// The name, the numbers and the payloads are fixed. A change here breaks the filters and tools of the people who use
    /// the events: add a payload at the end, or an event with a new number, instead.
    /// </summary>
    [Fact]
    public void The_name_the_numbers_and_the_payloads_do_not_change()
    {
        Assert.Equal("PDFStream.NET", PdfStreamEventSource.Log.Name);
        Assert.Equal(Definition, Events().Select(e => $"{e.Attribute.EventId} {e.Method.Name} {e.Attribute.Level}: {string.Join(", ", e.Method.GetParameters().Select(p => p.Name))}"));
    }

    /// <summary>EventSource finds no mistake in the definition, and tools can get a manifest of it.</summary>
    [Fact]
    public void The_source_is_well_formed()
    {
        Assert.Null(PdfStreamEventSource.Log.ConstructionException);
        string? manifest = EventSource.GenerateManifest(typeof(PdfStreamEventSource), null, EventManifestOptions.Strict);
        Assert.NotNull(manifest);

        XElement[] events = XDocument.Parse(manifest).Descendants().Where(element => element.Name.LocalName == "event").ToArray();

        // Number 0 is EventSource's own, for its error messages.
        Assert.Equal("0", events[0].Attribute("value")!.Value);
        events = events[1..];
        Assert.Equal(Definition.Select(line => line.Split(' ')[0]), events.Select(e => e.Attribute("value")!.Value));
        Assert.Equal(["win:Start", "win:Stop"], events.Take(2).Select(e => e.Attribute("opcode")!.Value));

        // Only those two are an activity.
        Assert.All(events.Skip(2), e => Assert.DoesNotContain(e.Attribute("opcode")?.Value, new[] { "win:Start", "win:Stop" }));
    }

    /// <summary>The table in the documentation has every event with its number, level and payload, and every value it can have.</summary>
    [Fact]
    public void The_documentation_lists_every_event_and_value()
    {
        string[] lines = File.ReadAllLines(RepositoryFiles.Locate("docs/usage.md"));
        string section = string.Join('\n', lines.SkipWhile(line => line != "## Diagnostics").Skip(1).TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal)));
        Assert.All(Events(), e =>
        {
            string row = Assert.Single(section.Split('\n'), line => line.StartsWith($"| {e.Attribute.EventId} | `{e.Method.Name}` | {e.Attribute.Level} |", StringComparison.Ordinal));
            Assert.All(e.Method.GetParameters(), p => Assert.Contains($"`{p.Name}`", row));
        });

        Type[] enums = [typeof(PdfInput), typeof(CopyMaker), typeof(PictureReason), typeof(WorkerOutcome), typeof(NET.Engine.PagePreparation), typeof(NET.Engine.CopyRejection)];
        Assert.All(enums.SelectMany(Enum.GetNames).Where(name => name != nameof(NET.Engine.PagePreparation.NoFormFields)), name => Assert.Contains($"`{name}`", section));
        Assert.All(WindowsCallFailure.WhilePrinting, name => Assert.Contains($"`{name}`", section));
        Assert.Contains($"\"{PdfStreamEventSource.SourceName}\"", section);
    }

    /// <summary>
    /// With no listener a print call gets no report, so nothing is counted, measured or raised, and everything works as it
    /// does with one: a job, a form page, pages as pictures and a failure.
    /// </summary>
    [Fact]
    public void Without_a_listener_nothing_is_reported_and_nothing_fails()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        Assert.False(PdfStreamEventSource.Log.IsEnabled());
        Assert.Null(PdfStreamEventSource.Log.TryBeginJob(PdfInput.Bytes, null));

        var reports = new List<JobReport?>();
        PrintResult Print(bool pictures)
        {
            using var controller = new FakePrintController();
            return PdfPrinter.Print(
                FormFixtureFactory.Create(),
                new PrintOptions { PrinterName = TestPrinters.MicrosoftPrintToPdf, Copies = 2 },
                new NET.Engine.PdfiumEngine(),
                SystemPrinterCatalog.Instance,
                (doc, pages, settings, name, scale, token, report) =>
                {
                    reports.Add(report);
                    return PrintJob.Run(pictures ? new FakePdfDocument(doc) { RefuseDeviceContext = true } : doc, pages, settings, name, scale, token, controller, report);
                });
        }

        Assert.True(Print(pictures: false).Succeeded);
        Assert.True(Print(pictures: true).Succeeded);
        Assert.Equal([null, null], reports);
        Assert.Equal(PrintStatus.PrinterNotFound, PdfPrinter.Print(FixtureFactory.CreatePdf(1), new PrintOptions { PrinterName = "Not installed" }).Status);
        Assert.Equal(PrintStatus.InvalidOptions, PdfPrinter.Print([1], null!).Status);
    }

    /// <summary>With no listener a worker is asked for nothing, sends nothing, and may send nothing.</summary>
    [Fact]
    public void Without_a_listener_a_worker_is_asked_for_nothing()
    {
        Assert.False(PdfStreamEventSource.Log.IsEnabled());
        PrintResult Print(Behaviour behaviour, string name) =>
            PdfPrinter.Print([1], new PrintOptions { PrinterName = "Not installed", DocumentName = name, MaxPagesPerJob = 3, Worker = WorkerFixture.Options(behaviour) });

        Assert.Equal(nameof(WantedEvents.None), Print(Behaviour.DescribesItself, "any").Details!.Split('\n')[^1]);

        PrintResult uninvited = Print(Behaviour.SendsHostileEvents, "flood of pages");
        Assert.Equal(PrintStatus.WorkerFailed, uninvited.Status);
        Assert.Contains("nobody asked for", uninvited.Details);
    }

    /// <summary>
    /// A job that was running when a listener came is not seen at all, so no stop is without its start; the next one is.
    /// </summary>
    [Fact]
    public void A_job_that_started_before_the_listener_is_left_out_whole()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var controller = new FakePrintController();
        DiagnosticListener? listener = null;
        IReadOnlyList<RecordedEvent>? during = null;
        try
        {
            PrintResult result = PdfPrinter.Print(
                FixtureFactory.CreatePdf(1),
                new PrintOptions { PrinterName = TestPrinters.MicrosoftPrintToPdf },
                new NET.Engine.PdfiumEngine(),
                SystemPrinterCatalog.Instance,
                (doc, pages, settings, name, scale, token, report) =>
                {
                    listener = new DiagnosticListener();
                    PrintResult? printed = null;
                    during = listener.Record(() => printed = PrintJob.Run(doc, pages, settings, name, scale, token, controller, report));
                    return printed!;
                });

            Assert.True(result.Succeeded, result.Details);
            Assert.Empty(during!);
            IReadOnlyList<RecordedEvent> next = listener!.Record(() => PdfPrinter.Print([1], null!));
            Assert.Equal([1, 6, 2], next.Select(e => e.Id));
        }
        finally
        {
            listener?.Dispose();
        }
    }

    /// <summary>
    /// A second listener that comes during a job somebody already listens to gets the rest of that job, as documented; the
    /// first one gets all of it, once.
    /// </summary>
    [Fact]
    public void A_second_listener_during_a_job_gets_the_rest_of_it()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        using var controller = new FakePrintController();
        using var first = new DiagnosticListener();
        DiagnosticListener? second = null;
        IReadOnlyList<RecordedEvent>? rest = null;
        try
        {
            IReadOnlyList<RecordedEvent> all = first.Record(() => PdfPrinter.Print(
                FixtureFactory.CreatePdf(1),
                new PrintOptions { PrinterName = TestPrinters.MicrosoftPrintToPdf },
                new NET.Engine.PdfiumEngine(),
                SystemPrinterCatalog.Instance,
                (doc, pages, settings, name, scale, token, report) =>
                {
                    second = new DiagnosticListener();
                    PrintResult? printed = null;
                    rest = second.Record(() => printed = PrintJob.Run(doc, pages, settings, name, scale, token, controller, report));
                    return printed!;
                }));

            Assert.Equal([1, 3, 2], all.Select(e => e.Id));
            Assert.Equal([3], rest!.Select(e => e.Id));
        }
        finally
        {
            second?.Dispose();
        }
    }

    private static (MethodInfo Method, EventAttribute Attribute)[] Events() =>
        typeof(PdfStreamEventSource).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Select(method => (method, attribute: method.GetCustomAttribute<EventAttribute>()!))
            .Where(e => e.attribute is not null)
            .OrderBy(e => e.attribute.EventId)
            .ToArray();
}
