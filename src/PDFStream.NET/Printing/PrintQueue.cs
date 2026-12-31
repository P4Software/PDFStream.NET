using System.Runtime.InteropServices;
using PDFStream.NET.Diagnostics;

namespace PDFStream.NET.Printing;

/// <summary>
/// The JOB_STATUS_* bits of a job in a print queue that the library looks at. Every other bit says something about the
/// printer that changes nothing here (it is offline, out of paper, and so on).
/// </summary>
[Flags]
internal enum QueuedJobStatus : uint
{
    /// <summary>JOB_STATUS_DELETING: the job is being deleted.</summary>
    Deleting = 0x4,

    /// <summary>JOB_STATUS_SPOOLING: the program that prints has not finished the job yet.</summary>
    Spooling = 0x8,

    /// <summary>JOB_STATUS_PRINTED: the job has printed.</summary>
    Printed = 0x80,

    /// <summary>JOB_STATUS_DELETED: the job has been deleted.</summary>
    Deleted = 0x100,

    /// <summary>JOB_STATUS_COMPLETE: the job is sent to the printer, but may not be printed yet.</summary>
    Complete = 0x1000,
}

/// <summary>A job in a print queue, as Windows describes it.</summary>
/// <param name="Id">Its number, which only means something together with the printer.</param>
/// <param name="Account">The name of the account that prints it, without its domain.</param>
/// <param name="Document">The name of the document.</param>
/// <param name="StatusText">The status as a text of the driver or the port. When there is one, <paramref name="Status"/>
/// is not the whole truth.</param>
/// <param name="Status">The status.</param>
/// <param name="Submitted">When it was submitted, in UTC.</param>
/// <param name="Machine">The computer that created it, with two backslashes before its name.</param>
internal readonly record struct QueuedJob(uint Id, string? Account, string? Document, string? StatusText, QueuedJobStatus Status, DateTime Submitted, string? Machine)
{
    /// <summary>The number of pages of the document, as far as Windows knows it. Only for diagnostics.</summary>
    internal uint TotalPages { get; init; }

    /// <summary>The number of pages that have printed, as far as Windows knows it. Only for diagnostics.</summary>
    internal uint PagesPrinted { get; init; }

    /// <summary>
    /// Whether this computer created the job under one of these accounts and with this name. Two servers can print under
    /// one account to the same shared printer, so the account alone is not enough.
    /// </summary>
    /// <param name="document">The name of the document.</param>
    /// <param name="accounts">The names of the account.</param>
    internal bool IsFromHere(string document, IReadOnlyCollection<string> accounts) =>
        Document == document
        && Account is { } account
        && accounts.Contains(account)
        && string.Equals(Machine?.TrimStart('\\'), Environment.MachineName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Lists the jobs of a printer.</summary>
/// <param name="printer">The name of the printer.</param>
/// <param name="failure">The Windows function that failed; its name is <see langword="null"/> when none did.</param>
/// <returns>The jobs, or <see langword="null"/> when they could not be listed or are too many.</returns>
internal delegate IReadOnlyList<QueuedJob>? PrintQueueLister(string printer, out WindowsCallFailure failure);

/// <summary>An open print queue. The functions behind it can wait for a print server, like all of the spooler.</summary>
/// <remarks>
/// The declarations are written from the pages of the functions and structures on learn.microsoft.com. The numbers behind
/// the names of the status bits and of the command that deletes a job are those of <c>winspool.h</c> in the Windows SDK.
/// </remarks>
internal sealed class PrintQueue : IDisposable
{
    /// <summary>
    /// The longest queue that is listed. A longer one is on a busy print server, where listing it would take long, and is
    /// treated as a queue that cannot be listed.
    /// </summary>
    internal const int MostJobs = 1000;

    /// <summary>ERROR_INVALID_PARAMETER: what the functions for one job say when the queue has no job with that number.</summary>
    internal const int NoSuchJob = 87;

    /// <summary>ERROR_INSUFFICIENT_BUFFER.</summary>
    private const int BufferTooSmall = 122;

    /// <summary>The information level of <see cref="JobInfo1"/>, the shortest one that has all of <see cref="QueuedJob"/>.</summary>
    private const uint InfoLevel1 = 1;

    /// <summary>JOB_CONTROL_DELETE.</summary>
    private const uint ControlDelete = 5;

    /// <summary>How often to ask again when the queue has grown between asking for its size and reading it.</summary>
    private const int MostAttempts = 5;

    private readonly IntPtr _printer;

    private PrintQueue(IntPtr printer) => _printer = printer;

    /// <summary>Opens the queue of a printer, with no more rights than printing on it needs.</summary>
    /// <returns>The queue, or <see langword="null"/>.</returns>
    internal static PrintQueue? Open(string printer, out WindowsCallFailure failure)
    {
        if (WinspoolPrinterStatusProbe.OpenPrinter(printer, out IntPtr handle, IntPtr.Zero))
        {
            failure = default;
            return new PrintQueue(handle);
        }

        failure = new WindowsCallFailure(nameof(WinspoolPrinterStatusProbe.OpenPrinter), Marshal.GetLastPInvokeError());
        return null;
    }

    /// <inheritdoc cref="PrintQueueLister"/>
    internal static IReadOnlyList<QueuedJob>? List(string printer, out WindowsCallFailure failure) => List(printer, MostJobs, out failure);

    /// <summary>Lists the jobs of a printer when there are not more of them than <paramref name="most"/> (replaceable for tests).</summary>
    internal static IReadOnlyList<QueuedJob>? List(string printer, int most, out WindowsCallFailure failure)
    {
        using PrintQueue? queue = Open(printer, out failure);
        return queue?.List(most, out failure);
    }

    /// <summary>Reads one job.</summary>
    /// <returns>The job, or <see langword="null"/> with the reason, <see cref="NoSuchJob"/> among others.</returns>
    internal QueuedJob? Find(uint id, out WindowsCallFailure failure)
    {
        IReadOnlyList<QueuedJob>? jobs = Read(
            nameof(GetJob),
            (IntPtr buffer, uint size, out uint needed, out uint count) =>
            {
                count = 1;
                return GetJob(_printer, id, InfoLevel1, buffer, size, out needed);
            },
            out failure);
        return jobs is [var job] ? job : null;
    }

    /// <summary>Asks Windows to delete a job. It disappears when nothing holds it any more, which can be later.</summary>
    internal bool Delete(uint id, out WindowsCallFailure failure)
    {
        bool deleted = SetJob(_printer, id, 0, IntPtr.Zero, ControlDelete);
        failure = deleted ? default : new WindowsCallFailure(nameof(SetJob), Marshal.GetLastPInvokeError());
        return deleted;
    }

    /// <inheritdoc/>
    public void Dispose() => WinspoolPrinterStatusProbe.ClosePrinter(_printer);

    private IReadOnlyList<QueuedJob>? List(int most, out WindowsCallFailure failure)
    {
        // One more than the limit is asked for, to see that there are more.
        IReadOnlyList<QueuedJob>? jobs = Read(
            nameof(EnumJobs),
            (IntPtr buffer, uint size, out uint needed, out uint count) => EnumJobs(_printer, 0, (uint)most + 1, InfoLevel1, buffer, size, out needed, out count),
            out failure);
        return jobs?.Count > most ? null : jobs;
    }

    private delegate bool Reader(IntPtr buffer, uint size, out uint needed, out uint count);

    /// <summary>
    /// Reads the jobs a function gives. The texts of the jobs lie behind the structures in the same buffer, so only the
    /// function knows how large it has to be.
    /// </summary>
    private static List<QueuedJob>? Read(string name, Reader read, out WindowsCallFailure failure)
    {
        failure = default;
        uint size = 0;
        for (int attempt = 0; attempt < MostAttempts; attempt++)
        {
            IntPtr buffer = size == 0 ? IntPtr.Zero : Marshal.AllocHGlobal((nint)size);
            try
            {
                if (read(buffer, size, out uint needed, out uint count))
                {
                    var jobs = new List<QueuedJob>();
                    for (int i = 0; i < count && buffer != IntPtr.Zero; i++)
                    {
                        jobs.Add(ToJob(Marshal.PtrToStructure<JobInfo1>(buffer + (i * Marshal.SizeOf<JobInfo1>()))));
                    }

                    // The first call only asked for the size, which Windows reports as a failure.
                    failure = default;
                    return jobs;
                }

                failure = new WindowsCallFailure(name, Marshal.GetLastPInvokeError());
                if (failure.ErrorCode != BufferTooSmall)
                {
                    return null;
                }

                size = needed;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return null;
    }

    private static QueuedJob ToJob(in JobInfo1 job)
    {
        SystemTime time = job.Submitted;
        DateTime submitted;
        try
        {
            submitted = new DateTime(time.Year, time.Month, time.Day, time.Hour, time.Minute, time.Second, time.Milliseconds, DateTimeKind.Utc);
        }
        catch (ArgumentOutOfRangeException)
        {
            // No time at all: it then fits no job.
            submitted = DateTime.MinValue;
        }

        return new QueuedJob(
            job.JobId,
            Marshal.PtrToStringUni(job.UserName),
            Marshal.PtrToStringUni(job.Document),
            Marshal.PtrToStringUni(job.StatusText),
            (QueuedJobStatus)job.Status,
            submitted,
            Marshal.PtrToStringUni(job.MachineName))
        {
            TotalPages = job.TotalPages,
            PagesPrinted = job.PagesPrinted,
        };
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winspool.drv", EntryPoint = "EnumJobsW", ExactSpelling = true, SetLastError = true)]
    private static extern bool EnumJobs(IntPtr printer, uint firstJob, uint jobs, uint level, IntPtr buffer, uint bufferSize, out uint needed, out uint returned);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winspool.drv", EntryPoint = "GetJobW", ExactSpelling = true, SetLastError = true)]
    private static extern bool GetJob(IntPtr printer, uint job, uint level, IntPtr buffer, uint bufferSize, out uint needed);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winspool.drv", EntryPoint = "SetJobW", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetJob(IntPtr printer, uint job, uint level, IntPtr information, uint command);

    /// <summary>JOB_INFO_1W. The texts stay pointers into the buffer the function filled.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct JobInfo1
    {
        /// <summary>JobId.</summary>
        public uint JobId;

        /// <summary>pPrinterName.</summary>
        public IntPtr PrinterName;

        /// <summary>pMachineName.</summary>
        public IntPtr MachineName;

        /// <summary>pUserName.</summary>
        public IntPtr UserName;

        /// <summary>pDocument.</summary>
        public IntPtr Document;

        /// <summary>pDatatype.</summary>
        public IntPtr Datatype;

        /// <summary>pStatus.</summary>
        public IntPtr StatusText;

        /// <summary>Status: JOB_STATUS_* bits.</summary>
        public uint Status;

        /// <summary>Priority.</summary>
        public uint Priority;

        /// <summary>Position.</summary>
        public uint Position;

        /// <summary>TotalPages.</summary>
        public uint TotalPages;

        /// <summary>PagesPrinted.</summary>
        public uint PagesPrinted;

        /// <summary>Submitted, in UTC.</summary>
        public SystemTime Submitted;
    }

    /// <summary>SYSTEMTIME.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SystemTime
    {
        /// <summary>wYear.</summary>
        public ushort Year;

        /// <summary>wMonth.</summary>
        public ushort Month;

        /// <summary>wDayOfWeek.</summary>
        public ushort DayOfWeek;

        /// <summary>wDay.</summary>
        public ushort Day;

        /// <summary>wHour.</summary>
        public ushort Hour;

        /// <summary>wMinute.</summary>
        public ushort Minute;

        /// <summary>wSecond.</summary>
        public ushort Second;

        /// <summary>wMilliseconds.</summary>
        public ushort Milliseconds;
    }
}
