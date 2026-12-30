using System.Drawing.Printing;
using System.Globalization;

namespace PDFStream.NET.TestPrint;

/// <summary>
/// The sending step of the program. In the real program it is <see cref="PdfPrinter.Print(string, PrintOptions, System.Threading.CancellationToken)"/>;
/// the tests pass their own so they can prove that a dry run never sends anything.
/// </summary>
/// <param name="pdfPath">The full path of the PDF.</param>
/// <param name="options">What and where to print.</param>
/// <returns>What the library reported.</returns>
public delegate PrintResult PrintAction(string pdfPath, PrintOptions options);

/// <summary>
/// The whole logic of the double-click test-print program: read <c>settings.json</c>, check the printer
/// and the PDF, then either report what would happen (a dry run, the default) or really print. All
/// output goes through <see cref="IConsoleIo"/>, and every message says what happened and what to do next.
/// The program speaks English and Spanish: the display language of Windows decides, unless the
/// <see cref="TestPrintSettings.Language"/> setting names a language.
/// </summary>
public sealed class TestPrintApp
{
    /// <summary>The lowest memory limit the library accepts, in megabytes.</summary>
    private const int LowestMemoryLimitMB = 128;

    private readonly IConsoleIo _io;
    private readonly string _folder;
    private readonly Func<IReadOnlyList<string>> _installedPrinters;
    private readonly PrintAction _print;

    /// <summary>Creates the program logic.</summary>
    /// <param name="io">Where the text goes, and where the key press comes from.</param>
    /// <param name="folder">The folder of the program: <c>settings.json</c> lives here and relative paths start here.</param>
    /// <param name="installedPrinters">Lists the printers Windows has installed.</param>
    /// <param name="print">Sends the PDF to the printer.</param>
    public TestPrintApp(IConsoleIo io, string folder, Func<IReadOnlyList<string>> installedPrinters, PrintAction print)
    {
        _io = io;
        _folder = folder;
        _installedPrinters = installedPrinters;
        _print = print;
    }

    /// <summary>The printers installed on this computer, as <see cref="PrinterSettings.InstalledPrinters"/> lists them.</summary>
    /// <returns>The names; an empty list when Windows cannot say (for example the Print Spooler is stopped).</returns>
    public static IReadOnlyList<string> ListInstalledPrinters()
    {
        try
        {
            return PrinterSettings.InstalledPrinters.Cast<string>().ToList();
        }
        catch (Exception ex) when (ex is InvalidPrinterException or System.ComponentModel.Win32Exception)
        {
            // Treated like "no printers": the caller then explains it in plain language.
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Makes a path usable whatever folder the program was started from: a relative path is taken
    /// relative to the program's own folder (a double-click and a shortcut start in different folders),
    /// and a full path is returned unchanged.
    /// </summary>
    /// <param name="folder">The folder of the program.</param>
    /// <param name="path">The path from the settings file.</param>
    /// <returns>The full path.</returns>
    public static string ResolveNextToProgram(string folder, string path) =>
        Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(Path.Combine(folder, path));

    /// <summary>
    /// Runs the program and always waits for a key press at the end, even after an unexpected error,
    /// so the window never closes before the result can be read. The caller's UI language is the same afterwards.
    /// </summary>
    /// <returns>0 when nothing is wrong (including a dry run), 1 when the person has something to fix.</returns>
    public int RunAndWait()
    {
        // The settings can change the language on the way. It stays in force for the error text and the "press any
        // key" line below, and is put back only after them.
        CultureInfo language = CultureInfo.CurrentUICulture;
        try
        {
            return RunInChosenLanguage();
        }
        catch (Exception ex)
        {
            // The last safety net. The library itself never throws for bad input, but reading files and
            // listing printers can still fail in ways nobody planned for; the person gets words, not a stack trace.
            string detail = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            _io.WriteLine();
            _io.WriteLine(Texts.Get("UnexpectedError"));
            _io.WriteLine(Texts.Format("WindowsReported", detail));
            _io.WriteLine(Texts.Get("TryAgainOrSendText"));
            return 1;
        }
        finally
        {
            try
            {
                _io.WaitForKey();
            }
            finally
            {
                CultureInfo.CurrentUICulture = language;
            }
        }
    }

    /// <summary>
    /// Runs the program once, without waiting for a key. Use <see cref="RunAndWait"/> from the entry point. The
    /// caller's UI language is the same afterwards.
    /// </summary>
    /// <returns>0 when nothing is wrong (including a dry run), 1 when the person has something to fix.</returns>
    public int Run()
    {
        CultureInfo language = CultureInfo.CurrentUICulture;
        try
        {
            return RunInChosenLanguage();
        }
        finally
        {
            CultureInfo.CurrentUICulture = language;
        }
    }

    /// <summary>
    /// The program itself. When the settings name a language, it leaves <see cref="CultureInfo.CurrentUICulture"/>
    /// set to it; the two callers above put the old one back.
    /// </summary>
    private int RunInChosenLanguage()
    {
        // Read before the first line is shown, so that everything, the title included, is in the chosen language.
        // Until then, and when the file is missing or cannot be read, it is the display language of Windows.
        SettingsLoadResult loaded = SettingsFile.Load(_folder);
        bool languageKnown = loaded.Settings is null || TryUseLanguage(loaded.Settings.Language);

        _io.WriteLine(Texts.Get("Title"));
        _io.WriteLine("--------------------");

        if (loaded.Outcome == SettingsOutcome.Invalid)
        {
            _io.WriteLine(loaded.Message);
            return 1;
        }

        IReadOnlyList<string> printers = _installedPrinters();

        if (loaded.Outcome == SettingsOutcome.Created)
        {
            _io.WriteLine(loaded.Message);
            _io.WriteLine();
            ShowPrinters(printers);
            _io.WriteLine();
            _io.WriteLine(Texts.Get("NextStepsTitle"));
            _io.WriteLine(Texts.Get("NextStepOpen"));
            _io.WriteLine(Texts.Get("NextStepFillIn"));
            _io.WriteLine(Texts.Get("NextStepRunAgain"));
            _io.WriteLine(Texts.Get("NothingPrintedFileExplains"));
            return 0;
        }

        TestPrintSettings settings = loaded.Settings!;
        _io.WriteLine(Texts.Format("CheckingSettings", loaded.Path));

        // Every check is reported, not just the first failure, so the person can fix all of it in one edit.
        bool problems = false;

        if (!languageKnown)
        {
            // Shown in the display language of Windows, the best guess there is.
            problems = true;
            _io.WriteLine(Texts.Format("ProblemLanguageUnknown", settings.Language));
        }

        // The printer name decides what the library is given; an installed printer is matched
        // ignoring capitalisation and the name is then passed exactly as Windows spells it.
        string? printer = null;
        if (settings.PrinterName.Length == 0)
        {
            problems = true;
            _io.WriteLine(Texts.Get("ProblemPrinterNameEmpty"));
            ShowPrinters(printers);
            _io.WriteLine(Texts.Get("CopyPrinterName"));
        }
        else
        {
            printer = printers.FirstOrDefault(p => string.Equals(p, settings.PrinterName, StringComparison.OrdinalIgnoreCase));
            if (printer is null)
            {
                problems = true;
                _io.WriteLine(Texts.Format("ProblemPrinterNotInstalled", settings.PrinterName));
                ShowPrinters(printers);
                _io.WriteLine(Texts.Get("CopyPrinterName"));
            }
            else
            {
                _io.WriteLine(Texts.Format("OkPrinterInstalled", printer));
            }
        }

        string pdfPath = string.Empty;
        if (settings.PdfFile.Length == 0)
        {
            problems = true;
            _io.WriteLine(Texts.Get("ProblemPdfFileEmpty"));
        }
        else
        {
            pdfPath = ResolveNextToProgram(_folder, settings.PdfFile);
            if (File.Exists(pdfPath))
            {
                _io.WriteLine(Texts.Format("OkPdfFound", pdfPath));
            }
            else
            {
                problems = true;
                _io.WriteLine(Texts.Format("ProblemPdfNotFound", pdfPath));
                _io.WriteLine(Texts.Get("PutPdfThere"));
            }
        }

        if (settings.Copies < 1)
        {
            problems = true;
            _io.WriteLine(Texts.Format("ProblemCopies", settings.Copies));
        }

        // The two limits belong to the separate process, so they are only looked at when there is one.
        if (settings.SeparateProcess && settings.MemoryLimitMB is not (0 or >= LowestMemoryLimitMB))
        {
            problems = true;
            _io.WriteLine(Texts.Format("ProblemMemoryLimit", settings.MemoryLimitMB, LowestMemoryLimitMB));
        }

        if (settings.SeparateProcess && settings.TimeLimitSeconds < 0)
        {
            problems = true;
            _io.WriteLine(Texts.Format("ProblemTimeLimit", settings.TimeLimitSeconds));
        }

        if (problems || printer is null)
        {
            _io.WriteLine();
            _io.WriteLine(Texts.Format("NothingPrintedFixProblems", loaded.Path));
            return 1;
        }

        string? outputFile = settings.OutputFile.Length == 0 ? null : ResolveNextToProgram(_folder, settings.OutputFile);
        string pages = settings.Pages.Length == 0 ? Texts.Get("AllPages") : settings.Pages;

        if (!settings.ReallyPrint)
        {
            _io.WriteLine();
            _io.WriteLine(Texts.Get("DryRun"));
            _io.WriteLine(Texts.Get("DryRunWouldSend"));
            _io.WriteLine(Texts.Format("PlanPrinter", printer));
            _io.WriteLine(Texts.Format("PlanPdfFile", pdfPath));
            _io.WriteLine(Texts.Format("PlanCopies", settings.Copies));
            _io.WriteLine(Texts.Format("PlanPages", pages));
            _io.WriteLine(Texts.Format("PlanOutputFile", outputFile ?? Texts.Get("NoOutputFile")));
            _io.WriteLine(Texts.Format("PlanProcess", DescribeProcess(settings)));
            _io.WriteLine();
            _io.WriteLine(Texts.Get("ToReallyPrint"));
            _io.WriteLine(Texts.Get("ToReallyPrintSave"));
            return 0;
        }

        _io.WriteLine();
        _io.WriteLine(Texts.Format("Sending", Path.GetFileName(pdfPath), printer));

        // Public API only, exactly as a customer would call it. The library never throws for bad
        // input or printer trouble: whatever goes wrong comes back as a status and a plain message, in
        // the language set above.
        PrintResult result = _print(pdfPath, new PrintOptions
        {
            PrinterName = printer,
            DocumentName = Path.GetFileName(pdfPath),
            Copies = settings.Copies,
            Pages = settings.Pages.Length == 0 ? null : settings.Pages,
            OutputFile = outputFile,

            // Without ExecutablePath the library starts this program again, which PdfPrintWorker.TryRun in Main is for.
            Worker = settings.SeparateProcess
                ? new PrintWorkerOptions
                {
                    MemoryLimitBytes = settings.MemoryLimitMB * 1024L * 1024L,
                    Timeout = TimeSpan.FromSeconds(settings.TimeLimitSeconds),
                }
                : null,
        });

        _io.WriteLine();
        if (result.Succeeded)
        {
            _io.WriteLine(Texts.Format("Printed", result.PagesPrinted, printer));
            if (outputFile is not null)
            {
                _io.WriteLine(Texts.Format("PrinterWritesFile", outputFile));
            }

            _io.WriteLine(result.Message);
            return 0;
        }

        _io.WriteLine(Texts.Format("NotPrinted", result.PagesPrinted));
        _io.WriteLine(result.Message);
        if (result.Details is not null)
        {
            // The technical cause, for whoever looks after this program. The library does not translate it.
            _io.WriteLine(Texts.Format("Details", result.Details));
        }

        return 1;
    }

    /// <summary>
    /// Makes the program, and the library's messages it shows, use the language from the settings. Both take their
    /// texts in the language of <see cref="CultureInfo.CurrentUICulture"/>.
    /// </summary>
    /// <param name="name">A culture name such as <c>es</c>, <c>es-PA</c> or <c>en</c>; empty changes nothing.</param>
    /// <returns><see langword="false"/> when .NET knows no culture with that name; nothing is changed then.</returns>
    private static bool TryUseLanguage(string name)
    {
        if (name.Length == 0)
        {
            return true;
        }

        try
        {
            // predefinedOnly: without it .NET accepts any well-formed name, also one that no language has.
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name, predefinedOnly: true);
            return true;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Says in which process the document is printed, with the limits of a separate one.</summary>
    /// <param name="settings">The settings.</param>
    private static string DescribeProcess(TestPrintSettings settings) =>
        settings.SeparateProcess
            ? Texts.Format(
                "SeparateProcess",
                settings.MemoryLimitMB == 0 ? Texts.Get("NoLimit") : Texts.Format("Megabytes", settings.MemoryLimitMB),
                settings.TimeLimitSeconds == 0 ? Texts.Get("NoLimit") : Texts.Format("Seconds", settings.TimeLimitSeconds))
            : Texts.Get("SameProcess");

    /// <summary>Shows the installed printers, or explains that there are none.</summary>
    /// <param name="printers">The installed printer names.</param>
    private void ShowPrinters(IReadOnlyList<string> printers)
    {
        if (printers.Count == 0)
        {
            _io.WriteLine(Texts.Get("NoPrinters"));
            return;
        }

        _io.WriteLine(Texts.Get("InstalledPrinters"));
        foreach (string name in printers)
        {
            _io.WriteLine($"    {name}");
        }
    }
}
