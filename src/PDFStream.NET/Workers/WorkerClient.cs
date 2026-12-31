using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Printing;

namespace PDFStream.NET.Workers;

/// <summary>
/// The side of the program that prints: starts a worker process for one job, gives it the job, and waits for the result.
/// Whatever the process does, the call ends with a result, and the process is gone by then.
/// </summary>
/// <remarks>
/// <para>
/// The calling thread does the waiting itself, for four things at once: the channel, the end of the process, the
/// cancellation token and the time limit. Only reading and writing go on elsewhere, and nothing there ever needs the
/// calling thread or its synchronisation context, so waiting cannot block what it waits for.
/// </para>
/// <para>
/// The events are raised on the calling thread too, as in every print call: those of the worker as soon as they arrive, and
/// each one before the next is read. So a slow listener slows down the job, as it does without a worker.
/// </para>
/// </remarks>
internal sealed class WorkerClient : IDisposable
{
    /// <summary>
    /// How long to wait for the rest of what a process wrote before it ended. It is there already and only has to be read.
    /// </summary>
    private static readonly TimeSpan RestLimit = TimeSpan.FromSeconds(5);

    private readonly NamedPipeServerStream _channel;
    private readonly WorkerProcess _process;
    private readonly WorkerTiming _timing;
    private readonly JobReport? _report;
    private readonly CancellationTokenSource _stop = new();
    private readonly ManualResetEvent _cancelled = new(false);
    private readonly CancellationTokenRegistration _cancellation;
    private readonly List<Task> _tasks = [];
    private readonly long _started;
    private volatile bool _isConnected;
    private TimeSpan? _start;
    private WorkerOutcome _outcome = WorkerOutcome.JobNotSent;
    private uint? _claimed;
    private PrintJobEnd _printJob;

    private WorkerClient(NamedPipeServerStream channel, WorkerProcess process, WorkerTiming timing, CancellationToken cancellationToken, JobReport? report, long started)
    {
        _started = started;
        _channel = channel;
        _process = process;
        _timing = timing;
        _report = report;

        // An event of its own, because the wait handle of a token throws once its source is disposed. Printing in this
        // process does not mind that either.
        _cancellation = cancellationToken.UnsafeRegister(static cancelled => ((ManualResetEvent)cancelled!).Set(), _cancelled);
    }

    private enum Signal
    {
        /// <summary>What was waited for is there, or failed.</summary>
        Done,

        /// <summary>The process ended without it.</summary>
        ProcessEnded,

        /// <summary>The token was cancelled.</summary>
        Cancelled,

        /// <summary>The time is up.</summary>
        TimeUp,
    }

    /// <summary>Whether this program can start a worker with these options, before the PDF is read.</summary>
    /// <param name="options">The options.</param>
    /// <param name="command">The program to start, when it can.</param>
    /// <param name="report">The report of the job, or <see langword="null"/>.</param>
    /// <returns><see langword="null"/>, or why it cannot.</returns>
    internal static PrintResult? Check(PrintWorkerOptions options, out WorkerCommand? command, JobReport? report)
    {
        command = null;
        try
        {
            // Windows gives a new process the account of this process, not the one the thread impersonates.
            using WindowsIdentity? impersonated = WindowsIdentity.GetCurrent(ifImpersonating: true);
            if (impersonated is not null)
            {
                return PrintResult.Failure(
                    PrintStatus.WorkerUnavailable,
                    Messages.WorkerImpersonation(),
                    details: "The calling thread impersonates another account, and a worker process would run as the account of this process.");
            }
        }
        catch (Exception ex)
        {
            // It is not known as whom the job would print, so it does not.
            report?.FailedWith(ex);
            return PrintResult.Failure(PrintStatus.WorkerUnavailable, details: TechnicalDetails.Of(ex));
        }

        return WorkerCommand.Find(options.ExecutablePath, AppContext.BaseDirectory, HostProgram.Current, out command);
    }

    /// <summary>Prints a PDF in a new worker process.</summary>
    /// <param name="command">The program to start.</param>
    /// <param name="pdf">The PDF; not empty.</param>
    /// <param name="options">The options, already checked, with <see cref="PrintOptions.Worker"/> set.</param>
    /// <param name="timing">The time limits that are not options.</param>
    /// <param name="cancellationToken">Cancels the job.</param>
    /// <param name="report">The report of the job, or <see langword="null"/>.</param>
    internal static PrintResult Print(WorkerCommand command, byte[] pdf, PrintOptions options, WorkerTiming timing, CancellationToken cancellationToken, JobReport? report)
    {
        // Set as soon as the worker can have had the job, because from then on pages can have been printed.
        bool sent = false;
        try
        {
            var events = new WorkerEvents.Receiver(report, options.MaxPagesPerJob);
            ReadOnlyMemory<byte> request = WorkerRequest.Of(options, events.Wanted).Write();
            if (request.Length > WorkerFrame.LongestContent(FrameType.Request))
            {
                return PrintResult.Failure(PrintStatus.WorkerUnavailable, details: $"The texts of the print options need {request.Length} bytes, more than a worker takes.");
            }

            string name = "PDFStream.NET-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            using var channel = new NamedPipeServerStream(
                name,
                PipeDirection.InOut,
                maxNumberOfServerInstances: 1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                inBufferSize: 64 * 1024,
                outBufferSize: 64 * 1024);

            PrintWorkerOptions worker = options.Worker!;
            long started = Stopwatch.GetTimestamp();
            DateTime startedAt = DateTime.UtcNow;
            using WorkerProcess? process = WorkerProcess.Start(command, name, worker.MemoryLimitBytes, timing.Created, report, out WindowsCallFailure failure);
            if (process is null)
            {
                report?.WindowsCallFailed(failure);
                report?.FailedWith(failure.ErrorCode);
                return PrintResult.Failure(
                    PrintStatus.WorkerUnavailable,
                    details: TechnicalDetails.OfWin32Error(failure.Call, failure.ErrorCode) ?? $"{failure.Call} failed.");
            }

            using var client = new WorkerClient(channel, process, timing, cancellationToken, report, started);
            PrintResult? refused = client.Meet();
            if (refused is not null)
            {
                return refused;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return PrintResult.Failure(PrintStatus.Cancelled);
            }

            sent = true;
            timing.Sending?.Invoke();
            PrintResult result;
            try
            {
                result = client.Run(request, pdf, worker.Timeout, options.MaxPagesPerJob, events);
            }
            catch (Exception ex)
            {
                report?.FailedWith(ex);
                result = PrintResult.Failure(PrintStatus.WorkerFailed, details: TechnicalDetails.Of(ex));
            }

            return client.TidyUp(result, options, startedAt);
        }
        catch (Exception ex)
        {
            report?.FailedWith(ex);
            return PrintResult.Failure(sent ? PrintStatus.WorkerFailed : PrintStatus.WorkerUnavailable, details: TechnicalDetails.Of(ex));
        }
    }

    /// <summary>
    /// Ends the process, and then what still reads or writes here. The PDF belongs to the caller, so nothing may use it
    /// later. What there is to say about the process goes into the report.
    /// </summary>
    public void Dispose()
    {
        _cancellation.Dispose();
        _process.End();
        _stop.Cancel();
        _channel.Dispose();
        try
        {
            Task.WaitAll([.. _tasks], RestLimit);
        }
        catch (AggregateException)
        {
            // They were stopped, so most of them failed. The result does not depend on them any more.
        }

        // Waiting gave them wait handles, which are closed here and not left to the finalizer.
        foreach (Task task in _tasks.Where(task => task.IsCompleted))
        {
            task.Dispose();
        }

        _cancelled.Dispose();
        _stop.Dispose();
        if (_report is not null)
        {
            _report.Worker = new WorkerEnd(_outcome, _process.ExitCode, _start, _process.PeakMemory, _printJob);
        }
    }

    /// <summary>Waits until the worker is there and speaks the same protocol.</summary>
    /// <returns><see langword="null"/>, or why the job cannot be sent.</returns>
    private PrintResult? Meet()
    {
        Task<int> hello = Track(ReceiveHelloAsync());
        switch (Wait(hello, DeadlineAfter(_timing.StartLimit)))
        {
            case Signal.Cancelled:
                // Nothing was sent, so it is as if the call had been cancelled before it started the process.
                return PrintResult.Failure(PrintStatus.Cancelled);

            case Signal.ProcessEnded:
                return PrintResult.Failure(PrintStatus.WorkerUnavailable, details: $"The worker process {DescribeEnd()} before it was ready for the job.");

            case Signal.TimeUp:
                return PrintResult.Failure(
                    PrintStatus.WorkerUnavailable,
                    details: $"The worker process was not ready for the job after {Seconds(_timing.StartLimit)} seconds and was ended. Check that the program calls {nameof(PdfPrintWorker)}.{nameof(PdfPrintWorker.TryRun)} before anything else.");
        }

        if (hello.IsFaulted)
        {
            return PrintResult.Failure(PrintStatus.WorkerUnavailable, details: DescribeFailure(hello.Exception!.InnerException!, "before it was ready for the job"));
        }

        _start = Stopwatch.GetElapsedTime(_started);
        return hello.Result == WorkerHost.ProtocolVersion
            ? null
            : PrintResult.Failure(
                PrintStatus.WorkerUnavailable,
                Messages.WorkerVersionMismatch(),
                details: $"The worker uses version {hello.Result} of the protocol, and this program version {WorkerHost.ProtocolVersion}.");
    }

    /// <summary>Sends the job, raises the events the worker sends, and waits for the result.</summary>
    private PrintResult Run(ReadOnlyMemory<byte> request, byte[] pdf, TimeSpan timeout, int maxPages, WorkerEvents.Receiver events)
    {
        // Until the worker says what it did, nobody knows.
        _outcome = WorkerOutcome.Failed;
        if (_report is not null)
        {
            _report.PagesAsCommands = JobReport.Unknown;
            _report.PagesAsPictures = JobReport.Unknown;
        }

        long deadline = timeout == TimeSpan.Zero ? long.MaxValue : DeadlineAfter(timeout);
        Task sending = Track(SendAsync(request, pdf));

        bool cancelled = false;
        PrintResult? timeUp = null;
        long restDeadline = 0;
        Task<WorkerFrame> next = ReceiveAsync();
        while (true)
        {
            // When events come faster than they are raised, the next one can be there every time, and it wins below. So these
            // two are looked at first.
            Signal signal =
                timeUp is not null ? (Environment.TickCount64 >= restDeadline ? Signal.TimeUp : Wait(next, restDeadline, watchCancellation: false))
                : !cancelled && _cancelled.WaitOne(0) ? Signal.Cancelled
                : Environment.TickCount64 >= deadline ? Signal.TimeUp
                : Wait(next, deadline, watchCancellation: !cancelled);

            if (timeUp is not null && (signal != Signal.Done || next.IsFaulted))
            {
                return timeUp;
            }

            switch (signal)
            {
                case Signal.Cancelled:
                    // The worker finishes its page and reports how many it printed, as a job in this process would.
                    cancelled = true;
                    deadline = Math.Min(deadline, DeadlineAfter(_timing.CancelGrace));
                    Track(CancelAsync(sending));
                    continue;

                case Signal.ProcessEnded:
                    return PrintResult.Failure(PrintStatus.WorkerFailed, details: $"The worker process {DescribeEnd()} before it sent a result.");

                case Signal.TimeUp:
                    // What the worker wrote before its end is still in the channel: the last events, or even the result. There
                    // is one time limit for all of it, because a slow listener can need long for a full channel.
                    timeUp = TimeUp(cancelled, timeout);
                    _outcome = cancelled ? WorkerOutcome.EndedAfterCancel : WorkerOutcome.TimedOut;
                    _process.End();
                    restDeadline = DeadlineAfter(RestLimit);
                    continue;
            }

            if (next.IsFaulted)
            {
                return PrintResult.Failure(PrintStatus.WorkerFailed, details: DescribeFailure(next.Exception!.InnerException!, "before it sent a result"));
            }

            WorkerFrame frame = next.Result;
            try
            {
                if (frame.Type == FrameType.Event)
                {
                    events.Raise(frame.Content);
                    Untrack(next);
                    next = ReceiveAsync();
                    continue;
                }

                if (frame.Type == FrameType.Claim)
                {
                    // Only the number is taken; whether it is the right one is looked at if it is ever needed.
                    var claim = new ContentReader(frame.Content);
                    uint number = unchecked((uint)claim.ReadInt32());
                    claim.ExpectEnd();
                    if (_claimed is not null)
                    {
                        throw new WorkerProtocolException("It named its print job a second time.");
                    }

                    _claimed = number;
                    Untrack(next);
                    next = ReceiveAsync();
                    continue;
                }

                PrintResult result = WorkerReply.Read(frame.Content, maxPages, events.Wanted.HasFlag(WantedEvents.Record), out JobRecord? record);
                if (_report is not null && record is { } job)
                {
                    _report.Record = job;
                }

                _outcome = WorkerOutcome.Answered;
                _process.Exited.WaitOne(_timing.ExitGrace);
                return result;
            }
            catch (WorkerProtocolException ex)
            {
                return timeUp ?? PrintResult.Failure(PrintStatus.WorkerFailed, details: DescribeFailure(ex, "before it sent a result"));
            }
        }
    }

    /// <summary>
    /// Removes the print job of a worker that ended without a result, and adds to the result what became of it. After a
    /// result there is nothing to do: the worker then ended its job itself.
    /// </summary>
    private PrintResult TidyUp(PrintResult result, PrintOptions options, DateTime startedAt)
    {
        if (_outcome == WorkerOutcome.Answered)
        {
            return result;
        }

        // First of all the process has to be gone: as long as it runs, it prints.
        _process.End();
        UnfinishedJob job = UnfinishedJob.Remove(options.PrinterName, PrintJob.NameInQueue(options.DocumentName), _claimed, startedAt, _timing.RemovalLimit);
        _printJob = job.Outcome;
        if (job.Failure is { } failure)
        {
            _report?.WindowsCallFailed(failure);
        }

        return PrintResult.Failure(result.Status, result.Message, result.PagesPrinted, result.Details is null ? job.Details : $"{result.Details.TrimEnd('.')}. {job.Details}");
    }

    /// <summary>The result of a job that was ended because its time was up, or because it did not stop when it was cancelled.</summary>
    private PrintResult TimeUp(bool cancelled, TimeSpan timeout) =>
        cancelled
            ? PrintResult.Failure(
                PrintStatus.Cancelled,
                Messages.CancelledWorkerEnded(),
                details: $"The worker process did not finish its page within {Seconds(_timing.CancelGrace)} seconds after the cancellation, or before the time limit of the job, and was ended.")
            : PrintResult.Failure(
                PrintStatus.TimedOut,
                details: $"The job took longer than {Seconds(timeout)} seconds ({nameof(PrintWorkerOptions)}.{nameof(PrintWorkerOptions.Timeout)}), and the worker process was ended.");

    private Task<WorkerFrame> ReceiveAsync() => Track(WorkerFrame.ReadAsync(_channel, FrameType.Reply, _stop.Token, FrameType.Event, FrameType.Claim));

    /// <summary>
    /// Waits for one task, the end of the process, the cancellation and the time, whichever comes first. A task that is
    /// done always wins: a worker that has sent its result ends right after it.
    /// </summary>
    private Signal Wait(Task task, long deadline, bool watchCancellation = true)
    {
        WaitHandle done = ((IAsyncResult)task).AsyncWaitHandle;
        WaitHandle[] handles = watchCancellation ? [done, _process.Exited, _cancelled] : [done, _process.Exited];

        while (true)
        {
            // A single wait cannot be longer than the largest int, some 24 days.
            long left = deadline == long.MaxValue ? Timeout.Infinite : Math.Clamp(deadline - Environment.TickCount64, 0, int.MaxValue);
            switch (WaitHandle.WaitAny(handles, (int)left))
            {
                case 0:
                    return Signal.Done;

                case 1:
                    // The last words of the process can still be in the channel.
                    return _isConnected && done.WaitOne(RestLimit) ? Signal.Done : Signal.ProcessEnded;

                case 2:
                    return Signal.Cancelled;
            }

            if (Environment.TickCount64 >= deadline)
            {
                return Signal.TimeUp;
            }
        }
    }

    private async Task<int> ReceiveHelloAsync()
    {
        await _channel.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
        _isConnected = true;

        // The name of the channel is on the command line of the worker, which other programs of this account can read.
        if (!WorkerNative.GetNamedPipeClientProcessId(_channel.SafePipeHandle, out uint client))
        {
            throw new WindowsCallException(new WindowsCallFailure(nameof(WorkerNative.GetNamedPipeClientProcessId), Marshal.GetLastPInvokeError()));
        }

        if (client != (uint)_process.Id)
        {
            throw new WorkerProtocolException($"Process {client} connected to the channel, not the worker process {_process.Id}.");
        }

        WorkerFrame hello = await WorkerFrame.ReadAsync(_channel, FrameType.Hello, _stop.Token).ConfigureAwait(false);
        return new ContentReader(hello.Content).ReadInt32();
    }

    private async Task SendAsync(ReadOnlyMemory<byte> request, byte[] pdf)
    {
        await WorkerFrame.WriteAsync(_channel, FrameType.Request, request, _stop.Token).ConfigureAwait(false);
        await WorkerFrame.WriteAsync(_channel, FrameType.Pdf, pdf, _stop.Token).ConfigureAwait(false);
    }

    /// <summary>Tells the worker to stop, once it has the whole job: a frame cannot start in the middle of another one.</summary>
    private async Task CancelAsync(Task sending)
    {
        await sending.ConfigureAwait(false);
        await WorkerFrame.WriteAsync(_channel, FrameType.Cancel, ReadOnlyMemory<byte>.Empty, _stop.Token).ConfigureAwait(false);
    }

    private T Track<T>(T task)
        where T : Task
    {
        _tasks.Add(task);
        return task;
    }

    /// <summary>Forgets a task that is done, of which a job can have as many as it has events.</summary>
    private void Untrack(Task task)
    {
        _tasks.Remove(task);
        task.Dispose();
    }

    /// <summary>Describes a failed exchange, with the exit code when the process ended as well: that is then the real cause.</summary>
    private string DescribeFailure(Exception exception, string when)
    {
        if (exception is WindowsCallException windows)
        {
            _report?.WindowsCallFailed(windows.Failure);
            _report?.FailedWith(windows.Failure.ErrorCode);
            return TechnicalDetails.OfWin32Error(windows.Failure.Call, windows.Failure.ErrorCode) ?? exception.Message;
        }

        if (exception is WorkerProtocolException)
        {
            _report?.FailedWith(exception);
            return $"The worker process sent something that is not allowed. {exception.Message}";
        }

        // The channel closes a moment before a process that ends is gone. Which of the two is noticed first must not change
        // what is reported, so the end of the channel is the cause only when the process goes on.
        if (_process.Exited.WaitOne(RestLimit))
        {
            return $"The worker process {DescribeEnd()} {when}.";
        }

        _report?.FailedWith(exception);
        return $"The worker process closed the channel {when}. {TechnicalDetails.Of(exception)}";
    }

    private string DescribeEnd() =>
        string.Create(CultureInfo.InvariantCulture, $"ended with exit code {_process.ExitCode} (0x{_process.ExitCode:X8})");

    private static long DeadlineAfter(TimeSpan time)
    {
        // A time that is longer than the clock can count is no limit.
        double end = Environment.TickCount64 + time.TotalMilliseconds;
        return end >= long.MaxValue ? long.MaxValue : (long)Math.Ceiling(end);
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Brings a failed Windows call from the task that made it to the thread that reports it.</summary>
    private sealed class WindowsCallException(WindowsCallFailure failure) : Exception($"{failure.Call} failed.")
    {
        public WindowsCallFailure Failure { get; } = failure;
    }
}
