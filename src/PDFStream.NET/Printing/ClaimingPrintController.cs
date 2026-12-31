using System.Drawing.Printing;
using System.Security.Principal;
using PDFStream.NET.Diagnostics;

namespace PDFStream.NET.Printing;

/// <summary>
/// Prints exactly as <see cref="StandardPrintController"/> does, and finds out the number of the job in the print queue.
/// Only a worker process uses it: if the process ends in the middle of the job, the program that started it can remove
/// what is left of the job, and needs its number for that.
/// </summary>
/// <remarks>
/// Windows gives the number to the caller of StartDoc, which is .NET, and .NET does not pass it on. So the queue is listed
/// just before the job starts and just after. The number is only told when it is certain; whatever goes wrong here, the
/// job prints as it would have.
/// </remarks>
/// <param name="claim">Is told the number of the job, before its first page. Not called when it is not certain.</param>
/// <param name="report">The report of the job, or <see langword="null"/>.</param>
/// <param name="list">Lists the jobs of a printer (replaceable for tests).</param>
internal sealed class ClaimingPrintController(Action<uint> claim, JobReport? report, PrintQueueLister list) : StandardPrintController
{
    /// <summary>
    /// The names Windows can show for the account of this process in a print queue, which leaves the domain out. An
    /// account of the system has two: what it is called, and the name of the computer.
    /// </summary>
    internal static IReadOnlyCollection<string> AccountNames()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase) { identity.Name[(identity.Name.LastIndexOf('\\') + 1)..], Environment.UserName };
    }

    /// <summary>The job that is in the second list only and is this one, when there is exactly one.</summary>
    /// <param name="before">The queue before the job started.</param>
    /// <param name="after">The queue afterwards.</param>
    /// <param name="document">The name of the document.</param>
    /// <param name="accounts">The names of the account.</param>
    internal static uint? FindNew(IReadOnlyList<QueuedJob> before, IReadOnlyList<QueuedJob> after, string document, IReadOnlyCollection<string> accounts)
    {
        HashSet<uint> old = [.. before.Select(job => job.Id)];
        List<QueuedJob> found = [.. after.Where(job => !old.Contains(job.Id) && job.IsFromHere(document, accounts))];
        return found is [var only] ? only.Id : null;
    }

    /// <inheritdoc/>
    public override void OnStartPrint(PrintDocument document, PrintEventArgs e)
    {
        IReadOnlyList<QueuedJob>? before = List(document);
        base.OnStartPrint(document, e);
        if (before is null || e.Cancel || List(document) is not { } after)
        {
            return;
        }

        try
        {
            if (FindNew(before, after, document.DocumentName, AccountNames()) is { } job)
            {
                claim(job);
            }
        }
        catch (Exception)
        {
            // Then nobody knows the number, as when the queue cannot be listed.
        }
    }

    private IReadOnlyList<QueuedJob>? List(PrintDocument document)
    {
        try
        {
            IReadOnlyList<QueuedJob>? jobs = list(document.PrinterSettings.PrinterName, out WindowsCallFailure failure);
            if (jobs is null && failure.Call is not null)
            {
                report?.WindowsCallFailed(failure);
            }

            return jobs;
        }
        catch (Exception)
        {
            // For example no memory for the list under the memory limit of the worker.
            return null;
        }
    }
}
