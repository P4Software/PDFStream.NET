namespace PDFStream.NET.Diagnostics;

/// <summary>A Windows function that failed, for the event that reports it.</summary>
/// <param name="Call">The name of the function, written in the code of the library.</param>
/// <param name="ErrorCode">The Windows error code it left; 0 when it left none, as many GDI functions do.</param>
internal readonly record struct WindowsCallFailure(string Call, int ErrorCode)
{
    /// <summary>
    /// The functions whose failure is reported while a job is printed. A worker process can report no other; the ones that
    /// start and end a worker process fail in the program that prints.
    /// </summary>
    internal static readonly string[] WhilePrinting = ["OpenPrinter", "GetPrinter", "EnumJobs", "SaveDC", "OffsetViewportOrgEx", "StretchDIBits"];
}
