using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using PDFStream.NET.Printing;
using PDFStream.NET.TestWorker;
using PDFStream.NET.Tests.Fixtures;
using PDFStream.NET.Tests.Printing;
using Xunit;

namespace PDFStream.NET.Tests.Workers;

/// <summary>
/// Several workers that print at the same moment to one queue, as in a service. With the default document name the jobs
/// look alike, so a worker may be unable to say which one is its own, but it must never name another one. With a name of
/// its own for each job, every worker must name its job.
/// </summary>
/// <remarks>
/// Each job has another number of pages and waits in its last one. So the number of pages in the queue says whose job it
/// is, which the workers cannot see.
/// </remarks>
public sealed class JobsAtOnceTests
{
    private const int Jobs = 4;

    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(60);

    /// <param name="together">Whether the jobs also wait for each other just before they start, which is the hardest case.</param>
    /// <param name="ownNames">Whether each job has a document name of its own. If not, they all have the default one, and
    /// then hardly any job is named, so only the case with names is sure to look at the numbers.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void No_worker_names_the_job_of_another_one(bool together, bool ownNames)
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        string folder = Directory.CreateTempSubdirectory("PDFStream.NET-at-once-").FullName;
        string group = Path.GetFileName(folder);
        string[] files = [.. Enumerable.Range(1, Jobs).Select(pages => Path.Combine(folder, $"{group}-{pages}.pdf"))];
        string[] names = [.. files.Select(file => Path.GetFileNameWithoutExtension(file))];
        string?[] documents = [.. names.Select(name => ownNames ? name : null)];
        HashSet<uint> old = [.. WithNames(documents)];
        var events = new List<EventWaitHandle>();
        Dictionary<uint, uint> queue = [];
        HashSet<uint> own = [];
        EventWaitHandle Event(string name, bool set = false)
        {
            events.Add(new EventWaitHandle(set, EventResetMode.ManualReset, name));
            return events[^1];
        }

        try
        {
            using EventWaitHandle start = Event(group + ClaimingJob.Start, !together);
            using EventWaitHandle finish = Event(group + ClaimingJob.Finish);
            EventWaitHandle[] ready = [.. names.Select(name => Event(name + ClaimingJob.Ready))];
            EventWaitHandle[] printing = [.. names.Select(name => Event(name + ClaimingJob.Printing))];
            var results = new PrintResult[Jobs];
            Thread[] threads = [.. Enumerable.Range(0, Jobs).Select(i => new Thread(() => results[i] = Print(i + 1, files[i], documents[i])))];
            Array.ForEach(threads, thread => thread.Start());
            bool started = ready.All(reached => reached.WaitOne(Soon));
            start.Set();
            bool allPrinting = started && printing.All(reached => reached.WaitOne(Soon));
            queue = PagesInQueue();
            own = [.. WithNames(documents).Except(old)];
            uint?[] claims = [.. files.Select(file => File.Exists(file + ClaimingJob.Claim) ? uint.Parse(File.ReadAllText(file + ClaimingJob.Claim), CultureInfo.InvariantCulture) : (uint?)null)];
            finish.Set();
            Array.ForEach(threads, thread => thread.Join());

            Assert.All(results, result => Assert.True(result.Succeeded, $"{result.Status}: {result.Details}"));
            Assert.Equal(Enumerable.Range(1, Jobs), results.Select(result => result.PagesPrinted));
            Assert.True(allPrinting, "The jobs did not all get to their last page.");

            // Whether the files are there is not looked at: with several jobs at once, Microsoft Print to PDF can fail to
            // write one although the job ended well (0x88985006 in the PrintService log of Windows).
            uint[] claimed = [.. claims.OfType<uint>()];
            Assert.True(!ownNames || claimed.Length == Jobs, $"Only {claimed.Length} of {Jobs} workers named their job.");
            Assert.Equal(claimed.Distinct(), claimed);
            Assert.All(claims.Select((claim, index) => (Item: claim, Index: index)).Where(claim => claim.Item is not null), claim =>
                Assert.Equal((uint)claim.Index + 1, queue.GetValueOrDefault(claim.Item!.Value)));
        }
        finally
        {
            events.ForEach(item => item.Dispose());

            // Windows writes the files after the jobs have ended, and a job whose folder is gone by then would stay in the
            // queue with an error. Older jobs are not waited for.
            var clock = Stopwatch.StartNew();
            while (WithNames(documents).Any(own.Contains) && clock.Elapsed < Soon)
            {
                Thread.Sleep(100);
            }

            WorkerPrintTests.TryDelete(folder);
        }
    }

    private static PrintResult Print(int pages, string file, string? document) =>
        PdfPrinter.Print(FixtureFactory.CreatePdf(pages), new PrintOptions
        {
            PrinterName = TestPrinters.MicrosoftPrintToPdf,
            OutputFile = file,
            DocumentName = document,
            Worker = WorkerFixture.Options(Behaviour.WritesItsClaimDown, timeout: TimeSpan.FromMinutes(2)),
        });

    /// <summary>The jobs in the queue with one of these document names, <see langword="null"/> being the default one.</summary>
    private static IEnumerable<uint> WithNames(string?[] documents) =>
        PrintQueue.List(TestPrinters.MicrosoftPrintToPdf, out _)!.Where(job => documents.Select(PrintJob.NameInQueue).Contains(job.Document)).Select(job => job.Id);

    /// <summary>How many pages each job of the queue has so far, which the library does not look at, by its number.</summary>
    private static Dictionary<uint, uint> PagesInQueue()
    {
        Assert.True(OpenPrinter(TestPrinters.MicrosoftPrintToPdf, out IntPtr printer, IntPtr.Zero));
        const uint Size = 1024 * 1024;
        IntPtr buffer = Marshal.AllocHGlobal((nint)Size);
        try
        {
            Assert.True(EnumJobs(printer, 0, 1000, 1, buffer, Size, out _, out uint count));
            return Enumerable.Range(0, (int)count)
                .Select(i => Marshal.PtrToStructure<PrintQueue.JobInfo1>(buffer + (i * Marshal.SizeOf<PrintQueue.JobInfo1>())))
                .ToDictionary(job => job.JobId, job => job.TotalPages);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            ClosePrinter(printer);
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool OpenPrinter(string printer, out IntPtr handle, IntPtr defaults);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winspool.drv", ExactSpelling = true)]
    private static extern bool ClosePrinter(IntPtr printer);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winspool.drv", EntryPoint = "EnumJobsW", ExactSpelling = true, SetLastError = true)]
    private static extern bool EnumJobs(IntPtr printer, uint first, uint jobs, uint level, IntPtr buffer, uint size, out uint needed, out uint returned);
}
