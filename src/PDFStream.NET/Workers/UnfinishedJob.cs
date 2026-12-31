using System.Globalization;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Printing;

namespace PDFStream.NET.Workers;

/// <summary>
/// Removes what a worker process that ended without a result left in the print queue. Windows keeps such a job in some
/// cases (always when the worker was a 32-bit process on 64-bit Windows) and can print the part that is there much later,
/// perhaps after the document was printed again.
/// </summary>
/// <remarks>
/// The number of the job comes from the worker, which a hostile PDF may have taken over. So nothing is believed but the
/// number: the job is removed only when it looks in every respect like the one this program sent.
/// </remarks>
/// <param name="Outcome">What became of the job.</param>
/// <param name="Details">The same as a sentence for <see cref="PrintResult.Details"/>.</param>
/// <param name="Failure">The Windows function that failed, if one did.</param>
internal sealed record UnfinishedJob(PrintJobEnd Outcome, string Details, WindowsCallFailure? Failure = null)
{
    /// <summary>
    /// How far the time a job was submitted may lie outside the time the worker existed. For a printer of this PC both
    /// come from the same clock, so it only covers that the two are not read in the same way. For a printer of a print
    /// server the time is presumably that of the server's clock (this has not been tried). If the clocks are further
    /// apart than this, no job fits, and nothing is removed.
    /// </summary>
    internal static readonly TimeSpan ClockAllowance = TimeSpan.FromSeconds(2);

    /// <summary>Any of these says that the job is over, or soon will be.</summary>
    private const QueuedJobStatus Over = QueuedJobStatus.Deleting | QueuedJobStatus.Deleted | QueuedJobStatus.Printed | QueuedJobStatus.Complete;

    /// <summary>Removes the job, when it is the one of the worker and is not finished. Never throws.</summary>
    /// <param name="printer">The printer, as the options name it.</param>
    /// <param name="document">The name of the document as the worker had to use it.</param>
    /// <param name="claimed">The number the worker named, or <see langword="null"/>.</param>
    /// <param name="started">A moment just before the worker was started, in UTC.</param>
    /// <param name="limit">How long to wait for the print spooler. The caller of the print call waits as well.</param>
    internal static UnfinishedJob Remove(string printer, string document, uint? claimed, DateTime started, TimeSpan limit)
    {
        if (claimed is not { } id)
        {
            return new UnfinishedJob(PrintJobEnd.NotIdentified, "The worker process had not named a print job, so nothing was removed from the print queue.");
        }

        return WaitFor(() => Remove(printer, document, id, started), id, limit);
    }

    /// <summary>
    /// Does the removal on another thread and waits for it no longer than the limit. Never throws. It is apart from the
    /// removal itself so that a test can put work in its place that is certain not to end in time.
    /// </summary>
    /// <param name="removal">The work. When the time is up it goes on, and what it returns is not looked at any more.</param>
    /// <param name="id">The number of the job, for the details.</param>
    /// <param name="limit">How long to wait.</param>
    /// <returns>What the work returned, or <see cref="PrintJobEnd.NotRemoved"/> when it failed or took too long.</returns>
    internal static UnfinishedJob WaitFor(Func<UnfinishedJob> removal, uint id, TimeSpan limit)
    {
        try
        {
            // On a thread of its own, because a print server that is gone can keep it waiting for minutes.
            Task<UnfinishedJob> removing = Task.Factory.StartNew(
                removal,
                CancellationToken.None,
                TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach,
                TaskScheduler.Default);
            return removing.Wait(limit)
                ? removing.Result
                : new UnfinishedJob(PrintJobEnd.NotRemoved, string.Create(CultureInfo.InvariantCulture, $"Print job {id} may still be in the print queue: the print spooler did not answer within {limit.TotalSeconds:0.###} seconds."));
        }
        catch (Exception ex)
        {
            return new UnfinishedJob(PrintJobEnd.NotRemoved, $"Print job {id} could not be removed from the print queue. {TechnicalDetails.Of(ex)}");
        }
    }

    /// <summary>Whether a job is the one a worker was given.</summary>
    /// <param name="job">The job, as the queue describes it.</param>
    /// <param name="document">The name of the document.</param>
    /// <param name="accounts">The names of the account of this process.</param>
    /// <param name="started">A moment just before the worker was started, in UTC.</param>
    /// <param name="ended">A moment after it ended, in UTC.</param>
    internal static bool IsOfWorker(in QueuedJob job, string document, IReadOnlyCollection<string> accounts, DateTime started, DateTime ended) =>
        job.IsFromHere(document, accounts)
        && job.Submitted >= started - ClockAllowance
        && job.Submitted <= ended + ClockAllowance;

    /// <summary>
    /// Whether the program that prints a job never finished it, and it is not on its way out. A job can be printed and
    /// spooled at the same time, so <c>JOB_STATUS_PRINTING</c> changes nothing.
    /// </summary>
    internal static bool IsUnfinished(in QueuedJob job) =>
        string.IsNullOrEmpty(job.StatusText) && job.Status.HasFlag(QueuedJobStatus.Spooling) && (job.Status & Over) == 0;

    private static UnfinishedJob Remove(string printer, string document, uint id, DateTime started)
    {
        // Spaces around the name are ignored when the printer is looked for, too.
        using PrintQueue? queue = PrintQueue.Open(printer.Trim(), out WindowsCallFailure failure);
        if (queue is null)
        {
            return Failed(id, failure);
        }

        if (queue.Find(id, out failure) is not { } job)
        {
            return failure.ErrorCode == PrintQueue.NoSuchJob ? Gone(id) : Failed(id, failure);
        }

        if (!IsOfWorker(job, document, ClaimingPrintController.AccountNames(), started, DateTime.UtcNow))
        {
            return new UnfinishedJob(PrintJobEnd.NotIdentified, $"The worker process named print job {id}, which is not the job it was given, so nothing was removed from the print queue.");
        }

        if (!IsUnfinished(job))
        {
            return new UnfinishedJob(PrintJobEnd.AlreadyEnded, $"Windows had already ended print job {id} (status 0x{(uint)job.Status:X}), so it was left alone.");
        }

        if (!queue.Delete(id, out failure))
        {
            return failure.ErrorCode == PrintQueue.NoSuchJob ? Gone(id) : Failed(id, failure);
        }

        // Windows can accept the call and all the same not delete the job, so what counts is what the queue says now. The
        // page of JOB_INFO_1 says of a retained job (JOB_STATUS_RETAINED) that it cannot be deleted until it has printed.
        return queue.Find(id, out failure) switch
        {
            null when failure.ErrorCode != PrintQueue.NoSuchJob => Failed(id, failure),
            { } left when (left.Status & (QueuedJobStatus.Deleting | QueuedJobStatus.Deleted)) == 0 =>
                new UnfinishedJob(PrintJobEnd.NotRemoved, $"Print job {id} is still in the print queue (status 0x{(uint)left.Status:X}), although Windows accepted its deletion."),
            _ => new UnfinishedJob(PrintJobEnd.Removed, $"Its unfinished print job {id} was removed from the print queue."),
        };
    }

    private static UnfinishedJob Gone(uint id) =>
        new(PrintJobEnd.AlreadyEnded, $"Print job {id} was no longer in the print queue.");

    private static UnfinishedJob Failed(uint id, WindowsCallFailure failure) =>
        new(
            PrintJobEnd.NotRemoved,
            $"Print job {id} could not be removed from the print queue. {TechnicalDetails.OfWin32Error(failure.Call, failure.ErrorCode) ?? $"{failure.Call} failed"}.",
            failure);
}
