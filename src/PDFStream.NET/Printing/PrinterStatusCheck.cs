using PDFStream.NET.Diagnostics;

namespace PDFStream.NET.Printing;

/// <summary>
/// The pre-flight check of a printer queue's state, made before any job is started. A queue that is
/// paused, set to "Use printer offline", not available or being deleted would accept the job and hold
/// it without printing, so the caller would be told "printed" while nothing comes out. Those states,
/// and a queue that cannot be opened at all (a stopped Print Spooler included), are refused with a
/// message naming the cause.
/// </summary>
/// <remarks>
/// <para>
/// Problems a person fixes at the printer (paper out, a jam, toner, an open door, "user intervention")
/// are deliberately not refused: the job waits in the queue and prints as soon as someone fixes it.
/// </para>
/// <para>
/// "Offline" and "print server offline" reports are not refused either. Network printers often report
/// offline through SNMP status while they print perfectly well, which is common in warehouses, and a
/// printer that really is switched off simply queues the job until it comes back. Refusing them would
/// break working printing.
/// </para>
/// <para>
/// A status that cannot be read never blocks printing. The check is a courtesy that turns a silent
/// hold into a clear message; it must not stop a working printer because Windows could not answer.
/// </para>
/// </remarks>
internal static class PrinterStatusCheck
{
    /// <summary>PRINTER_STATUS_PAUSED: the queue is paused.</summary>
    internal const uint StatusPaused = 0x00000001;

    /// <summary>PRINTER_STATUS_PENDING_DELETION: the printer is being deleted.</summary>
    internal const uint StatusPendingDeletion = 0x00000004;

    /// <summary>PRINTER_STATUS_NOT_AVAILABLE: the printer is not available for printing.</summary>
    internal const uint StatusNotAvailable = 0x00001000;

    /// <summary>PRINTER_ATTRIBUTE_WORK_OFFLINE: the user chose "Use printer offline".</summary>
    internal const uint AttributeWorkOffline = 0x00000400;

    /// <summary>
    /// Reads the printer's queue state and says whether a job may be started.
    /// </summary>
    /// <param name="probe">Where the state comes from.</param>
    /// <param name="printerName">The printer name exactly as Windows lists it. Only called for a printer
    /// found in the installed list, so a queue that cannot be opened is a real problem with it.</param>
    /// <param name="message">The plain-language reason when the printer is refused; otherwise the standard Ok text.</param>
    /// <param name="details">The failed Windows call and its error code when the queue could not be opened;
    /// otherwise <see langword="null"/>. A blocking state such as "paused" is not an error and has none.</param>
    /// <param name="report">The report of the job, or <see langword="null"/> when nobody listens to its events. A status
    /// that could not be read is reported as an event too, although printing goes ahead.</param>
    /// <returns><see cref="PrintStatus.Ok"/>, or <see cref="PrintStatus.PrinterUnavailable"/> for a blocking
    /// state, a queue that cannot be opened, or a stopped Print Spooler.</returns>
    internal static PrintStatus Check(IPrinterStatusProbe probe, string printerName, out string message, out string? details, JobReport? report = null)
    {
        details = null;
        PrinterStatusReadOutcome outcome;
        uint status;
        uint attributes;
        int errorCode;
        try
        {
            outcome = probe.TryRead(printerName, out status, out attributes, out errorCode);
        }
        catch (Exception)
        {
            // An unreadable status is treated as a ready printer, whatever went wrong reading it.
            message = Messages.Ok();
            return PrintStatus.Ok;
        }

        string? refusal = outcome switch
        {
            PrinterStatusReadOutcome.SpoolerNotRunning => Messages.SpoolerNotRunning(),
            PrinterStatusReadOutcome.CannotOpen => Messages.PrinterCannotBeOpened(printerName),
            PrinterStatusReadOutcome.Read => DescribeBlockingState(status, attributes, printerName),
            _ => null,
        };

        if (outcome is PrinterStatusReadOutcome.SpoolerNotRunning or PrinterStatusReadOutcome.CannotOpen)
        {
            details = TechnicalDetails.OfWin32Error("OpenPrinter", errorCode);
            report?.FailedWith(errorCode);
        }

        if (report is not null && outcome != PrinterStatusReadOutcome.Read)
        {
            string call = outcome == PrinterStatusReadOutcome.Unreadable ? "GetPrinter" : "OpenPrinter";
            report.WindowsCallFailed(new WindowsCallFailure(call, errorCode));
        }

        message = refusal ?? Messages.Ok();
        return refusal is null ? PrintStatus.Ok : PrintStatus.PrinterUnavailable;
    }

    /// <summary>The same check, for a caller that does not need the technical cause of a refusal.</summary>
    internal static PrintStatus Check(IPrinterStatusProbe probe, string printerName, out string message) =>
        Check(probe, printerName, out message, out _);

    /// <summary>
    /// Returns the message for the first blocking state found, or <see langword="null"/> when none is
    /// set. The order goes from the most permanent cause to the one a person is most likely to have set
    /// on purpose, so the message points at what has to be fixed first.
    /// </summary>
    private static string? DescribeBlockingState(uint status, uint attributes, string printerName)
    {
        if ((status & StatusPendingDeletion) != 0)
        {
            return Messages.PrinterPendingDeletion(printerName);
        }

        if ((status & StatusNotAvailable) != 0)
        {
            return Messages.PrinterNotAvailable(printerName);
        }

        if ((attributes & AttributeWorkOffline) != 0)
        {
            return Messages.PrinterWorkOffline(printerName);
        }

        if ((status & StatusPaused) != 0)
        {
            return Messages.PrinterPaused(printerName);
        }

        return null;
    }
}
