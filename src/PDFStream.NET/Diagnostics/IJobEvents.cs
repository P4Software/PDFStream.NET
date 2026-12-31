using System.Drawing;
using PDFStream.NET.Engine;

namespace PDFStream.NET.Diagnostics;

/// <summary>
/// Takes what happens during a job, as it happens. In the program that prints it is <see cref="PdfStreamEventSource"/>,
/// which raises the events. In a worker process it sends them to that program, which raises them there, so that nobody who
/// listens to both processes gets an event twice.
/// </summary>
/// <remarks>
/// Neither may be called while the PDFium lock is held: a listener can be slow, and so can the other end of a channel.
/// </remarks>
internal interface IJobEvents
{
    /// <summary>Whether something wants to know about Windows functions that fail.</summary>
    bool WantsFailures { get; }

    /// <summary>Whether something wants the events about single pages, which are worth measuring only then.</summary>
    bool WantsPages { get; }

    /// <summary>Reports a page that was put on a sheet.</summary>
    /// <param name="job">The number of the job.</param>
    /// <param name="pageIndex">The zero-based index of the page.</param>
    /// <param name="why">Why it went as pictures, or <see cref="PictureReason.None"/> when it did not.</param>
    /// <param name="bands">The number of pictures.</param>
    /// <param name="size">The size of the whole page as placed, in device pixels.</param>
    /// <param name="duration">How long it took.</param>
    void PagePainted(long job, int pageIndex, PictureReason why, int bands, Size size, TimeSpan duration);

    /// <summary>Reports how a page with form fields was prepared.</summary>
    /// <param name="job">The number of the job.</param>
    /// <param name="pageIndex">The zero-based index of the page.</param>
    /// <param name="how">How it was prepared.</param>
    /// <param name="why">Why it is not printed from the copy made together with the others.</param>
    void FormPagePrepared(long job, int pageIndex, PagePreparation how, CopyRejection why);

    /// <summary>Reports a Windows function that failed.</summary>
    /// <param name="job">The number of the job.</param>
    /// <param name="failure">The function and its error code.</param>
    void WindowsCallFailed(long job, WindowsCallFailure failure);
}
