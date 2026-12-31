# Using PDFStream.NET

This guide covers everything the library does: the three print calls, every print option, every result
status with the exact message it carries (in English; [troubleshooting.md](troubleshooting.md) quotes the Spanish
messages too), and the behaviour that is worth knowing before you rely on it in production. For problems, start from
the message you got in [troubleshooting.md](troubleshooting.md). For Windows services, scheduled tasks and IIS, read
[services-and-iis.md](services-and-iis.md).

## Requirements

- Windows 10 or Windows Server 2016, or newer.
- A project that targets a Windows framework: `net8.0-windows`, `net10.0-windows` or newer. A project that
  targets plain `net8.0` cannot reference the `PDFStream.NET` package, because printing goes through the Windows
  print system.
- Nothing else on the machine: no Adobe Reader, no PDF viewer, no licence key. The PDF engine (PDFium) comes
  with the package for 64-bit (x64), 32-bit (x86) and Arm64 Windows, and your build picks the right one.
- The NuGet package is `PDFStream.NET`. While only prereleases exist, add it with
  `dotnet add package PDFStream.NET --prerelease` (a plain `dotnet add package PDFStream.NET` finds no stable
  version); in code you write `using PDFStream.NET;`.

### .NET versions

Microsoft's support for .NET 8 ended on 10 November 2026; .NET 10 is supported until 14 November 2028 (see
[Microsoft's .NET support policy](https://dotnet.microsoft.com/platform/support/policy/dotnet-core)). The .NET 8 runtime no
longer gets security fixes from Microsoft, so move a program that still runs on .NET 8 to .NET 10. PDFStream.NET itself
keeps working on .NET 8, and both builds, `net8.0-windows` and `net10.0-windows`, are still built and tested on every
change. The `net8.0-windows` build stays for all 1.x versions, because removing it would break the programs that use
it; it is planned to be removed in 2.0.

## The three calls

```csharp
using PDFStream.NET;

PrintResult fromFile   = PdfPrinter.Print(@"C:\Slips\slip-1042.pdf", options);
PrintResult fromStream = PdfPrinter.Print(stream, options);   // read from its current position to the end
PrintResult fromBytes  = PdfPrinter.Print(pdfBytes, options);
```

Each call takes an optional `CancellationToken` as its last argument. None of them throws a managed exception
for bad input or printer problems: every such outcome, including an unexpected internal failure, comes back as a
`PrintResult`. The one failure no .NET library can turn into a result is a crash inside the native PDF engine in
your own process. Printed [in a worker process](#printing-in-a-worker-process), such a crash comes back as a result too.

- **File path**: a missing, unreadable or blank path returns `FileNotFound`.
- **Stream**: it is read from its current position to its end, it does not need to support seeking, and it
  is left open (it belongs to you). A `null`, empty or broken stream returns `InvalidPdf`.
  With `MaxPdfBytes` set it can be read only in part; see
  [Limits for programs that print PDFs from others](#limits-for-programs-that-print-pdfs-from-others).
- **Byte array**: the complete PDF file. `null` or empty returns `InvalidPdf`. The array is not changed or kept.

A file or stream of 2 GB or more cannot be opened and returns `LimitExceeded`, whatever the options say.

A full example:

```csharp
PrintResult result = PdfPrinter.Print(pdfBytes, new PrintOptions
{
    PrinterName = @"\\print-server\Warehouse Printer 1",
    DocumentName = "Packing slip 1042",
    Pages = "1-2",
    Copies = 2,
    Duplex = DuplexMode.LongEdge,
    Color = false,
});

if (!result.Succeeded)
{
    // The message is written for people. The details are technical (null when there are none): for the log only.
    logger.LogWarning("Packing slip 1042 did not print ({Status}): {Message} {Details}",
        result.Status, result.Message, result.Details);
}
```

## Print options

Build a `PrintOptions` with an object initializer; every property is init-only. Anything you leave out keeps
the printer's own setting, except where a default is given below.

| Option | Default | What it does |
|---|---|---|
| `PrinterName` | empty (required) | The printer, exactly as Windows lists it, including network names such as `\\server\printer`. An exact match wins; otherwise letter case and spaces around the name are ignored. Empty returns `InvalidOptions`. |
| `DocumentName` | `null` | The name of the job in the print queue. `null` or blank uses "PDF document". |
| `Password` | `null` | The password of a protected PDF. `null` or empty means none. A PDF that only has an owner password (restrictions, but no password to open it) prints without one, even when you pass an unrelated password. |
| `Pages` | `null` (every page) | The pages to print, counted from 1, for example `"1-5, 8, 10-12"`. Pages print in the order written, and a page written twice prints twice. Spaces around numbers are fine. `null`, empty or blank means every page. |
| `Copies` | 1 | How many copies, from 1 to 32767. See [Copies](#copies). |
| `Duplex` | `PrinterDefault` | `PrinterDefault` changes nothing; `None` prints one-sided; `LongEdge` flips like a book; `ShortEdge` flips like a notepad. Asking a printer that cannot print on both sides for `LongEdge` or `ShortEdge` returns `PrinterUnavailable` instead of quietly printing one-sided. |
| `Color` | `null` (printer's own setting) | `null` keeps whatever the printer is set to; `true` asks for colour and `false` for black and white. A printer that cannot print in colour prints black and white either way. |
| `Scale` | `FitToPage` | `FitToPage` shrinks or enlarges each page to fit the printable area, centred, and turns it to match the paper when that fits better. `ActualSize` prints at 100%, centred, turning the page when that keeps more of it on the paper; anything outside the printable area is cut off. A page far larger than the sheet then prints as a picture; see [How pages reach the printer](#how-pages-reach-the-printer). Every page is sized on its own, so a PDF with mixed sizes and orientations works. |
| `PaperSource` | `null` (default tray) | The tray name as the printer reports it (letter case ignored). A name the printer does not have returns `InvalidOptions` with the list of tray names it does have. |
| `OutputFile` | `null` | Writes the job to this file instead of the printer's port. This is how *Microsoft Print to PDF* runs without a Save As dialog. See [Printing to a file](#printing-to-a-file). |
| `MaxPdfBytes` | 0 (no limit) | The largest PDF the call accepts, in bytes. A larger one returns `LimitExceeded`. A negative number returns `InvalidOptions`. See [Limits for programs that print PDFs from others](#limits-for-programs-that-print-pdfs-from-others). |
| `MaxPagesPerJob` | 0 (no limit) | The most pages the call may send to the printer: the pages of `Pages` (repeats count again; every page when it is empty) times `Copies`. More returns `LimitExceeded` before anything is printed. A negative number returns `InvalidOptions`. |
| `Worker` | `null` (print in this process) | Prints in a process of its own, with a memory limit and a time limit if you want them. Your program has to be prepared for it. See [Printing in a worker process](#printing-in-a-worker-process). |

## The result

| Member | Meaning |
|---|---|
| `Succeeded` | `true` only when every requested page was rendered and sent to the printer (`Status` is `Ok`). |
| `Status` | A `PrintStatus` value to branch on in code. |
| `Message` | The same outcome in plain language: what happened and, for a failure, what to do next, in English or Spanish. It never contains the text of an exception, so it can be shown to the person who started the print. See [The message and the details](#the-message-and-the-details) and [The language of the message](#the-language-of-the-message). |
| `Details` | Technical text about the cause of a failure, for a log or a support ticket. `null` when there is nothing technical to add, and always `null` after success. Do not show it to end users. |
| `PagesPrinted` | How many pages were sent to the printer. See below. |

### The message and the details

`Message` is always one of the texts listed under [Every status and its message](#every-status-and-its-message). (The one
exception is a [worker process](#printing-in-a-worker-process) that a hostile PDF has taken over: it can send any text.)
Apart from the fixed text it can contain page numbers and page counts, a size limit, values you passed in (the printer
name, the output file path, the paper source name) and the paper source names the printer reports. Those values are not
encoded for HTML, so a web page that shows the message must encode it like any other text. A public web page that must
not repeat its own input, or name the printer's paper sources, should choose its text from `Status` instead.

`Details` is what the person who looks after the program needs:

- When an exception caused the failure, it is the exception's type, message, inner exceptions and stack trace,
  usually several lines. This covers a file or stream that could not be read (missing, access denied or in use by
  another program), a print system that failed, a page that could not be drawn, and anything unexpected.
- When only a Windows error code is known, it is one line, for example
  `OpenPrinter failed with Win32 error 5 (Access is denied.)`.
- When the job exceeds a limit, it is one line with the exact numbers, for example
  `The PDF has 30000000 bytes; the limit is 20971520 bytes (PrintOptions.MaxPdfBytes).` or
  `3 pages x 40 copies = 120 pages; the limit is 100 pages (PrintOptions.MaxPagesPerJob).`
  When a stream does not report its length, the size is only given as "more than" the limit.
- When a worker process failed, it is a sentence or two: how the process ended, with its exit code, and what became of its
  print job. See [The three statuses](#the-three-statuses).
- Otherwise it is `null`: a wrong password, a bad page range, a paused printer or a file that is not a PDF have no
  technical cause beyond what the message says.

Details can name files, folders and internal parts of your program, so write them to a log and do not show them to
end users or in a public web page. The library does not translate them; a text that comes from Windows itself can be
in the display language of Windows. Their exact text can change in any version, so do not parse them.

```csharp
PrintResult result = PdfPrinter.Print(path, options);
if (!result.Succeeded)
{
    ShowToUser(result.Message);
    if (result.Details is not null)
    {
        logger.LogError("Printing {Path} failed ({Status}). {Details}", path, result.Status, result.Details);
    }
}
```

### The language of the message

Messages come in English and in Spanish. The language is `CultureInfo.CurrentUICulture` at the moment the message is
written, the usual .NET rule: any Spanish culture (`es`, `es-PA`, `es-MX`, `es-ES`, ...) gives Spanish, and every other
one gives English. Unless your program sets it, that is the display language of Windows for the account the program
runs under. To choose the language yourself, set the culture before you call `Print`:

```csharp
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("es");               // for the code that runs from here on
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("es");  // or once, at start-up, for every thread
```

(`CultureInfo` is in `System.Globalization`.) An ASP.NET Core application that uses request localisation already has
the user's language there during a request; a job that prints later, on another thread, needs it set again.

- Branch on `Status`, never on the text of the message: the text depends on the language and can be improved in any
  version.
- `Details` is not translated: the UI culture does not change it.
- The Spanish texts are in `es\PDFStream.NET.resources.dll`, which your build puts in a folder `es` next to your
  program. Deploy that folder too: without it the messages are in English, with no error.
- Two settings in a program's own project file take the Spanish messages away. `SatelliteResourceLanguages` without `es`
  in it leaves the folder `es` out of the build. `InvariantGlobalization` set to `true` leaves .NET without any
  language: the messages are then always in English, and `CultureInfo.GetCultureInfo("es")` throws.

### What PagesPrinted counts

- **After success**: every page sent. When the library makes the copies itself (software copies, see
  [Copies](#copies)), that is pages x copies; when the printer driver makes the copies, each page is sent
  once, so it is the number of pages only. `MaxPagesPerJob` always counts pages x copies, so with driver copies
  `PagesPrinted` is lower than the number that was compared with the limit.
- **After a cancellation that ended the job normally**: the exact number of pages sent before printing
  stopped. The job is then finished normally, so those pages do print.
- **After a failure**: 0. A job that fails is aborted and may have been withdrawn from the print queue by
  Windows (check the queue for a job left over), and pages drawn before the failure normally never come out. A cancellation
  that arrives before the first page has been drawn is also reported with 0, and so is a job the print system cancelled by
  itself.
- **After a worker process was ended or ended by itself** (`WorkerFailed`, `TimedOut`, and `Cancelled` when the worker did
  not stop in time): 0, because nobody knows the number. It does not mean that nothing came out: nobody aborted the job in
  the ordinary way, so pages can already have reached the printer, and what is left in the queue can still be finished
  later. See [The print job of a worker that did not finish](#the-print-job-of-a-worker-that-did-not-finish). With
  `WorkerUnavailable`, 0 does mean that nothing was printed.

"Printed" means the pages were really rendered and handed to Windows. It does not mean paper has come out:
a printer that is out of paper or switched off keeps the job in its queue (see
[troubleshooting.md](troubleshooting.md#it-says-printed-but-nothing-came-out)).

## Every status and its message

Each status has a standard message. Where a more specific message can replace it, that message is listed
too; text in angle brackets is filled in for the actual job. These are the English texts. The Spanish ones say the same
and are quoted next to them in [troubleshooting.md](troubleshooting.md); see
[The language of the message](#the-language-of-the-message).

| Status | Standard message |
|---|---|
| `Ok` | The document was printed. All requested pages were sent to the printer. |
| `FileNotFound` | The PDF file could not be found or read. Check that the file path is correct and that this account is allowed to open the file. |
| `InvalidPdf` | The file is not a valid PDF, or it is damaged and cannot be opened. Check that the file is a complete PDF and try opening it in a PDF viewer. |
| `PasswordRequired` | The PDF is protected with a password and none was given. Enter the password in the print options and try again. |
| `PasswordInvalid` | The password given for the PDF is not correct. Check the password and try again. |
| `PrinterNotFound` | No printer with that name is installed on this computer. Check the printer name exactly as Windows lists it, and that the printer is visible to the account running this program. |
| `PrinterUnavailable` | The printer could not be opened, or it does not accept the requested settings. Check that the printer is switched on and connected and that the Windows Print Spooler service is running, then try again or choose different print settings. |
| `InvalidPageRange` | The page range is not valid. Use page numbers starting at 1, separated by commas, and write ranges from the lower to the higher number, for example 1-5, 8, 10-12. |
| `PageNotFound` | The page range includes a page that is not in the PDF. Check the number of pages in the document and choose pages within it. |
| `InvalidOptions` | The print options are not valid, for example the printer name is empty or the number of copies is less than 1. Check the print options and try again. |
| `Cancelled` | Printing was cancelled before it finished, so some pages may not have been printed. Start the job again if the document is still needed. |
| `UnknownError` | Printing failed for an unexpected reason. Try again, and if it keeps happening contact the person who looks after this program. |
| `LimitExceeded` | The document was not printed because it is larger, or has more pages, than is allowed. Choose a smaller document, fewer pages or fewer copies, or ask the person who looks after this program to raise the limit. |
| `WorkerUnavailable` | The separate process that prints the document could not be started or did not answer, so nothing was printed. Try again, and if it keeps happening contact the person who looks after this program. |
| `WorkerFailed` | The separate process that was printing the document stopped unexpectedly, which can happen with a damaged PDF. Pages may already have reached the printer, so check the print queue and the printer before you print again. Open the document in a PDF viewer to check that it is not damaged, and contact the person who looks after this program if it happens again. |
| `TimedOut` | Printing took longer than this program allows, so it was stopped. Pages may already have reached the printer, so check the print queue and the printer before you print again. Choose fewer pages at a time if the document is large, or ask the person who looks after this program to raise the time limit. |

`LimitExceeded` is never returned with its standard message at present: one of the three below always says which
limit it was.

The more specific messages:

| Status | When | Message |
|---|---|---|
| `PrinterUnavailable` | The queue is paused | The printer "&lt;printer name&gt;" is paused in Windows, so the document was not sent. Open the printer's queue (Settings, Printers & scanners), choose Resume, then print again. |
| `PrinterUnavailable` | "Use printer offline" is set | The printer "&lt;printer name&gt;" is set to "Use printer offline" in Windows, so the document was not sent. Open the printer's queue, clear "Use printer offline" in the Printer menu, then print again. |
| `PrinterUnavailable` | Windows reports it not available | The printer "&lt;printer name&gt;" is not available at the moment, so the document was not sent. Check that the printer is switched on and connected, then print again. |
| `PrinterUnavailable` | The printer is being deleted | The printer "&lt;printer name&gt;" is being removed from Windows and no longer accepts documents, so the document was not sent. Choose another printer, or add this printer again, then print again. |
| `PrinterUnavailable` | The queue cannot be opened | Windows could not open the printer "&lt;printer name&gt;", so the document was not sent. Check that the Windows Print Spooler service is running and that the account running this program is allowed to use this printer, then print again. |
| `PrinterUnavailable` | The Print Spooler is stopped | The Windows Print Spooler service is not running, so no printer can be used and the document was not sent. Start the Print Spooler service (in Services, or ask the person who looks after this computer), then print again. |
| `InvalidOptions` | Unknown paper source | The paper source "&lt;name&gt;" is not available on this printer. The available paper sources are: &lt;list&gt;. Use one of these names exactly, or leave the paper source empty to use the printer's default tray. |
| `InvalidOptions` | Unknown paper source, printer lists none | The paper source "&lt;name&gt;" is not available because this printer does not report any selectable paper sources. Leave the paper source empty to use the printer's default tray. |
| `InvalidOptions` | Unusable output file | The output file "&lt;path&gt;" cannot be used. Check that the path is a file name (not a folder) and that the folder it is in already exists. |
| `LimitExceeded` | The PDF is over `MaxPdfBytes` | The PDF is larger than &lt;size&gt;, the largest size this program accepts, so it was not printed. Make the PDF smaller or split it into smaller parts, or ask the person who looks after this program to raise the limit, then print again. |
| `LimitExceeded` | The PDF is 2 GB or more | The PDF is too large to be opened, so it was not printed: only a PDF smaller than 2 GB can be printed. Make the PDF smaller or split it into smaller parts, then print again. |
| `LimitExceeded` | The job is over `MaxPagesPerJob` | This job has &lt;number&gt; pages, counting every copy, and this program allows at most &lt;limit&gt; in one job, so nothing was printed. Print fewer pages or fewer copies, or ask the person who looks after this program to raise the limit, then print again. |
| `UnknownError` | A page could not be drawn | Page &lt;n&gt; of the PDF could not be drawn, so printing was stopped and the unfinished job may have been withdrawn from the print queue. Check the print queue for a job left over from this document and delete it, then open the PDF in a PDF viewer to check that the page is not damaged and print the document again. |
| `UnknownError` | There is no memory for a picture of a page | Page &lt;n&gt; could not be printed: it had to be sent to the printer as a picture, and there was not enough memory to make one. Printing was stopped and the unfinished job may have been withdrawn from the print queue, so check the print queue for a job left over from this document and delete it. Then restart this program, or split the document into smaller parts, and print again. |
| `UnknownError` | A page shares its content with another page and could show its field values | Page &lt;n&gt; was not printed: it shares its content with another page of the PDF, so form field values could have been printed wrongly on it: those of the other page, or its own more than once. Printing was stopped and the unfinished job may have been withdrawn from the print queue, so check the print queue for a job left over from this document and delete it. Then print the pages one at a time, each as a print job of its own, or use a PDF program to flatten the form fields (make them part of the pages) and print the PDF it saves. |
| `InvalidOptions` | The settings in `Worker` are not usable | The settings of the separate print process are not valid, so nothing was printed. The time limit must be 0 (no limit) or more, the memory limit 0 (no limit) or at least &lt;size&gt;, and the path of the worker program must not be empty. Correct these settings and print again. |
| `Cancelled` | A worker process did not react to the cancellation and was ended | Printing was cancelled and had to be stopped in the middle of a page. Pages may already have reached the printer, so check the print queue and the printer before you print again. Start the job again if the document is still needed. |
| `WorkerUnavailable` | The program cannot start itself as a worker | This program is not prepared to print in a separate process, so nothing was printed. Contact the person who looks after this program: it must call PdfPrintWorker.TryRun as the first thing when it starts or, when it runs inside another program such as IIS, name a worker program in PrintWorkerOptions.ExecutablePath. |
| `WorkerUnavailable` | `ExecutablePath` is not an .exe file that exists | The worker program that prints the document was not found, so nothing was printed. Contact the person who looks after this program: PrintWorkerOptions.ExecutablePath must be the path of an .exe file that exists and that this account is allowed to run. |
| `WorkerUnavailable` | The calling thread impersonates another account | Nothing was printed, because this program was acting as another user and a separate print process would print under a different account. Contact the person who looks after this program: it must start the print without impersonating a user, or print without a separate process. |
| `WorkerUnavailable` | The worker program uses another version of the library | The worker program that prints the document does not fit this program, so nothing was printed. Contact the person who looks after this program: both must be built with the same version of PDFStream.NET. |

The checks run in this order, and the first problem ends the call: the options, the cancellation token, the size of
the PDF, opening the PDF, the page range against the real page count, the number of pages against `MaxPagesPerJob`,
the printer and its settings (including the queue state), and then the job itself. With a worker process a few checks
come in between; see [The order of the checks](#the-order-of-the-checks).

## Copies

When the printer driver says it can make the requested number of copies, the library asks the driver for
them and sends each page once. When it cannot (a driver that supports only 1 copy, such as *Microsoft Print
to PDF*), the library sends the whole document again for each copy, in the same print job, so the copies
come out collated and a print-to-file job still produces one file. It never does both, so you never get
copies of copies.

Known limitation: with software copies, duplex on, and an odd number of pages, the next copy starts on the
back of the last sheet of the previous copy. Print one copy per call if that matters for your documents.

## Passwords and "printing not allowed"

A PDF can carry an *open* password (needed to read it) and an *owner* password with permissions such as
"printing not allowed". PDFStream.NET needs the open password when there is one. Owner permissions are ignored:
a PDF that says "printing not allowed" prints anyway, which is what server automation expects. Do not use
PDFStream.NET to enforce a document's permissions.

## Printing to a file

Set `OutputFile` to have the job written to a file instead of sent to the printer's port, for example with
*Microsoft Print to PDF*. The folder must already exist; use a full path (a relative path is taken from the
current folder of the process, which in a Windows service is `C:\Windows\System32`). An existing file is
replaced. An empty text returns `InvalidOptions`; leave the option out (`null`) when you do not want a file.

**Microsoft Print to PDF keeps writing after Print returns.** The print call returns when the pages have been
sent; the driver finishes the file a moment later. Open the file only once it can be opened on its own:

```csharp
/// <summary>Waits until the print system has finished writing the file, or the time runs out.</summary>
static bool WaitUntilWritten(string path, TimeSpan timeout)
{
    DateTime giveUp = DateTime.UtcNow + timeout;
    while (DateTime.UtcNow < giveUp)
    {
        try
        {
            // Opening with no sharing only succeeds once the print system has closed the file.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            if (stream.Length > 0)
            {
                return true;
            }
        }
        catch (IOException)
        {
            // Not created yet, or still being written: try again shortly.
        }

        Thread.Sleep(500);
    }

    return false;
}
```

Treat `false` as a print that failed. In rare cases Windows never writes the file although the result is `Ok`; see
[It says printed but nothing came out](troubleshooting.md#it-says-printed-but-nothing-came-out).

## Cancelling

Pass a `CancellationToken`. It is checked before the PDF is opened, after it is opened, and between pages,
never in the middle of a page. The first page with form fields of a document is the exception that runs
longer: it first finds and copies every form page the call prints (see [Form fields](#form-fields)), which is
one engine call that cannot be interrupted (about 77 ms on x64 and 95 ms on x86 for 500 form pages, as measured in
a review with PDFium 160.0.8165). A job stopped between pages ends normally, so the pages already sent print and
`PagesPrinted` counts them exactly; the status is `Cancelled`.

In [a worker process](#printing-in-a-worker-process) the same happens, and if the worker does not stop in time it is ended
in the middle of the page; see [Cancellation and the time limit](#cancellation-and-the-time-limit).

## Security and limits

Read this before you print PDFs that come from outside your organisation (uploads, e-mail, customer portals).

- **PDFium runs without a sandbox, by default inside your process.** It is the PDF engine of Chrome, but Chrome runs it
  in a sandboxed process of its own; PDFStream.NET calls it directly in yours. A malformed or deliberately hostile PDF
  that triggers a memory fault inside PDFium ends the whole process at once: .NET cannot catch it, no
  `PrintResult` is returned, and a Windows service simply stops (its recovery settings can restart it).
- **A hostile PDF can do more than crash the engine.** A flaw in a PDF engine can let a PDF run code of its own, with
  the rights of the account that prints. Give a service that prints PDFs from outside an account with few rights; see
  [SECURITY.md](../SECURITY.md#what-a-hostile-pdf-can-do).
- **Print untrusted PDFs in a worker process.** Set `PrintOptions.Worker`, with a memory limit and a time limit. A PDF that
  crashes, hangs or eats memory then costs one job instead of your service. A worker is not a sandbox, so the point above
  stays. See [Printing in a worker process](#printing-in-a-worker-process).
- **One hung printer driver stalls every print in the process.** PDFium is not thread-safe, so PDFStream.NET holds
  one lock for the whole process around every PDFium call, including drawing a page onto the printer, which
  runs inside the printer driver. A driver that hangs while a page is drawn keeps that lock, and every other
  print in the same process waits behind it. A worker process with a time limit contains this as well: every worker
  has an engine and a lock of its own.
- **A PDF can be built to make form printing use a lot of memory.** A value that pages inherit from the PDF's
  page tree, written inline instead of as a separate object, is copied once for every page with fields. In a
  test, a 1.2 MB file whose 100 pages with fields inherit an inline list of 100,000 numbers made memory grow by
  about 600 MB while its pages were drawn (measured with PDFium 160.0.8165; a similar file gave about the same
  with 162.0.8244). Ordinary PDFs inherit only a few references this way. A worker process with a memory limit
  contains such files.
- **Nested transparency groups take memory for every level.** The size of a page does not make printing use more
  memory, but its content can. In a test, a page of A4 size with 20 transparency groups inside each other made memory
  grow by about 640 MB on a 600 dpi printer (PDFium 162.0.8244, 64-bit). Ordinary PDFs nest a few levels at most.
  A worker process with a memory limit and a time limit contains such files.
- **Cancellation is checked between pages only.** The token is checked before the PDF is opened, after it is
  opened and between pages. It cannot interrupt a page that is being drawn, a driver that hangs, the opening
  of a very large PDF, or the first page with form fields of a document, whose one engine call copies every
  form page of the job (see [Several threads at once](#several-threads-at-once)). A worker process that does not stop
  within 10 seconds is ended all the same.
- **Keep `Details` out of public web pages.** `PrintResult.Details` can name files, folders and internal parts of
  your program. Write it to a log; show people the `Message` (see
  [The message and the details](#the-message-and-the-details)).
- **Security fixes in PDFium** reach PDFStream.NET through updates of the `bblanchon.PDFium.Win32` package it
  depends on. To report a vulnerability, see [SECURITY.md](../SECURITY.md).

### Limits for programs that print PDFs from others

A program that prints what other people send it should decide how much is too much. Two options do that. Both are off
by default (0), because the library cannot know what is normal for you:

```csharp
PrintResult result = PdfPrinter.Print(uploadedPdf, new PrintOptions
{
    PrinterName = "Warehouse Printer 1",
    MaxPdfBytes = 50 * 1024 * 1024,   // 50 MB
    MaxPagesPerJob = 200,             // pages x copies
});

if (result.Status == PrintStatus.LimitExceeded)
{
    // Nothing was sent to the printer. The message names the limit; the details have the numbers.
}
```

- **`MaxPdfBytes` protects memory and time.** The library holds the whole PDF in memory while it prints, and two copies
  of it for a moment while it opens it. A PDF of exactly the limit is accepted. The size is checked as early as possible:
  - A file over the limit is not read.
  - A stream that reports its length and position is refused before it is read.
  - Any other stream is read until one byte more than the limit has arrived. If you want to use the stream
    afterwards, remember that it has then been read up to that point.
  - A byte array is already in memory, so the limit only saves opening it. Limit the size where you receive the data.
- **`MaxPagesPerJob` protects paper and the print queue.** It counts pages x copies, whoever makes the copies, and it
  counts pages and not sheets, so duplex makes no difference. It also limits what a long `Pages` text can cost: a
  short text such as `"1-9999, 1-9999, ..."` can ask for millions of pages, and with the limit set they are counted
  before a list of them is built.
- **Starting values.** 50 MB and 200 pages are starting points, not measurements. Take the largest document
  you print on a normal day and leave some room, for example twice its size and twice its pages: a real document
  refused is a call to your help desk, and a limit far above anything real still stops the job that would empty the
  paper tray. A PDF of more than 64 MB is also over the copy budget for form pages (see [Form fields](#form-fields)).
- **What they do not do.** A small PDF can still be built to use a lot of memory or to crash PDFium, so the limits do
  not replace a worker process with a memory limit and a time limit. They apply to one call: a program that accepts many
  jobs has to limit their number itself, above all with workers, which take memory for each job.

In messages, 1 MB is 1024 x 1024 bytes, as Windows counts, and a limit that is not a whole number of MB or KB is rounded
down.

Without any limit, a PDF still has to fit in one .NET array of at most 2,147,483,591 bytes, just under 2 GB. A larger file
or stream returns `LimitExceeded` with a message of its own. A program can run out of memory well before that, above
all a 32-bit one; that is reported as `UnknownError`, with an `OutOfMemoryException` in `Details`.

### Values that must not come from an untrusted source

The library uses the options as it gets them. It cannot tell a value you chose from one that a visitor of a web page
typed, so do not pass these on from outside without checking them:

- **`OutputFile`.** Whoever controls it chooses a file that is created, or replaced if it exists, with the permissions of
  the account your program runs under. A network path (`\\server\share\...`) also makes the account connect to that
  server; that happens just before the printer is looked up, so even when the printer does not exist. Build the path
  yourself.
- **The path of the PDF.** Whoever controls it chooses any PDF the account can read, and gets it on paper. A network path
  makes the account connect to the server it names and, unless Windows is set up to prevent it, authenticate to it
  (`LocalService` does so anonymously). A hostile server can misuse such an attempt; Microsoft describes this under
  [Block NTLM connections on SMB](https://learn.microsoft.com/windows-server/storage/file-server/smb-ntlm-blocking).
  For uploaded content, use the stream or byte array overload: they open no file.
- **`PrinterName`.** The name is only compared with the printers installed for the account. A name that is not among them,
  including a network name such as `\\server\printer`, returns `PrinterNotFound` and is never passed to Windows, so it
  cannot make the account connect to that server. But whoever controls the name can choose any printer in that list,
  including network printers the account is connected to and print-to-file printers. Offer a list of your own instead.
- **`Copies` and `Pages`.** Up to 32767 copies of a range that can name every page many times: only `MaxPagesPerJob`
  limits what they add up to. Set it whenever one of the two comes from outside.
- **`Worker.ExecutablePath`.** The program at this path is started, with the rights of your account. Never build it from
  anything that comes from outside, and keep the program in a folder that only administrators can write to.
- **`Worker.MemoryLimitBytes` and `Worker.Timeout`.** They protect you from the PDF, so the one who sends the PDF must not
  choose them. 0 means no limit.

And one value that goes the other way: **`PrintResult.Message` can contain what you passed in** (the printer name, the
output file path, the paper source name), exactly as it was. A web page that shows it must encode it like any other
text; Razor does that by default. See [The message and the details](#the-message-and-the-details).

## Printing in a worker process

Set `PrintOptions.Worker`, and the PDF is opened and printed in a process of its own. Your program starts it for this one
job, it ends with the job, and the call returns the same `PrintResult` as always. It is off by default.

**What it is for.** PDFium is native code. In your own process, a PDF that crashes it ends your program, one that makes it
loop never lets `Print` return, and one that makes it allocate without end takes your program's memory. In a worker
process those three things happen to the worker alone: the call returns `WorkerFailed`, `TimedOut` or `UnknownError`, and
your program goes on.

**What it is not.** A worker is not a sandbox. It runs as the same account, with the same files and the same network. A
hostile PDF that manages to run code of its own can do there what the account can do; see
[SECURITY.md](../SECURITY.md#what-a-worker-process-contains-and-what-not).

**What it costs.** On the PC where it was measured, a worker was ready for its job 0.09 to 0.23 seconds after it was
started, and a job with one simple page took 0.15 to 0.35 seconds longer than without a worker. (The first start after
Windows itself has started was not measured.) The PDF is in memory twice, in your program and in the
worker, and every worker has a .NET and a PDFium of its own.

### Preparing your program

The worker is your own program, started a second time. So the first thing in `Main` has to be a call that does the print
job when the program was started for that, and nothing else:

```csharp
using PDFStream.NET;

public static class Program
{
    public static int Main(string[] args)
    {
        if (PdfPrintWorker.TryRun(args, out int exitCode))
        {
            return exitCode;   // This process was started to print one job, and has done it.
        }

        // The normal start of the program.
        return 0;
    }
}
```

Then print as before, with one more option. `new PrintWorkerOptions()` is enough; the limits are optional:

```csharp
PrintResult result = PdfPrinter.Print(pdfBytes, new PrintOptions
{
    PrinterName = "Warehouse Printer 1",
    DocumentName = "Packing slip 1042",
    Worker = new PrintWorkerOptions
    {
        MemoryLimitBytes = 1024L * 1024 * 1024,   // 1 GB
        Timeout = TimeSpan.FromMinutes(2),
    },
});
```

- **Top-level statements**: make `if (PdfPrintWorker.TryRun(args, out int exitCode)) return exitCode;` the first line. The
  file then has to return a number everywhere, for example `return 0;` at its end.
- **A generic host or ASP.NET Core**: put the call before `Host.CreateApplicationBuilder` or
  `WebApplication.CreateBuilder`. A call that comes later would start the whole host in the worker first.
- **A `Main` without parameters** passes `Environment.GetCommandLineArgs().Skip(1).ToArray()`.
- **Pass the arguments as they came.** When they are not the ones the process was started with, the program counts as not
  prepared, and a print with `Worker` returns `WorkerUnavailable`. That is on purpose: a program that is not prepared
  would do its normal work a second time.
- **Return the exit code.** 0 means that the worker delivered its result, also when that result is a failure; your program
  gets the result from `Print` and not from the exit code. The other numbers are in
  [troubleshooting.md](troubleshooting.md#the-exit-code-of-a-worker-process).

This works however the program is started and published: as an `.exe` or with `dotnet program.dll`, self-contained, and as
a single file. All of these were run on .NET 8 and .NET 10, in 64-bit and 32-bit processes.

### The settings of the worker

| Setting | Default | What it does |
|---|---|---|
| `ExecutablePath` | `null` (this program) | The program to start as the worker: an `.exe` that exists. A relative path starts at the folder of your program, not at the current folder. |
| `MemoryLimitBytes` | 0 (no limit) | The most memory the worker may use. At least 128 MB (134,217,728 bytes). See [How much memory a worker needs](#how-much-memory-a-worker-needs). |
| `Timeout` | `TimeSpan.Zero` (no limit) | The longest the job may take in the worker. See [Cancellation and the time limit](#cancellation-and-the-time-limit). |

Set both limits when the PDFs come from others. Without `Timeout`, a PDF that makes the worker loop still keeps the call
waiting for ever, unless you cancel it.

### A worker program of its own

Some programs cannot be started a second time: one that you cannot change, or code that runs inside a program that is not
yours, such as PowerShell or a web application [inside IIS](services-and-iis.md#a-worker-process-under-iis). They need a
small program for the job. It is a project of its own with `<OutputType>Exe</OutputType>`, a Windows target framework such
as `net10.0-windows` and a reference to the package `PDFStream.NET`, and this is all of its code:

```csharp
using PDFStream.NET;

return PdfPrintWorker.TryRun(args, out int exitCode) ? exitCode : 1;
```

Put everything its build or publish makes into a folder below your program, and name it:

```csharp
Worker = new PrintWorkerOptions { ExecutablePath = @"PrintWorker\PrintWorker.exe" },
```

- **Both programs need the same version of PDFStream.NET.** If they do not fit together, the call returns
  `WorkerUnavailable` and says so. They need not have the same .NET version or the same number of bits.
- **The worker writes the message**, in the language of the thread that called `Print`. For Spanish messages the folder
  `es` has to be next to the worker program too.
- **A 32-bit program should use a 64-bit worker.** A 64-bit worker has far more memory, and a 32-bit one on 64-bit Windows
  prints through a helper of Windows, `splwow64.exe`, which other 32-bit programs of the session use as well and which can
  keep the print job of an ended worker for a long time. In the tests a 32-bit program with a 64-bit worker started no
  such helper.

### The order of the checks

1. The options, and then those in `Worker`: `InvalidOptions`.
2. The cancellation token.
3. The program to start: `WorkerUnavailable`. The call is also refused here when the calling thread impersonates another
   account, because the worker would print as the account of your program.
4. The PDF is read and its size compared with `MaxPdfBytes`.
5. The worker is started, and gets the PDF and the options.
6. In the worker, everything else in the usual order: opening the PDF, the pages, the printer, and the job.

So an unknown printer, for example, is only noticed after the PDF has been read and the worker started. The result is the
same.

### The three statuses

| Status | What happened | What to do |
|---|---|---|
| `WorkerUnavailable` | The worker could not be started or did not get ready, and nothing was printed. | Nearly always a mistake in the set-up. The message says which one, and you can print again without fear of a second copy. |
| `WorkerFailed` | The worker had the job and ended, or sent something that is not allowed, before it gave a result. | Pages can have reached the printer. Look before you print again, and do not try the same PDF again and again. |
| `TimedOut` | The job was not done within `Timeout`, and the worker was ended. | The same. If the document is simply large, allow more time. |

`PagesPrinted` is 0 with all three. `Message` tells a person what to do, and `Details` tells you what happened: the Windows
function that failed, or the exit code of the worker, and after the last two what became of the print job. For example:

```text
The worker process ended with exit code 3221225477 (0xC0000005) before it sent a result. Its unfinished print job 57 was removed from the print queue.
```

Every other status means the same as without a worker, because the worker prints with the same code. An unusual one is
`UnknownError` from a worker that was at its memory limit.
[troubleshooting.md](troubleshooting.md#printing-in-a-worker-process) has every message and its causes.

### Cancellation and the time limit

**Cancelling** works as it does without a worker: the worker finishes the page it is drawing, ends the job normally and
reports the exact number of pages. If it has not done so after 10 seconds (or when `Timeout` is over, if that is earlier),
it is ended, and the call returns `Cancelled` with a message that says so. A token that is cancelled while the worker
starts ends the call at once, with nothing printed.

**`Timeout`** counts from the moment the job is sent to the worker. Two things come before it: reading the PDF, for which
there is no limit, and starting the worker, for which there is a fixed limit of 30 seconds.

**After the time is up**, or after the 10 seconds that follow a cancellation, the worker is ended and its print job
removed. In the tests this took less than 50 milliseconds. The library waits for each of these steps only for a limited
time, and those limits add up to:

| | At most |
|---|---|
| The worker ends when Windows is told to end it, which is the normal case | 25 seconds more |
| Something in Windows, such as a printer driver, holds the process, so that it cannot end | 60 seconds more |

The numbers are the sum of the limits in the code; no job in the tests came near them. A listener for the diagnostic events
runs inside the call, so its own time comes on top.

### How much memory a worker needs

`MemoryLimitBytes` covers all the memory the worker process commits: .NET, the PDF, PDFium and the printer driver. It does
not cover the copy of the PDF in your own program, nor programs the worker starts.

- **128 MB is the lowest limit that is accepted.** The lowest that printed a simple page in the tests was 24 MB in a
  64-bit and 16 MB in a 32-bit worker, so there is some room, but not for much of a PDF.
- **In a 64-bit worker, .NET gets only 75% of the limit** for its own objects, and the PDF is one of them: with a limit of
  128 MB, about 93 MB could be had. So a limit has to be at least a third larger than the largest PDF, before any page is
  drawn.
- **What the pages need comes on top.** [What a page costs in memory](services-and-iis.md#what-a-page-costs-in-memory)
  has a table. When a page with an image mask or a blend mode does not fit, it goes to the printer as pictures of about
  300 dpi, like in any process that is short of memory. With *Microsoft Print to PDF* (600 dpi), a page of A4 size with
  an image mask went as drawing commands with a limit of 512 MB or more, and as pictures with 384 MB or less, in a
  64-bit and in a 32-bit worker.
- **At the limit the worker is refused more memory; Windows does not end it for that.** What follows depends on who asked.
  A PDF whose page unpacks to 400 MB gave `UnknownError` or `WorkerFailed` with limits of 128 and 256 MB, and printed with
  1500 MB.
- **Several workers add up.** The limit is for each one. Eight jobs at a time with a limit of 1 GB can take 8 GB.
- **Take the number from your own documents.** The event `WorkerEnded` has `peakMemoryBytes`, the most memory the worker
  had. Print your largest documents without a limit, look at that number, and leave room above it. See
  [Diagnostics](#diagnostics).

### The print job of a worker that did not finish

When a worker ends in the middle of a job, its print job is left in the queue unfinished. What Windows does with it was
measured with *Microsoft Print to PDF*:

- **64-bit worker**: Windows ended the job itself, within three seconds.
- **32-bit worker on 64-bit Windows**: the job stayed, as "Spooling", for as long as the helper `splwow64.exe` ran, which
  can be until the user signs out. When the helper ended, Windows completed the job with what was there. On a real printer
  that could mean that part of a document comes out much later, perhaps after it was printed again.

So the library removes the job, when it can be certain which one it is. The worker looks at the queue just before and just
after it starts its job, and names the number of the new job when exactly one is new, comes from this computer and this
account and has the document name. After the worker has ended without a result, your program looks at that job again. It
deletes it only if all of this still fits, if it was submitted while the worker existed, and if it is not finished.
`printJob` in the event `WorkerEnded` says what came of it, and `Details` says it in words:

| `printJob` | Meaning |
|---|---|
| `Removed` | The job was deleted. It can stay visible as "Deleting" until Windows lets go of it: in the tests, until `splwow64.exe` ended. It is not printed any more. |
| `AlreadyEnded` | The job was gone, or Windows had ended it. The usual value for a 64-bit worker. |
| `NotIdentified` | It is not certain which job it was, so nothing was touched. |
| `NotRemoved` | Windows did not delete it, or did not answer in time. Windows does not delete a job that it has retained until that job has finished printing. |
| `None` | There was nothing to remove: the worker gave a result, or never got the job. |

**Give every job a `DocumentName` of its own.** Jobs with the same name that start at the same time cannot be told
apart, and then nothing is removed (`NotIdentified`). This is not rare: of 320 jobs that started eight at a time with
the default name, 3 could be told apart. When a new one started every quarter of a second it was 31 of 160, and every
half second 158 of 160. With a name of its own, such as the number of the document, 80 of 80 could be. No worker ever
named the job of another one.

Nothing is removed either when there are more than 1000 jobs in the queue, or when the queue cannot be read. The message of
the result always asks the user to look at the print queue, whatever came of the job.

**What has not been verified.** All of this was measured on one Windows 11 PC with *Microsoft Print to PDF*. Not tried:
physical printers and other drivers, printers shared by a print server (where the server's clock and its way to write the
name of this computer decide whether a job is recognised; when in doubt, nothing is removed), a PC whose name is longer
than 15 characters (the library compares with the short name Windows keeps for it, of at most 15 characters; if Windows
writes another one on the job, nothing is removed and `printJob` is `NotIdentified`), a Windows service, IIS, accounts such
as `SYSTEM`, `NetworkService` or an application pool identity, and an Arm64 PC (the automated tests, which also print through
a worker and remove its unfinished job, passed on GitHub's Arm64 runner).

## Several threads at once

The calls are safe from several threads at once. PDFium, the engine that reads and draws the PDF, is not
thread-safe, so every call into it is made under one lock for the whole process (jobs in
[worker processes](#printing-in-a-worker-process) do not share it). The lock is held for one
engine call at a time (opening the PDF, measuring or drawing one page, closing it), not for a whole job, so
concurrent jobs run side by side and interleave at page level. The first page with form fields of a document
is the exception: it runs one longer engine call that finds and copies every form page the job prints (about
77 ms on x64 and 95 ms on x86 for 500 form pages, as measured in a review with PDFium 160.0.8165), holds the lock
for all of it, and cannot be interrupted by cancellation or by another job. Each call is still its own print job
with its own pages in order; each simply takes longer than it would alone. If you print from many threads (a busy web
server, for example), a queue that prints one document at a time gives steadier timing.

Jobs in worker processes do not wait for each other: every worker has its own engine, so they draw side by side, each
print call on its own thread. Their memory adds up, and a program decides itself how many it starts at a time.

## How pages reach the printer

Each page is drawn by PDFium straight onto the printer's page as drawing commands, which keeps text and
barcodes sharp and the spool file small. In three cases the part of the page that lies on the sheet is sent as
pictures instead:

- the driver refuses the drawing commands;
- the page has an image or a blend mode other than Normal and Multiply, and the memory PDFium may need to draw it as
  commands is not there. This happens mostly in 32-bit processes; pages with only text and lines are never affected;
- the page is printed at `ActualSize` and covers more than one and a half times the printable area, such as an A3
  drawing or a poster on A4 paper. A page of the paper's own size still goes as drawing commands, and so does every
  page with `FitToPage`. US Legal on US Letter paper depends on the printer: it is a picture when the margins the
  printer cannot reach are wide (half an inch), and not when they are narrow (a quarter of an inch).

The pictures have about 300 dpi, or the printer's own resolution when that is lower. That is sharp for text and
barcodes, but the text of such a page cannot be selected or searched when the "printer" writes a PDF. They are made
in strips of at most 16 MB, so a page of 200 x 200 inches needs no more memory than one of the paper's size.
To see which way a page went and why, look at its `PagePainted` event; see [Diagnostics](#diagnostics).

What a page needs in memory depends on the printer's resolution and the sheet, not on the size the PDF gives the page.
A page with an image mask (many scans and logos are stored that way) or with a blend mode other than Normal and
Multiply takes the most, up to 280 MB for A4 at 600 dpi. If you print from a 32-bit process, read
[What a page costs in memory](services-and-iis.md#what-a-page-costs-in-memory).

Before any job starts, the printer's queue is checked: a
queue that is paused, set to "Use printer offline", not available, being deleted, or cannot be opened is
refused with a message naming the cause. A printer that only *reports* Offline is not refused; see
[troubleshooting.md](troubleshooting.md#it-says-printed-but-nothing-came-out).

## Form fields

Filled-in form fields print: text fields, checkboxes, radio buttons, lists and the other fields of an
ordinary PDF form (an AcroForm), with the values they hold. PDFium, the PDF engine, never draws form fields
when it draws a page. So when the first page with fields is about to be printed, PDFStream.NET copies all the pages
with fields that the print call prints, in one go, within its own copy of the PDF in memory, draws the fields
into each copy exactly as they print, and prints the copies instead of the pages. A copy keeps everything its
page shows, including fonts, images and page sizes it takes from elsewhere in the PDF. Before a copy is used,
PDFStream.NET checks that it carries all of the page's fields and looks exactly like the page. If it does not
(this happens on a page with layers that the PDF switches off, because the copy's layers are not the ones the
PDF's layer settings name), the fields are drawn into the page itself instead, which keeps those layers off the
paper. Your file or byte array is never changed, and pages without fields are drawn untouched.

- **Fields print as they print from a PDF viewer.** A field that is not marked for printing (a "screen only"
  field, such as an instruction or a button) stays off the paper.
- **Values come from what the PDF stores.** Each field prints its stored appearance. A field that has a value
  but no stored appearance, and every field of a form that says its appearances must be rebuilt (the form's
  `NeedAppearances` setting, which some form-filling tools set instead of writing the appearance), gets an
  appearance built by PDFium from its value first. No form scripts run, so a value that a script would format
  (a date or currency format, for example) prints as it is stored.
- **XFA forms are not supported.** The PDFium build PDFStream.NET ships is built without XFA. A form made only of
  XFA (a "dynamic" form from Adobe LiveCycle or AEM Designer) has no ordinary fields to print, so only the page
  content prints, which for such forms is often a single "Please wait..." page. A form that carries both kinds
  prints its ordinary fields. Save or print such a form to a plain PDF first.
- If the copy of a page cannot be used for any reason (see the known limitation below), the fields are drawn
  into the page itself instead. Only if that fails too does the page print without its fields, as earlier
  versions printed it. The one thing that stops the job is a page that shares its content with others and
  could show wrong field values, or cannot be given a copy of its own (see "Pages that share one content array" below).
- **A PDF with fields costs a little more.** The pages to be printed are read once more to find the fields,
  each page with fields is drawn twice at low resolution for the check above and read twice more, and until the
  print call returns the copies hold one more copy of what those pages use (their fonts and images, for
  example). What several pages share as separate objects (images, fonts) is copied once, so for those this is
  at most about the size of the PDF file; the exception is described under
  [Security and limits](#security-and-limits). A PDF without fields costs nothing extra.
- **Each page with fields says how it was prepared**, for those who listen: the `FormPagePrepared` event names the way
  and the reason; see [Diagnostics](#diagnostics).
- **The copy budget is 64 MB.** The copies are made only for a PDF of at most 64 MB. For a larger PDF, the
  fields of every page are drawn into the page itself. That is right for most pages; only a page that takes
  fonts or images from the PDF's page tree prints without them (see the known limitation below). Nothing is
  reported as an error: the print succeeds as usual.
- **Form printing relies on a PDFium function marked experimental.** The copies are made with
  `FPDF_ImportPagesByIndex`, which PDFium marks as experimental. It has been tested only with the PDFium build
  PDFStream.NET depends on, from the `bblanchon.PDFium.Win32` package
  ([THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) names the version). If your application uses another
  `pdfium.dll` in which that function is missing or fails, the fields are drawn into each page itself instead:
  they still print, but a page that takes fonts or images from the PDF's page tree prints without them.
- **Pages that share one content array.** Some generators write identical pages once: the pages of the PDF then name
  one and the same `/Contents` array. Drawing the fields into one of these pages, or into its copy, changes that
  array, so the other pages would show those field values too, or their own drawn more than once, which makes a
  see-through field darker each time. PDFStream.NET notices this by counting the objects on the page, which also
  finds a field that leaves no ink, and gives each page concerned a private copy. Every page then prints its own
  values only, each once. Such a PDF can need one private copy for every page with fields, and a page without fields
  needs none.
- **When private copies are not possible, the job stops.** Each time pages are copied, the whole size of the PDF is
  charged to the 64 MB copy budget, so a PDF of 200 KB can have more than 300 private copies and one of 10 MB five
  (the first copy, made for all pages together, is charged too). When the budget does not cover a private copy for a
  page that needs one, or the copy cannot be made, that page is not printed and the job stops. The job also stops when
  the fields of a page have to be drawn into the page itself (because of layers the PDF switches off, for example, or
  in a PDF of more than 64 MB) and the next page to print, with or without fields, shares its content array with that
  page (for one exception, see the known limitation below). The call returns
  `UnknownError` with a message that names the page, and `PagesPrinted` is 0: wrong values are never printed and
  reported as `Ok`. Print the pages one at a time, each with its own call, or flatten the PDF first; see
  [troubleshooting.md](troubleshooting.md#page-n-was-not-printed-it-shares-its-content-with-another-page-of-the-pdf-).
  Pages that do not share a content array are never affected.
- **Content that two pages share can move.** This needs a form page whose whole content is one stream that another page
  also uses, followed there by more content that relies on the scale or position the stream sets. If the fields of
  the form page have to be drawn into the page itself, the rest of the other page can be drawn at another size or
  place, and the print still reports `Ok`. No field value of another page is printed. Print such pages one at a time,
  each with its own call, or flatten the PDF first.
- **Known limitation.** A page that has form fields *and* takes its fonts or images from the PDF's page tree
  instead of carrying them itself, *and* whose copy cannot be used, can print without those fonts or images
  (the fields are then drawn into the page itself, which hides what it takes from the page tree). The copy
  cannot be used, for example, on a page with layers the PDF switches off, on a page that refers to something
  the file does not contain (a damaged PDF), or in a PDF over the copy budget. If such a page also shares
  its content array with other pages with fields (see above), its own see-through fields, such as a highlight, can be
  drawn more than once and print darker, and the print can still report `Ok`. No field value of another page is
  printed. Such files are rare; see
  [troubleshooting.md](troubleshooting.md#form-fields-are-missing-on-the-paper) for a workaround.

## Diagnostics

PDFStream.NET can say what it does while it prints: whether a page went to the printer as drawing commands or as
pictures and why, how a form page was prepared, who made the copies, which Windows function failed with which code, and
how long everything took. It uses the standard .NET way for this, an event source
([`EventSource`](https://learn.microsoft.com/dotnet/core/diagnostics/eventsource)) with the name `PDFStream.NET`. There
is nothing to configure in the library and no logger to pass in: a few lines in your program, or a tool from outside,
listen to that name.

It is off until something listens. The library itself never writes the events to a file and never sends them
anywhere; only your listener or your tool gets them.

### The events

| Number | Name | Level | Payload |
|---|---|---|---|
| 1 | `JobStart` | Informational | A print call started: `job`, `copies`, `toFile` (whether `OutputFile` is set), `input` (`File`, `Stream` or `Bytes`), `scale`, `duplex`, `color` (`PrinterDefault`, `Color` or `BlackAndWhite`). The options are as you gave them, before they are checked. |
| 2 | `JobStop` | Informational | The call is about to return: `job`, `pagesPrinted`, `durationMs`, `pdfBytes` and `pageCount` (the size and the pages of the PDF; -1 when they never became known), `pagesAsCommands`, `pagesAsPictures` (-1 when a worker process ended without saying), `status`, `copiesMadeBy` (`None`, `Driver` or `Library`). |
| 3 | `PagePainted` | Verbose | A page was put on a sheet: `job`, `page`, `bands` (the number of pictures; 0 for drawing commands), `widthPixels` and `heightPixels` (the whole page as placed, in the printer's pixels), `durationMs`, `method` (`DrawingCommands` or `Pictures`), `pictureReason` (see below). |
| 4 | `FormPagePrepared` | Verbose | A page with form fields was drawn for the first time: `job`, `page`, `preparation`, `copyRejection` (see below). |
| 5 | `WindowsCallFailed` | Warning | A Windows function failed: `job`, `errorCode` (0 when Windows gave none), `call` (`OpenPrinter`, `GetPrinter`, `EnumJobs`, `SaveDC`, `OffsetViewportOrgEx` or `StretchDIBits` while printing; with a worker process also the function that could not start, limit or end it, such as `CreateProcess`, or not read or remove its print job, `GetJob` or `SetJob`). The job may go on: a queue whose status cannot be read is printed to anyway. |
| 6 | `JobFailed` | Warning | The job failed, at the end of the call and before its `JobStop`: `job`, `page` (0 when it is not about one page), `errorCode` (0 when there is none), `status`, `failureType` (the type of the exception; empty when there was none). Not raised for `Cancelled`, which is no failure. |
| 7 | `WorkerEnded` | Informational | The worker process of the job is gone, just before the `JobStop`: `job`, `exitCode`, `startMs` (from starting it until it was ready for the job), `peakMemoryBytes` (the most memory it had committed), `outcome` and `printJob` (see below). A number is -1 when it is not known. Only for a job with `PrintOptions.Worker` whose process was started. |

- **`job` ties the events together.** Every print call gets a number of its own, counted from 1 in each process, and has
  exactly one `JobStart` and one `JobStop`, whatever it returns. A call that was already running when the first listener
  came is left out whole. One that comes later, while another is already listening, can get the rest of a running job
  without its `JobStart`.
- **Pages are counted from 1**, as in `PrintOptions.Pages`. `pagesAsCommands` and `pagesAsPictures` count what was put
  on sheets, every copy the library sent included. Unlike `pagesPrinted`, a failure does not set them back to 0.
- **`errorCode`** is the Windows error code, such as 5 (access is denied) or 1722 ("The RPC server is unavailable", which a stopped Print Spooler
  gives), or an HRESULT, a negative number, when that is all the failed call gave.
- **`pictureReason`** is `None`; `DeviceContextRefused` (the page could not be drawn on the printer's device context,
  normally because the driver refused it); `PageFarLargerThanSheet`; or `NoMemoryForBitmaps`. The three reasons are
  explained in [How pages reach the printer](#how-pages-reach-the-printer).
- **`preparation`** is `Copy` (the normal case), `PrivateCopy`, `InPlace` (the fields were drawn into the page itself),
  `DrawnAsItIs` (the page prints without its fields) or `Refused` (the job stops). `copyRejection` is the reason why the
  copy was not used: `None`, `OverBudget` (the 64 MB copy budget), `NotPlanned`, `CopyFailed`, `SizeDiffers`,
  `CopyNotLoaded`, `AnnotationsLost`, `ObjectCountDiffers`, `LooksDifferent` (layers the PDF switches off, for example),
  `FlattenFailed` or `FormHandlingFailed`. See [Form fields](#form-fields).
- **`outcome`** is `Answered` (the worker sent the result of the job, a failure too); `JobNotSent` (it never got the
  job); `Failed` (it ended without a result, or sent something that is not allowed); `TimedOut` (it was ended at the time
  limit); or `EndedAfterCancel` (it was ended because it did not stop in time after a cancellation).
- **`printJob`** says what became of the print job of a worker that ended without a result: `Removed`; `NotRemoved` (it
  could not be removed, or it is not known whether it was); `AlreadyEnded` (it was gone, or Windows had ended it);
  `NotIdentified` (it is not known which job it was, so nothing was removed); or `None` (nothing to do, because the worker
  sent a result or never got the job).

A job in a worker process gives the same events in the same order as one in your process, and your program raises them, on
the thread that called `Print`. Four things are different:

- `pagesAsCommands` and `pagesAsPictures` are -1 when the worker ended without a result. The `PagePainted` events it sent
  before are there all the same.
- What the worker sends is decided when the job starts. A listener that joins in the middle of the job, or asks for more
  detail then, gets no page events for that job.
- `WindowsCallFailed` can name functions that your program called itself, not the worker: those that start and end the
  worker, and `OpenPrinter`, `GetJob` and `SetJob` when its print job was to be removed.
- `failureType` leaves out the type arguments of a generic exception.

The numbers, names and payloads above are kept: a later version can add an event, or a value at the end of a payload.

### What the events never contain

No event contains a printer name, a document name, a file path, a password, a paper source name, text or field values
from the PDF, or the text of `PrintResult.Message`, `PrintResult.Details` or an exception. They hold numbers, the names
of enum values, of .NET types and of Windows functions, and nothing else; a test checks this for a successful job and for
every kind of failure. It is true for a job in a worker process as well: your program checks what the worker sends before
it raises an event. One gap is left there, for a worker that a hostile PDF has taken over: it can put a word of its own,
without spaces, into `failureType`. If you need the message or the details, take them from the `PrintResult`.

### Listening in your program

```csharp
using System.Diagnostics.Tracing;

/// Writes every event of PDFStream.NET as one line.
sealed class PrintDiagnostics(Action<string> write) : EventListener
{
    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "PDFStream.NET")
        {
            // Informational: one start and one stop for every job, and what failed. Verbose adds the pages.
            EnableEvents(eventSource, EventLevel.Verbose);
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventSource.Name == "PDFStream.NET")
        {
            var values = eventData.PayloadNames!.Zip(eventData.Payload!, (name, value) => $"{name}={value}");
            write($"{eventData.EventName} {string.Join(", ", values)}");
        }
    }
}
```

Create one when the program starts and keep it as long as you want to listen; `Dispose` stops it:

```csharp
using var diagnostics = new PrintDiagnostics(line => logger.LogInformation("{PrintEvent}", line));
```

A page then gives a line such as
`PagePainted job=4, page=1, bands=3, widthPixels=120000, heightPixels=120000, durationMs=25.0008, method=Pictures, pictureReason=PageFarLargerThanSheet`.

The listener runs on the thread that called `Print`, inside the call, so keep it quick. A slow one delays its own job, in a
worker process too; it does not hold the lock around PDFium, so other jobs go on. An exception it throws does not reach the print call.

### Collecting from a running program

[`dotnet-trace`](https://learn.microsoft.com/dotnet/core/diagnostics/dotnet-trace) is Microsoft's free tool for this. It
needs no change in the program and no restart:

```
dotnet tool install --global dotnet-trace
dotnet-trace ps
dotnet-trace collect --process-id 1234 --providers PDFStream.NET:0xFFFFFFFFFFFFFFFF:5 --duration 00:00:01:00
```

`ps` lists the programs it can attach to, with their process ids. The number at the end of the provider is the level: 5
is Verbose, 4 is Informational. `--duration` is days, hours, minutes and seconds; without it, the tool collects until you
press Enter. Run it as the same user as the program, or as an administrator. The result is a `.nettrace` file, which
PerfView and Visual Studio open. These tools show `JobStart` and `JobStop` as `Job/Start` and `Job/Stop`.

Before you share a `.nettrace` file, know that .NET itself adds to it: the command line of the program, and the names of
the methods that ran in it. What the section above promises is about the events of PDFStream.NET. If your program takes
a path or a password on its command line, that is in the file.
