namespace PDFStream.NET.Printing;

/// <summary>What happened when a printer queue's status was read.</summary>
internal enum PrinterStatusReadOutcome
{
    /// <summary>The status and attributes were read.</summary>
    Read,

    /// <summary>
    /// The queue opened, but its status could not be read. Printing goes ahead as if the printer were
    /// fine: an unreadable status is never a reason to refuse a job.
    /// </summary>
    Unreadable,

    /// <summary>The Windows Print Spooler service is not running, so no printer can be used at all.</summary>
    SpoolerNotRunning,

    /// <summary>
    /// The queue could not be opened at all, for a reason other than a stopped spooler (for example the
    /// account running the program is not allowed to use the printer, or the printer no longer exists).
    /// </summary>
    CannotOpen,
}

/// <summary>
/// Reads a printer queue's status as Windows reports it. It exists as a seam: the real reading comes
/// from the print spooler, but tests hand in a fake so every queue state (paused, not available, paper
/// out, and so on) can be checked without pausing or unplugging a real printer.
/// </summary>
internal interface IPrinterStatusProbe
{
    /// <summary>Reads the queue's status bits and attribute bits.</summary>
    /// <param name="printerName">The printer name exactly as Windows lists it.</param>
    /// <param name="status">The PRINTER_STATUS_* bits when the outcome is <see cref="PrinterStatusReadOutcome.Read"/>; otherwise 0.</param>
    /// <param name="attributes">The PRINTER_ATTRIBUTE_* bits when the outcome is <see cref="PrinterStatusReadOutcome.Read"/>; otherwise 0.</param>
    /// <param name="errorCode">The Win32 error code OpenPrinter left when the queue could not be opened
    /// (<see cref="PrinterStatusReadOutcome.SpoolerNotRunning"/> or <see cref="PrinterStatusReadOutcome.CannotOpen"/>),
    /// or GetPrinter when the status could not be read (<see cref="PrinterStatusReadOutcome.Unreadable"/>); otherwise 0.</param>
    /// <returns>Whether the values were read and, if not, why. May also throw; callers treat that as unreadable.</returns>
    PrinterStatusReadOutcome TryRead(string printerName, out uint status, out uint attributes, out int errorCode);

    /// <summary>
    /// Says whether the local Windows Print Spooler service is clearly not running. Used when the printer
    /// list cannot be read, or does not hold the requested printer, to tell a stopped spooler apart from a
    /// printer that is simply not installed.
    /// </summary>
    /// <param name="errorCode">The Win32 error code OpenPrinter left when it failed, whatever the answer; otherwise 0.</param>
    /// <returns>
    /// <see langword="true"/> only when the spooler definitely did not answer; <see langword="false"/> when it
    /// answered or when the answer is unclear. May also throw; callers treat that as <see langword="false"/>.
    /// </returns>
    bool IsSpoolerStopped(out int errorCode);
}
