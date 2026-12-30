using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;
using PDFStream.NET.Workers;

namespace PDFStream.NET.TestWorker;

/// <summary>What a copy of this program does instead of being a good worker.</summary>
internal enum Behaviour
{
    // Before it gets the job.
    NeverConnects,
    ConnectsAndStaysSilent,
    SendsGarbageFirst,
    ClaimsAHugeHello,
    HasAnotherVersion,
    EndsBeforeHello,

    // With the job.
    SendsGarbage,
    ClaimsAHugeReply,
    CutsTheReplyShort,
    LeavesBytesOver,
    HasAnUndefinedStatus,
    SaysWorkerUnavailable,
    SaysWorkerFailed,
    SaysTimedOut,
    HasNegativePages,
    HasTooManyPages,
    HasPagesAfterAFailure,
    HasNoPagesAfterASuccess,
    SendsHostileEvents,
    SendsAnEventAfterTheReply,
    SendsPagesWithoutEnd,
    AnswersWithTheMarker,
    ClaimsAJob,
    SendsLongTexts,
    SendsControlCharacters,
    ExitsWithACode,
    Crashes,
    CrashesInNativeCode,
    Hangs,

    // Good workers with something added.
    TakesManagedMemory,
    TakesNativeMemory,
    PausesAfterTheFirstPage,
    WritesItsClaimDown,
    PlaysAScenario,
    DescribesItself,
}

/// <summary>Plays the broken and the hostile workers. It writes to the channel itself, so it can write anything.</summary>
internal static class BadWorker
{
    internal const int ExitCode = 23;

    internal static int Run(Behaviour behaviour, string[] args)
    {
        // Nothing here lasts longer than this if a test does not end it.
        _ = new Timer(_ => Environment.Exit(99), null, TimeSpan.FromMinutes(3), Timeout.InfiniteTimeSpan);
        switch (behaviour)
        {
            case Behaviour.NeverConnects:
                Thread.Sleep(Timeout.Infinite);
                return 0;

            case Behaviour.EndsBeforeHello:
                return ExitCode;

            case Behaviour.TakesManagedMemory:
                return WorkerHost.Run(args, new HungryEngine(managed: true), SystemPrinterCatalog.Instance, PdfPrinter.RealJobOfWorker);

            case Behaviour.TakesNativeMemory:
                return WorkerHost.Run(args, new HungryEngine(managed: false), SystemPrinterCatalog.Instance, PdfPrinter.RealJobOfWorker);

            case Behaviour.PausesAfterTheFirstPage:
                return WorkerHost.Run(args, new PdfiumEngine(), SystemPrinterCatalog.Instance, PausingJob.OfWorker);

            case Behaviour.WritesItsClaimDown:
                return WorkerHost.Run(args, new PdfiumEngine(), SystemPrinterCatalog.Instance, ClaimingJob.OfWorker);

            case Behaviour.PlaysAScenario:
                return WorkerHost.Run(args, new PdfiumEngine(), SystemPrinterCatalog.Instance, _ => EventScenario.Runner);
        }

        using var channel = new NamedPipeClientStream(".", args[1], PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        channel.Connect(10_000);
        switch (behaviour)
        {
            case Behaviour.ConnectsAndStaysSilent:
                Thread.Sleep(Timeout.Infinite);
                break;

            case Behaviour.SendsGarbageFirst:
                Send(channel, Garbage());
                Thread.Sleep(Timeout.Infinite);
                break;

            case Behaviour.ClaimsAHugeHello:
                Send(channel, Header(FrameType.Hello, int.MaxValue));
                Thread.Sleep(Timeout.Infinite);
                break;

            case Behaviour.HasAnotherVersion:
                // Longer than the present one, as a later version may be.
                Send(channel, [.. Header(FrameType.Hello, 8), .. BitConverter.GetBytes(999), 1, 2, 3, 4]);
                Thread.Sleep(Timeout.Infinite);
                break;
        }

        Send(channel, [.. Header(FrameType.Hello, 4), .. BitConverter.GetBytes(WorkerHost.ProtocolVersion)]);
        WorkerRequest request = WorkerRequest.Read(WorkerFrame.ReadAsync(channel, FrameType.Request, default).GetAwaiter().GetResult().Content);
        WorkerFrame.ReadAsync(channel, FrameType.Pdf, default).GetAwaiter().GetResult();
        Serve(behaviour, channel, request);

        // The parent must not depend on this program ending.
        Thread.Sleep(Timeout.Infinite);
        return 0;
    }

    private static void Serve(Behaviour behaviour, Stream channel, WorkerRequest request)
    {
        switch (behaviour)
        {
            case Behaviour.SendsGarbage:
                Send(channel, Garbage());
                break;

            case Behaviour.ClaimsAHugeReply:
                Send(channel, Header(FrameType.Reply, int.MaxValue));
                break;

            case Behaviour.CutsTheReplyShort:
                // A text that claims more characters than the frame has.
                SendReply(channel, [.. BitConverter.GetBytes((int)PrintStatus.Ok), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(int.MaxValue)]);
                break;

            case Behaviour.LeavesBytesOver:
                SendReply(channel, [.. Reply(request, (int)PrintStatus.Ok, 1, null, null), 0]);
                break;

            case Behaviour.HasAnUndefinedStatus:
                SendReply(channel, Reply(request, 12345, 0, "message", null));
                break;

            case Behaviour.SaysWorkerUnavailable:
                SendReply(channel, Reply(request, (int)PrintStatus.WorkerUnavailable, 0, "message", null));
                break;

            case Behaviour.SaysWorkerFailed:
                SendReply(channel, Reply(request, (int)PrintStatus.WorkerFailed, 0, "message", null));
                break;

            case Behaviour.SaysTimedOut:
                SendReply(channel, Reply(request, (int)PrintStatus.TimedOut, 0, "message", null));
                break;

            case Behaviour.HasNegativePages:
                SendReply(channel, Reply(request, (int)PrintStatus.Ok, -1, null, null));
                break;

            case Behaviour.HasTooManyPages:
                SendReply(channel, Reply(request, (int)PrintStatus.Ok, request.Options.MaxPagesPerJob + 1, null, null));
                break;

            case Behaviour.HasPagesAfterAFailure:
                SendReply(channel, Reply(request, (int)PrintStatus.UnknownError, 1, null, null));
                break;

            case Behaviour.HasNoPagesAfterASuccess:
                SendReply(channel, Reply(request, (int)PrintStatus.Ok, 0, null, null));
                break;

            case Behaviour.SendsHostileEvents:
                SendHostile(channel, request.Options.DocumentName!);
                break;

            case Behaviour.SendsAnEventAfterTheReply:
                byte[] late = HostileEvents.Painted();
                byte[] reply = Reply(request, (int)PrintStatus.UnknownError, 0, null, null);
                Send(channel, [.. Header(FrameType.Reply, reply.Length), .. reply, .. Header(FrameType.Event, late.Length), .. late]);
                break;

            case Behaviour.SendsPagesWithoutEnd:
                // Every one of them is an event a job can have. The channel is always full, so this waits for the parent.
                byte[] page = HostileEvents.Painted();
                while (true)
                {
                    Send(channel, [.. Header(FrameType.Event, page.Length), .. page]);
                }

            case Behaviour.ClaimsAJob:
                // The one with the document name in the password, whoever it belongs to, or any number when there is no queue.
                // "Pages" says what comes after it.
                uint job = PrintQueue.List(request.Options.PrinterName, out _)?.Last(queued => queued.Document == request.Options.Password).Id ?? 1;
                byte[] claim = [.. Header(FrameType.Claim, sizeof(uint)), .. BitConverter.GetBytes(job)];
                Send(channel, claim);
                switch (request.Options.Pages)
                {
                    case "answer":
                        SendReply(channel, Reply(request, (int)PrintStatus.UnknownError, 0, null, "answered"));
                        break;

                    case "claim again":
                        Send(channel, claim);
                        break;

                    default:
                        Environment.Exit(ExitCode);
                        break;
                }

                break;

            case Behaviour.AnswersWithTheMarker:
                SendReply(channel, Reply(request, (int)PrintStatus.UnknownError, 0, HostileEvents.Marker, HostileEvents.Marker));
                break;

            case Behaviour.SendsLongTexts:
                // Together they fit into the frame; the first is over its own limit.
                SendReply(channel, Reply(request, (int)PrintStatus.UnknownError, 0, new string('m', WorkerReply.LongestMessage + 1000), "details"));
                break;

            case Behaviour.SendsControlCharacters:
                SendReply(channel, Reply(request, (int)PrintStatus.UnknownError, 0, "one\r\ntwo\u001b[2J\u0000\u0085\u2028three\t", "a\r\n\tb\u001b[31m\u0007\u0000c"));
                break;

            case Behaviour.ExitsWithACode:
                Environment.Exit(ExitCode);
                break;

            case Behaviour.Crashes:
                // An address no process can use. .NET cannot catch this one.
                Marshal.WriteByte(unchecked((nint)0x0001_0000), 1);
                break;

            case Behaviour.CrashesInNativeCode:
                RtlFillMemory(unchecked((nint)0x0001_0000), 16, 1);
                break;

            case Behaviour.DescribesItself:
                using (var self = Process.GetCurrentProcess())
                {
                    string[] facts =
                    [
                        RuntimeInformation.ProcessArchitecture.ToString(),
                        Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
                        Environment.CurrentDirectory,
                        Environment.CommandLine,
                        request.UICulture,
                        request.Culture,
                        RuntimeInformation.FrameworkDescription,
                        request.Wanted.ToString(),
                    ];
                    SendReply(channel, Reply(request, (int)PrintStatus.UnknownError, 0, null, string.Join('\n', facts)));
                }

                break;
        }
    }

    /// <summary>Sends the case of <see cref="HostileEvents"/> with this name, with the marker in the other texts.</summary>
    private static void SendHostile(Stream channel, string name)
    {
        if (HostileEvents.Events.TryGetValue(name, out byte[][]? events))
        {
            Array.ForEach(events, content => Send(channel, [.. Header(FrameType.Event, content.Length), .. content]));
            return;
        }

        (PrintStatus status, int pages, JobRecord record) = HostileEvents.Records[name];
        var reply = new ContentWriter();
        reply.Write((int)status);
        reply.Write(pages);
        reply.Write(HostileEvents.Marker);
        reply.Write(HostileEvents.Marker);
        Array.ForEach([record.PageCount, record.PagesAsCommands, record.PagesAsPictures, (int)record.CopiesMadeBy, record.FailedPage, record.ErrorCode], reply.Write);
        reply.Write(record.FailureType);
        SendReply(channel, reply.Content.ToArray());
    }

    private static byte[] Garbage() => Enumerable.Range(0, 5000).Select(i => (byte)(200 + (i % 50))).ToArray();

    private static byte[] Header(FrameType type, int length) => [(byte)type, .. BitConverter.GetBytes(length)];

    /// <summary>A reply with these values and, when it is asked for, a record that fits a failure.</summary>
    private static byte[] Reply(WorkerRequest request, int status, int pages, string? message, string? details)
    {
        var content = new ContentWriter();
        content.Write(status);
        content.Write(pages);
        content.Write(message);
        content.Write(details);
        if (request.Wanted.HasFlag(WantedEvents.Record))
        {
            Array.ForEach([JobReport.Unknown, 0, 0, 0, 0, 0], content.Write);
            content.Write(string.Empty);
        }

        return content.Content.ToArray();
    }

    private static void SendReply(Stream channel, byte[] content) => Send(channel, [.. Header(FrameType.Reply, content.Length), .. content]);

    private static void Send(Stream channel, byte[] bytes) => channel.Write(bytes);

    [DllImport("ntdll.dll")]
    private static extern void RtlFillMemory(nint destination, nuint length, byte fill);

    /// <summary>An engine that takes memory until it gets no more, as a PDF made for that would.</summary>
    private sealed class HungryEngine(bool managed) : IPdfEngine
    {
        public PdfLoadStatus TryLoad(byte[] pdf, string? password, out IPdfDocument? document)
        {
            document = null;
            var taken = new List<byte[]>();
            while (managed)
            {
                byte[] block = new byte[1024 * 1024];
                Array.Fill(block, (byte)1);
                taken.Add(block);
            }

            unsafe
            {
                while (true)
                {
                    new Span<byte>(NativeMemory.Alloc(1024 * 1024), 1024 * 1024).Fill(1);
                }
            }
        }
    }
}

/// <summary>
/// The real print job with a pause after its first page, to cancel it between two pages at a moment that is certain. It
/// sets the event that the document name names, and goes on when the job is cancelled or when the event with "-go" after
/// that name is set.
/// </summary>
internal static class PausingJob
{
    internal static readonly PrintJobRunner Runner = Pausing(PdfPrinter.RealJob);

    internal static PrintJobRunner OfWorker(Action<uint> claim) => Pausing(PdfPrinter.RealJobOfWorker(claim));

    private static PrintJobRunner Pausing(PrintJobRunner real) => (doc, pages, settings, documentName, scale, token, report) =>
        real(new PausingDocument(doc, documentName, token), pages, settings, documentName, scale, token, report);

    private sealed class PausingDocument(IPdfDocument document, string eventName, CancellationToken token) : IPdfDocument
    {
        private bool _paused;

        public int PageCount => document.PageCount;

        public void ReportTo(JobReport report) => document.ReportTo(report);

        public SizeF GetPageSizePoints(int pageIndex) => document.GetPageSizePoints(pageIndex);

        public void PlanToDraw(IReadOnlyList<int> pageIndexes) => document.PlanToDraw(pageIndexes);

        public void RenderToDeviceContext(int pageIndex, IntPtr hdc, Rectangle destinationPixels, bool forPrinting, int quarterTurns)
        {
            document.RenderToDeviceContext(pageIndex, hdc, destinationPixels, forPrinting, quarterTurns);
            if (!_paused)
            {
                _paused = true;
                using EventWaitHandle reached = EventWaitHandle.OpenExisting(eventName);
                reached.Set();
                using EventWaitHandle go = EventWaitHandle.OpenExisting(eventName + "-go");
                WaitHandle.WaitAny([token.WaitHandle, go], TimeSpan.FromSeconds(60));
            }
        }

        public Bitmap RenderToBitmap(int pageIndex, int dpi, int quarterTurns) => document.RenderToBitmap(pageIndex, dpi, quarterTurns);

        public Bitmap RenderRegion(int pageIndex, Size pagePixels, Rectangle region, int quarterTurns) => document.RenderRegion(pageIndex, pagePixels, region, quarterTurns);

        // Disposed by the caller, who opened it.
        public void Dispose()
        {
        }
    }
}

/// <summary>
/// The real print job for a test of several at once. It waits for the others before it starts and again in its last page,
/// and it writes the number it names into a file next to its output file, whose name also names its three events.
/// </summary>
internal static class ClaimingJob
{
    internal const string Ready = "-ready";
    internal const string Start = "-start";
    internal const string Printing = "-printing";
    internal const string Finish = "-finish";
    internal const string Claim = ".claim";

    internal static PrintJobRunner OfWorker(Action<uint> claim) => (doc, pages, settings, documentName, scale, token, report) =>
    {
        string file = settings.PrintFileName;
        string name = Path.GetFileNameWithoutExtension(file);
        Pass(name + Ready, Path.GetFileName(Path.GetDirectoryName(file)) + Start);
        PrintJobRunner real = PdfPrinter.RealJobOfWorker(number =>
        {
            File.WriteAllText(file + Claim, number.ToString(CultureInfo.InvariantCulture));
            claim(number);
        });
        return real(new WaitingDocument(doc, name, Path.GetFileName(Path.GetDirectoryName(file))!), pages, settings, documentName, scale, token, report);
    };

    /// <summary>Says that this job is so far, and waits until all may go on.</summary>
    private static void Pass(string reached, string goOn)
    {
        using EventWaitHandle here = EventWaitHandle.OpenExisting(reached);
        using EventWaitHandle go = EventWaitHandle.OpenExisting(goOn);
        here.Set();
        go.WaitOne(TimeSpan.FromMinutes(1));
    }

    private sealed class WaitingDocument(IPdfDocument document, string name, string group) : IPdfDocument
    {
        public int PageCount => document.PageCount;

        public void ReportTo(JobReport report) => document.ReportTo(report);

        public SizeF GetPageSizePoints(int pageIndex) => document.GetPageSizePoints(pageIndex);

        public void PlanToDraw(IReadOnlyList<int> pageIndexes) => document.PlanToDraw(pageIndexes);

        public void RenderToDeviceContext(int pageIndex, IntPtr hdc, Rectangle destinationPixels, bool forPrinting, int quarterTurns)
        {
            document.RenderToDeviceContext(pageIndex, hdc, destinationPixels, forPrinting, quarterTurns);
            if (pageIndex == PageCount - 1)
            {
                Pass(name + Printing, group + Finish);
            }
        }

        public Bitmap RenderToBitmap(int pageIndex, int dpi, int quarterTurns) => document.RenderToBitmap(pageIndex, dpi, quarterTurns);

        public Bitmap RenderRegion(int pageIndex, Size pagePixels, Rectangle region, int quarterTurns) => document.RenderRegion(pageIndex, pagePixels, region, quarterTurns);

        // Disposed by the caller, who opened it.
        public void Dispose()
        {
        }
    }
}
