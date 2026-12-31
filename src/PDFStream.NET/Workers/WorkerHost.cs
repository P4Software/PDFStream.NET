using System.Globalization;
using System.IO.Pipes;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;

namespace PDFStream.NET.Workers;

/// <summary>
/// The side of the worker process: gets one job over the channel, prints it with the same code as a job in the calling
/// program, sends the result, and is done.
/// </summary>
/// <remarks>
/// It raises no event itself. When somebody listens in the program that prints, what happens is sent there instead, over
/// the channel, and the events are raised there.
/// </remarks>
internal static class WorkerHost
{
    /// <summary>The version of what goes over the channel. It rises whenever a frame changes, so that two versions of the
    /// library never misread each other.</summary>
    internal const int ProtocolVersion = 3;

    /// <summary>The exit codes of a worker, for <see cref="PrintResult.Details"/> and the log of the program.</summary>
    internal const int Delivered = 0;

    /// <summary>The arguments after the marker are not those of a worker.</summary>
    internal const int BadArguments = 80;

    /// <summary>The job could not be received or its result not sent.</summary>
    internal const int ChannelFailed = 81;

    /// <summary>
    /// How long to try to connect. The channel is there before the process starts, so this only ends a worker whose parent
    /// is gone, or that a person started by hand.
    /// </summary>
    private const int ConnectLimitMilliseconds = 10_000;

    /// <summary>Runs one job. Never throws.</summary>
    /// <param name="args">The arguments of the program: the marker and the name of the channel.</param>
    /// <returns>The exit code.</returns>
    internal static int Run(string[] args) =>
        Run(args, new PdfiumEngine(), SystemPrinterCatalog.Instance, PdfPrinter.RealJobOfWorker);

    /// <summary>Runs one job with the engine, the printer list and the job replaceable (for tests).</summary>
    /// <param name="args">The arguments of the program: the marker and the name of the channel.</param>
    /// <param name="engine">The engine.</param>
    /// <param name="catalog">The printer list.</param>
    /// <param name="runner">Makes the job, given what to tell the number it has in the print queue.</param>
    internal static int Run(string[] args, IPdfEngine engine, IPrinterCatalog catalog, Func<Action<uint>, PrintJobRunner> runner)
    {
        if (args.Length != 2)
        {
            return BadArguments;
        }

        try
        {
            using var channel = new NamedPipeClientStream(".", args[1], PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            channel.Connect(ConnectLimitMilliseconds);

            // On a thread without a synchronisation context: a program can have set one before it called TryRun.
            Task.Run(() => RunAsync(channel, engine, catalog, runner)).GetAwaiter().GetResult();
            return Delivered;
        }
        catch (Exception)
        {
            // The parent notices the end of the process and says what happened. There is nobody else to tell.
            return ChannelFailed;
        }
    }

    private static async Task RunAsync(Stream channel, IPdfEngine engine, IPrinterCatalog catalog, Func<Action<uint>, PrintJobRunner> runner)
    {
        var hello = new ContentWriter();
        hello.Write(ProtocolVersion);
        await WorkerFrame.WriteAsync(channel, FrameType.Hello, hello.Content, CancellationToken.None).ConfigureAwait(false);

        WorkerFrame request = await WorkerFrame.ReadAsync(channel, FrameType.Request, CancellationToken.None).ConfigureAwait(false);
        PrintResult result;
        JobReport? report = null;

        // Written on the thread that prints and before the job goes on, like the events, so the parent has it when a page
        // ends this process. Without anybody who listens to events, it is all that is sent before the reply.
        PrintJobRunner print = runner(number => WorkerFrame.Write(channel, FrameType.Claim, BitConverter.GetBytes(number)));
        try
        {
            WorkerRequest job = WorkerRequest.Read(request.Content);
            if (job.Wanted.HasFlag(WantedEvents.Record))
            {
                // Only the parent knows the number of the job.
                report = new JobReport(0, new WorkerEvents.Sender(channel, job.Wanted));
            }

            byte[] pdf = (await WorkerFrame.ReadAsync(channel, FrameType.Pdf, CancellationToken.None).ConfigureAwait(false)).Content;

            using var cancellation = new CancellationTokenSource();
            using var done = new CancellationTokenSource();
            Task listening = ListenAsync(channel, cancellation, done.Token);
            result = Print(job, pdf, engine, catalog, print, cancellation.Token, report);
            done.Cancel();
            await listening.ConfigureAwait(false);
        }
        catch (OutOfMemoryException ex)
        {
            // The PDF does not fit into the memory this process may use. A job in the calling program says the same.
            report?.FailedWith(ex);
            result = PrintResult.Failure(PrintStatus.UnknownError, details: TechnicalDetails.Of(ex));
        }

        await WorkerFrame.WriteAsync(channel, FrameType.Reply, WorkerReply.Write(result, report?.Record), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Prints with the languages of the calling thread, which decide in which one the message is written.</summary>
    private static PrintResult Print(WorkerRequest job, byte[] pdf, IPdfEngine engine, IPrinterCatalog catalog, PrintJobRunner runner, CancellationToken cancellationToken, JobReport? report)
    {
        CultureInfo.CurrentUICulture = Culture(job.UICulture);
        CultureInfo.CurrentCulture = Culture(job.Culture);
        return PdfPrinter.PrintInWorker(pdf, job.Options, engine, catalog, runner, cancellationToken, report);
    }

    private static CultureInfo Culture(string name)
    {
        try
        {
            return CultureInfo.GetCultureInfo(name);
        }
        catch (CultureNotFoundException)
        {
            // A worker program can be published without cultures. The messages are then in English.
            return CultureInfo.InvariantCulture;
        }
    }

    /// <summary>
    /// Waits for the word to stop while the job runs. A channel that breaks means the same: nobody waits for the job.
    /// </summary>
    private static async Task ListenAsync(Stream channel, CancellationTokenSource cancellation, CancellationToken done)
    {
        try
        {
            await WorkerFrame.ReadAsync(channel, FrameType.Cancel, done).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or WorkerProtocolException or ObjectDisposedException)
        {
            // Falls through to the cancellation.
        }

        cancellation.Cancel();
    }
}
