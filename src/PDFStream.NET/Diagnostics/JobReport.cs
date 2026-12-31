using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using PDFStream.NET.Engine;

namespace PDFStream.NET.Diagnostics;

/// <summary>How a PDF was handed to the library.</summary>
internal enum PdfInput
{
    /// <summary>As the path of a file.</summary>
    File,

    /// <summary>As a stream.</summary>
    Stream,

    /// <summary>As a byte array.</summary>
    Bytes,
}

/// <summary>Who made the copies of a job.</summary>
internal enum CopyMaker
{
    /// <summary>Nobody: one copy was asked for, or the job ended before that was decided.</summary>
    None,

    /// <summary>The printer driver; every page was sent once.</summary>
    Driver,

    /// <summary>The library, which sent the whole document again for every copy.</summary>
    Library,
}

/// <summary>Why a page was put on its sheet as pictures.</summary>
internal enum PictureReason
{
    /// <summary>It was not: the page went to the printer as drawing commands.</summary>
    None,

    /// <summary>The page could not be drawn on the device context, normally because the printer driver refused it.</summary>
    DeviceContextRefused,

    /// <summary>The page, as placed, is far larger than the printable area.</summary>
    PageFarLargerThanSheet,

    /// <summary>The memory for the bitmaps PDFium may need to draw the page as commands could not be had.</summary>
    NoMemoryForBitmaps,
}

/// <summary>How the worker process of a job ended.</summary>
internal enum WorkerOutcome
{
    /// <summary>It never got the job: it did not start properly, or the call was cancelled before.</summary>
    JobNotSent,

    /// <summary>It got the job and ended, or sent something that is not allowed, without a result.</summary>
    Failed,

    /// <summary>It sent the result of the job, whatever that was.</summary>
    Answered,

    /// <summary>It was ended because the job took longer than <see cref="PrintWorkerOptions.Timeout"/>.</summary>
    TimedOut,

    /// <summary>It was ended because it did not stop in time after the job was cancelled.</summary>
    EndedAfterCancel,
}

/// <summary>What became of the print job of a worker process that ended without a result.</summary>
internal enum PrintJobEnd
{
    /// <summary>There was nothing to do: the worker sent a result, or never got the job.</summary>
    None,

    /// <summary>It is not known which job it was, or whether there was one, so nothing was removed.</summary>
    NotIdentified,

    /// <summary>It was no longer in the queue, or Windows had ended it.</summary>
    AlreadyEnded,

    /// <summary>It was removed. It can still be seen in the queue until Windows lets go of it.</summary>
    Removed,

    /// <summary>It could not be removed, or it is not known whether it was.</summary>
    NotRemoved,
}

/// <summary>The end of a worker process, for the event about it.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="ExitCode">Its exit code, or <see langword="null"/> when that could not be read.</param>
/// <param name="Start">The time from starting it to its first word, or <see langword="null"/> when that never came.</param>
/// <param name="PeakMemory">The most memory it had committed, in bytes, or <see langword="null"/> when that could not be read.</param>
/// <param name="PrintJob">What became of its print job.</param>
internal readonly record struct WorkerEnd(WorkerOutcome Outcome, uint? ExitCode, TimeSpan? Start, long? PeakMemory, PrintJobEnd PrintJob);

/// <summary>The part of a <see cref="JobReport"/> that a worker process sends with its result. See there for the values.</summary>
internal readonly record struct JobRecord(int PageCount, int PagesAsCommands, int PagesAsPictures, CopyMaker CopiesMadeBy, int FailedPage, int ErrorCode, string FailureType);

/// <summary>
/// What one job did, in numbers and names of types: everything <see cref="PdfStreamEventSource"/> says about a job
/// when it has ended. The code that runs the job fills it in as it goes.
/// </summary>
/// <remarks>
/// <para>
/// The events about a whole job are made from this record alone, so they do not have to be raised by the code that did the
/// work: for a job in a worker process, that process fills in a report of its own and sends the <see cref="Record"/>.
/// What happens to single pages goes to <see cref="Events"/> at once.
/// </para>
/// <para>
/// It exists only for a job that started while something was listening to the events. For every other job the parameter
/// that carries it is <see langword="null"/>, and nothing is counted or measured.
/// </para>
/// <para>
/// It must never hold anything private: no printer name, document name, path, password or text from the PDF, and no text
/// of a message or of an exception, because those can contain the others.
/// </para>
/// </remarks>
/// <param name="Job">The number that identifies the job in all its events.</param>
/// <param name="Events">Where the events of the job go: to the listeners of this process, or from a worker process to the
/// program that started it.</param>
internal sealed record JobReport(long Job, IJobEvents Events)
{
    /// <summary>The value of a size or a number of pages that never became known.</summary>
    internal const int Unknown = -1;

    /// <summary>The outcome.</summary>
    public PrintStatus Status { get; set; }

    /// <summary>What <see cref="PrintResult.PagesPrinted"/> says.</summary>
    public int PagesPrinted { get; set; }

    /// <summary>How long the whole call took, opening and closing the PDF included.</summary>
    public TimeSpan Duration { get; set; }

    /// <summary>The size of the PDF in bytes, or <see cref="Unknown"/>.</summary>
    public long PdfBytes { get; set; } = Unknown;

    /// <summary>The number of pages of the PDF, or <see cref="Unknown"/>.</summary>
    public int PageCount { get; set; } = Unknown;

    /// <summary>
    /// Pages put on a sheet as drawing commands. Unlike <see cref="PagesPrinted"/> it is not set back to 0 by a failure.
    /// <see cref="Unknown"/> when a worker process got the job and ended without saying.
    /// </summary>
    public int PagesAsCommands { get; set; }

    /// <summary>Pages put on a sheet as pictures; counted like <see cref="PagesAsCommands"/>.</summary>
    public int PagesAsPictures { get; set; }

    /// <summary>Who made the copies.</summary>
    public CopyMaker CopiesMadeBy { get; set; }

    /// <summary>The page a failure is about, counted from 1; 0 when it is not about one page.</summary>
    public int FailedPage { get; private set; }

    /// <summary>The full name of the type of the exception behind a failure; empty when there was none.</summary>
    public string FailureType { get; private set; } = string.Empty;

    /// <summary>The error code behind a failure (see <see cref="ErrorCodeOf"/>); 0 when there is none.</summary>
    public int ErrorCode { get; private set; }

    /// <summary>How the worker process of the job ended, or <see langword="null"/> when it had none.</summary>
    public WorkerEnd? Worker { get; set; }

    /// <summary>The part of the report that only the process that printed the job can know.</summary>
    public JobRecord Record
    {
        get => new(PageCount, PagesAsCommands, PagesAsPictures, CopiesMadeBy, FailedPage, ErrorCode, FailureType);
        set => (PageCount, PagesAsCommands, PagesAsPictures, CopiesMadeBy, FailedPage, ErrorCode, FailureType) = value;
    }

    /// <summary>Reports a page that was put on a sheet; see <see cref="IJobEvents.PagePainted"/>.</summary>
    public void PagePainted(int pageIndex, PictureReason why, int bands, Size size, TimeSpan duration) =>
        Events.PagePainted(Job, pageIndex, why, bands, size, duration);

    /// <summary>Reports how a page with form fields was prepared; see <see cref="IJobEvents.FormPagePrepared"/>.</summary>
    public void FormPagePrepared(int pageIndex, PagePreparation how, CopyRejection why) => Events.FormPagePrepared(Job, pageIndex, how, why);

    /// <summary>Reports a Windows function that failed; see <see cref="IJobEvents.WindowsCallFailed"/>.</summary>
    public void WindowsCallFailed(WindowsCallFailure failure) => Events.WindowsCallFailed(Job, failure);

    /// <summary>Remembers the exception that made the job fail. Its text is not kept, only its type and error code.</summary>
    /// <param name="exception">The exception.</param>
    /// <param name="page">The page it is about, counted from 1; 0 when it is not about one page.</param>
    public void FailedWith(Exception exception, int page = 0)
    {
        Type type = exception.GetType();
        FailureType = type.FullName ?? type.Name;
        ErrorCode = ErrorCodeOf(exception);
        FailedPage = page;
    }

    /// <summary>
    /// Remembers the error code of the Windows call that made the job fail without an exception. After an exception it
    /// changes nothing, so that the type and the code always belong to the same failure.
    /// </summary>
    /// <param name="errorCode">The code; 0 when Windows gave none.</param>
    public void FailedWith(int errorCode)
    {
        if (FailureType.Length == 0)
        {
            ErrorCode = errorCode;
        }
    }

    /// <summary>
    /// The error code an exception, or the first one it wraps that has any, carries: the Windows error code, also when it
    /// is packed into an HRESULT, or the HRESULT itself of another failed call (GDI+ gives those). 0 for every other type
    /// of exception: the HRESULT .NET gives those is a constant that says no more than the type.
    /// </summary>
    internal static int ErrorCodeOf(Exception exception)
    {
        const int Win32Facility = 0x0007;
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            int code = current switch
            {
                Win32Exception windows => windows.NativeErrorCode,
                IOException or UnauthorizedAccessException or ExternalException when current.HResult < 0 && ((current.HResult >> 16) & 0x1FFF) == Win32Facility => current.HResult & 0xFFFF,
                ExternalException external => external.ErrorCode,
                _ => 0,
            };
            if (code != 0)
            {
                return code;
            }
        }

        return 0;
    }
}
