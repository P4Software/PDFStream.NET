namespace PDFStream.NET.TestPrint;

/// <summary>
/// The entry point. Double-clicking the program runs it with no switches: the real console, the real
/// printer list and the PDFStream.NET library are handed to <see cref="TestPrintApp"/>, which does the work.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        // First of all: when this process was started to print one document (see TestPrintSettings.SeparateProcess), it
        // does that and ends. In the normal start it returns false at once.
        if (PdfPrintWorker.TryRun(args, out int exitCode))
        {
            return exitCode;
        }

        // Created before anything is shown: it switches the output to UTF-8, which the accents of the Spanish
        // texts need.
        SystemConsoleIo io = new();
        try
        {
            return new TestPrintApp(
                io,
                AppContext.BaseDirectory,
                TestPrintApp.ListInstalledPrinters,
                (path, options) => PdfPrinter.Print(path, options)).RunAndWait();
        }
        catch (Exception ex)
        {
            // Only reached if even setting up failed. The window must still stay open long enough to read this.
            io.WriteLine(Texts.Get("UnexpectedBeforeStart"));
            io.WriteLine(Texts.Format("WindowsReported", ex.Message));
            io.WriteLine(Texts.Get("TryAgainOrSendText"));
            io.WaitForKey();
            return 1;
        }
    }
}
