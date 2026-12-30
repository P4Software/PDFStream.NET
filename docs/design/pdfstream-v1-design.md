# PDFStream.NET v1: design

Date: 2026-11-20. Status: the design the first release (the release candidate 1.0.0-rc.1, then the stable 1.0.0) is
built to; "v1" in this document and in its file name means that first release. Owner: P4 Software.

## Intent and why

PDFStream.NET is a free, open-source .NET library that prints a PDF, silently, to a Windows printer.
Commercial libraries do this today, but they cost money, often depend on licence keys, or need Adobe
Reader installed. We needed it for our own warehouse software, and decided to build it and give it
away. The first real user is our warehouse software's print service, a Windows service that prints
packing slips and bills of lading to printers at customer sites; every other .NET developer who prints
PDFs from a service or server is the audience.

## Goals

1. **Print a PDF silently** to any printer Windows can see (physical or virtual), from a file path,
   a stream or a byte array. No dialogs, no Adobe, no licence key, no watermark.
2. **Work where servers work**: inside Windows services, scheduled tasks and IIS app pools
   (subject to the printer being visible to that account, which the docs must explain).
3. **Print options**: page ranges, copies, duplex, colour or black and white, scaling to fit,
   paper source.
4. **Password-protected PDFs.**
5. **Failures come back as a result, never an unexpected exception**, with a status and a plain
   language message that says what happened and what to do next. The technical cause, when there is
   one, is kept apart from the message, in `Details`.
6. **Serve the first user**: the warehouse print service switches to PDFStream.NET by changing its single
   print call. This is the acceptance test (see below).
7. Ships as the NuGet package `PDFStream.NET` with the PDF engine inside it.

## Non-goals (not in v1)

- PDF viewer or editor components.
- Linux, macOS or any non-Windows printing (printing goes through the Windows print system).
- Printing through Adobe Reader.
- Printing several documents as one print job.
- Output-tray selection.
- A hosted service, a paid edition, licence keys or telemetry.

## Anti-goals (a failure even if it technically works)

- Any watermark, nag, trial period, expiry or licence key.
- Needing Adobe Reader or any other install on the machine.
- A copyleft or non-redistributable dependency (it would bind every user).
- Network calls or data collection of any kind.
- Reporting success when the printout is blank or wrong. "Printed" must mean pages were really
  rendered and sent.

## Constraints

- **Licence: MIT.** All dependencies must be permissive (MIT, BSD, Apache-2.0)
  and redistributable. Apache-2.0 dependencies (PDFium) require a third-party notices file shipped
  with the package.
- **Engine: PDFium.** MuPDF is rejected because its AGPL licence would force copyleft on everyone.
- Windows only. Targets: `net8.0-windows` and `net10.0-windows` (net10 is what the first user
  runs; net8 is the long-term-support release many developers are still on). Decided on 2026-12-29: 1.x keeps both
  targets, although Microsoft's support for .NET 8 ended on 2026-11-10, because removing one would break the programs
  that use it. `net8.0-windows` is planned to be removed in 2.0.
- Native binaries for win-x64, win-x86 and win-arm64 (x86 matters because older deployments still
  run 32-bit programs).
- Public repository: every commit authored by P4 Software, no secrets, no code copied from any vendor
  or from private applications.
- Everything a person is meant to run (the test-print sample, see below) works by double-click,
  reads a commented `settings.json` next to it, explains every message in plain language and never
  closes before the result can be read.

## Approaches considered

**A. PDFium engine, printing through the Windows print system (chosen).**
Render each PDF page with PDFium straight onto the printer's page (vector quality, small spool
files), through `System.Drawing.Printing.PrintDocument`. PDFium is the renderer inside Chrome:
fast, accurate, permissively licensed. Trade-off: we ship and test native binaries ourselves.

**B. Windows' built-in WinRT PDF renderer.** Nothing native to ship, but it needs Windows 10 or
newer and is unreliable in services and scheduled tasks, which is the main use case. Rejected.

**C. MuPDF or another commercial/AGPL engine.** Excellent quality, but licence terms make it
unusable for a free MIT library. Rejected.

Inside A there are two sub-decisions:

- **How to call PDFium.** Options: an existing .NET binding (PDFiumCore is Apache-2.0 and
  netstandard2.1, with a fork that adds net10), or our own thin wrapper over prebuilt PDFium
  binaries. An internal interface sits in front of the engine (in the code: `IPdfEngine` and
  `IPdfDocument`), so the binding can be swapped without touching the public API. The binding is
  chosen after verifying each candidate's licence file and net10 behaviour (the comparison and the
  outcome are in THIRD-PARTY-NOTICES.md).
- **How to put pixels on paper.** Render directly onto the printer's device context with PDFium's
  printing flag; if a driver refuses, fall back to rendering a bitmap at the printer's resolution (built differently:
  see "Where a page lands, and what it costs" below).
  Both paths must be tested against real printers.

## Public API (design sketch; the code has the final names)

```csharp
namespace PDFStream.NET;

public static class PdfPrinter
{
    public static PrintResult Print(string path, PrintOptions options);
    public static PrintResult Print(Stream pdf, PrintOptions options);
    public static PrintResult Print(byte[] pdf, PrintOptions options);
}

public sealed class PrintOptions
{
    public string PrinterName { get; init; }          // required
    public string DocumentName { get; init; }         // shown in the print queue
    public string Password { get; init; }             // for protected PDFs
    public string Pages { get; init; }                // e.g. "1-5, 8, 10-12"; empty = all
    public int Copies { get; init; } = 1;
    public DuplexMode Duplex { get; init; }           // printer default / none / long edge / short edge
    public bool? Color { get; init; }                 // null = printer default; true / false force it
    public ScaleMode Scale { get; init; }             // fit / actual size
    public string PaperSource { get; init; }
    public long MaxPdfBytes { get; init; }            // 0 = no limit
    public int MaxPagesPerJob { get; init; }          // pages x copies; 0 = no limit
    public PrintWorkerOptions? Worker { get; init; }  // null = print in this process
}

public sealed class PrintWorkerOptions
{
    public string? ExecutablePath { get; init; }      // null = this program, started a second time
    public long MemoryLimitBytes { get; init; }       // 0 = no limit, otherwise at least 128 MB
    public TimeSpan Timeout { get; init; }            // zero = no limit
}

public static class PdfPrintWorker
{
    public static bool TryRun(string[] args, out int exitCode);   // first call in Main
}

public sealed class PrintResult
{
    public bool Succeeded { get; }
    public PrintStatus Status { get; }                // enum, one value per failure reason
    public string Message { get; }                    // plain language: what happened, what to do next
    public string? Details { get; }                   // technical cause for a log, or null; never translated
    public int PagesPrinted { get; }
}
```

`PrintStatus` covers at least: OK, file not found, not a valid PDF, password required, wrong
password, printer not found, printer could not be opened or its settings are invalid, invalid page
range, page does not exist, cancelled, unknown error, limit exceeded, and for a worker process: could not be started,
failed, timed out. The first real user already turns each printing
outcome into a message for its operators; those are the same reasons, so with `PrintStatus` its
mapping is a table lookup.

## v1 scope and release order

- **1.0**: everything in Goals above, the test-print sample, docs, CI. The first NuGet release is the release
  candidate 1.0.0-rc.1; the stable 1.0.0 follows once the remaining manual release checklist rows are verified.
- **After 1.0**: PDF to image (PNG, JPG, multi-page TIFF) reusing the same engine. Kept out of 1.0 so the
  first release is small and proven on printers; the public README says it is planned after 1.0.

No compatibility layer for other PDF libraries' APIs in v1: the first user has a single print call,
which is simpler to change directly.

## Repository layout

```
src/PDFStream.NET/               the library
tests/PDFStream.NET.Tests/       unit and integration tests
tests/PDFStream.NET.TestWorker/  the worker programs of the tests, good and bad
samples/PDFStream.NET.TestPrint  double-click sample: lists printers, prints a chosen PDF
docs/                       usage guide, printing from services and IIS, troubleshooting
docs/design/                this design
.github/workflows/          CI: build and test on windows-latest, pack NuGet
LICENSE  README.md  CHANGELOG.md  THIRD-PARTY-NOTICES.md  THIRD-PARTY-NOTICES-rust-library.html  CONTRIBUTING.md
```

## Acceptance tests

1. **Real print, verified.** Print a multi-page PDF to *Microsoft Print to PDF* and confirm the
   output has the right page count and is not blank (count non-white pixels; do not trust the
   status alone).
2. Page ranges, copies, duplex and colour options reach the printer settings.
3. Password-protected PDF: right password prints; wrong or missing password returns the right status.
4. Bad input (missing file, garbage bytes, unknown printer) returns a status and message, never throws.
5. Runs from a Windows service and from a scheduled task under a normal service account.
6. x64, x86 and arm64 packages load and print.
7. **First-user switch**: the warehouse print service's single print call is changed to PDFStream.NET
   and, on one real PC, packing slips and bills of lading print correctly and look the same as
   before. Done only when the printouts have been checked on paper by eye.
8. The package contains no keys, no telemetry, and the licence file and third-party notices.

## What the first user needs

- **Call shape today.** One call per document: the PDF as a byte array, a printer name, an empty
  password and a document name. It sets no paper size, orientation, margins, tray, duplex or copies,
  so the printer's own defaults apply. PDFStream.NET's defaults must therefore be: printer defaults for
  everything (colour included: `Color` stays `null`, which leaves the printer's own colour setting,
  unless the caller sets it), and the page scaled to fit the printable area and rotated to match the paper
  (the safest match for packing slips and bills of lading; acceptance test 7 is judged by eye against
  the old output).
- **Hosting.** A Windows service at customer sites, printing to the document printers there, so
  acceptance test 5 (service account) is the real deployment, not an edge case. Label printing is
  out of scope.
- **Printer names.** Accept exactly the names Windows returns for installed printers, including
  network names such as `\\server\printer`.
- **Status messages.** The service turns each printing outcome into a message for its operators;
  with `PrintStatus` that becomes a one-to-one table lookup.

## Design decisions

- **Concurrency.** PDFium is not thread-safe, so the library takes a process-wide lock around every engine call. (Jobs
  in worker processes have an engine and a lock each; see "Worker process" below.) Calls from several threads are
  safe. The lock is held for one engine call (opening the PDF, measuring or drawing one page, closing it), not for a
  whole job, so concurrent jobs run side by side and interleave at page level; each stays its own print job. The one
  exception is the first form page of a document: its engine call finds and copies every planned form page, so it is
  longer (about 77 ms on x64 and 95 ms on x86 for 500 form pages, measured in review with PDFium 160.0.8165), holds
  the lock throughout and cannot be interrupted. Documented.
- **Cancellation.** Every overload takes an optional `CancellationToken`. `Cancelled` means the token fired or the job
  was cancelled before it was sent. `PagesPrinted`: after a cancellation that ended the job normally it is the exact
  number of pages sent, and those pages print; after any failure it is 0, because an aborted job may have been
  withdrawn from the queue and the pages drawn before the failure normally never come out (for a worker process that
  was ended it is 0 because nobody knows the number). The token is checked between pages, so it cannot interrupt the
  first form page's longer engine call either.
- **Printer state before printing.** A job is refused with
  `PrinterUnavailable` and a message naming the cause only when the queue is paused, set to "Use Printer
  Offline", not available, being deleted, or cannot be opened (a stopped Print Spooler included). An
  "Offline" status alone is not refused: network printers often report it through SNMP while they print
  normally. A printer that really is switched off therefore queues the job until it comes back.
- **Printing to a file without a dialog.** *Microsoft Print to PDF* shows a Save As dialog unless
  told where to write. `PrintOptions` gets an optional `OutputFile` (print to file). This is also a
  useful feature and what the tests use to run unattended.
- **Limits for untrusted jobs.** Decided on 2026-12-29: `MaxPdfBytes` and `MaxPagesPerJob` are opt-in and off by default
  (0), because the library cannot know what is normal for a program and a limit switched on by an update would refuse
  jobs that print today. Both, and a PDF of 2 GB or more (one .NET array), report one status, `LimitExceeded`, added at
  the end of the enum so that the numbers in compiled programs stay right; the message and `Details` say which limit it
  was. The size is checked before anything is read where the length is known, otherwise while reading, up to one byte
  past the limit. The pages are counted once the range is known to be valid, before the list of pages is built and
  before the printer list is read, so a refused job never touches the print system. Pages are multiplied by `Copies`
  whoever makes the copies, because the paper is the same. The limits do not replace a worker process for hostile PDFs.
- **Where the native DLLs come from.** Decided and built for 1.0. A service often runs with a current directory and a
  PATH that others can write to, and Windows' ordinary search order ends there: without a restriction, a program that
  had lost its pdfium.dll loaded one from either place (measured on .NET 8 and 10, x64 and x86). So the assembly carries
  `DefaultDllImportSearchPaths` with `AssemblyDirectory | ApplicationDirectory | UserDirectories | System32`, and the
  imports from gdi32.dll and winspool.drv carry `System32` alone, which replaces it. On the assembly, because an import
  that is added without an attribute is then restricted as well. .NET always looks first in the folders of the native
  files the program's .deps.json lists, whatever the attribute says; that is how the `runtimes` folder is found, and why
  `System32` alone does not rule out a winspool.drv in such a folder. `AssemblyDirectory` is for a pdfium.dll next to
  PDFStream.NET.dll; alone it is not enough, because .NET 8 then still makes the ordinary search (.NET 10 does not).
  `ApplicationDirectory`, the folder of the .exe, switches the ordinary order off and was part of it. `UserDirectories`
  keeps programs working that name a folder with `SetDllDirectory`. `System32` is there for the DLLs pdfium.dll imports:
  on .NET 8 the values also apply to those when pdfium.dll is found through `AssemblyDirectory`, and without it an
  import that is not one of Windows' known DLLs was not found (measured with another DLL; the bundled build imports only
  known ones). A pdfium.dll in the system folder can be loaded as well, as before; only administrators can put one
  there, and they can replace the program's files anyway. The four values are written out instead of `SafeDirectories`,
  which stands for the last three, so that each has its reason next to it. Left out on purpose:
  `UseDllDirectoryForDependencies`, with which the ordinary order comes back (measured: Windows refuses the flag for a
  name without a path, and .NET tries again without any). `NativeImportTests` checks every import, and
  `PlantedEngineTests` starts a program without its pdfium.dll next to a planted one.
- **Hardware and CI.** x64 build, tests and a real print to PDF run in CI on `windows-latest` if
  the runner has the driver; if it does not, those tests move to a manual checklist. CI also runs the
  tests in a 32-bit process and on an Arm64 runner. Printing from x86 and arm64 to real printers, and
  Windows-service and scheduled-task checks are a manual checklist run on real machines before each
  release, and the release notes say which were run. We do not claim what was not verified.
- **Owner permission flags** (a PDF that says "printing not allowed"): ignored in v1, which matches
  what the commercial libraries do and what server automation expects; documented clearly.
- **Form fields.** PDFium's page-drawing calls never draw form fields, so pages with fields are flattened
  before they are drawn, inside PDFStream.NET's private in-memory copy of the PDF. Flattening a page in place is
  wrong when the page inherits its /Resources: `FPDFPage_Flatten` creates an empty /Resources on the page, which
  hides the inherited fonts, images and XObjects. So the pages with fields among the pages a print job draws are
  copied to the end of the document first, in one `FPDF_ImportPagesByIndex` call with the document as source and
  destination (the import writes each page's inherited Resources, MediaBox, CropBox and Rotate onto its copy),
  and the fields are flattened into the copies, which are drawn in place of the pages. One call, not one per
  page: every call clones everything a page can reach, so one call per page multiplied a shared resource
  dictionary by the number of form pages (40 pages sharing 8 MB of images grew memory by about 290 MB, and a
  500-page job in a 32-bit process did not finish), while one call clones what the pages share once (14 to
  17 MB for the same 40 pages; all measured with PDFium 160.0.8165; with 162.0.8244 one call took 6 to 9 MB).
  This one call is made at most once per document, and only for a PDF of at most 64 MB (the copy budget: PDFium does
  not report what the copy costs, so the file size stands in for it). A copy is
  used only if it carries as many annotations as its page (the import drops a whole /Annots array when one
  entry is a damaged reference, and the pixel check cannot see fields) and draws exactly the same pixels as the
  page in a low-resolution comparison. The comparison catches what depends on object identity: the copies' OCG
  objects are new, so a layer the catalog switches off would show. It cannot see a difference that leaves no ink, so
  the copy must also have as many page objects as its page (see "Shared /Contents array" below). Every
  copy that is missing or cannot be used falls
  back to flattening into the page itself: the fields print, and a page that inherits its /Resources loses them
  as it did before the copy existed (the documented limitation). Only when that fails too is the page drawn as
  it is. `FPDF_FFLDraw` was not used because it draws only into a bitmap, so the device-context path would no
  longer be vector. `FPDF_ImportPagesByIndex` is marked experimental in `fpdf_ppo.h` and verified only with the
  bundled build, which THIRD-PARTY-NOTICES.md names. Costs and gaps: the pages to print are read once more
  to find the fields, and each form page is drawn twice at low resolution for the comparison; a value a page
  inherits inline rather than as a
  separate object is cloned onto every copy, which the budget does not bound (in a test, a deliberately
  inflated inline dictionary grew memory by about 600 MB for 100 form pages, with PDFium
  160.0.8165 and with 162.0.8244); XFA-only forms are not supported (the bundled PDFium has no XFA). **Shared
  /Contents array.** Pages may name one and the same indirect /Contents array. `FPDFPage_Flatten` adds its drawing
  (`/FFTn Do`, after the first free name of the /XObject dictionary) to that array in place, so every page that
  uses the array draws that field as well when it also shares the dictionary. The copies of the one import call share
  the cloned array in the same way. In 1.0.0-rc.1 (and in 1.0.0-rc.2, which was never published and has the same
  library code) this printed other pages' values with status Ok; 1.0.0-rc.3 fixes it. It happened not only
  with three or more form pages as first documented: a blank field hid the change from the pixel comparison, and a
  page without fields showed the fields of a form page that was flattened in place. Decided and built for 1.0:
  (1) a copy is used only if `FPDFPage_CountObjects` gives the same number for it as for its page; a flatten always
  adds an object to sound content, with or without ink. After its own flatten the copy may have at most one object
  more: pages with a resource dictionary each (their own, or one they inherit inline) give the drawing another copy
  left in the shared array no meaning until their own flatten uses the same name, and then draw their own fields once
  more with every flatten (measured: a 30% black field had grey 179, 125, 87 and 61 on pages 1 to 4). A copy carries
  its resources on itself, so nothing hides the extra object. "At most" and not "exactly", because damaged content
  (a string that is never closed, for example) can swallow the drawing: the flatten then adds nothing, the fields are
  missing as they always were, and the page need not share anything. (2) A copy rejected for that reason is replaced
  by a private one, a second import call with that page alone, whose content array nothing else uses. When none can be
  made (budget used up, or the call fails), the page is refused and not flattened in place: its array is known to be
  shared, so that would change the other pages for certain, and could drop what the page draws through inherited
  resources without a trace. A private copy that was made but cannot be used (layers, for example) still leads to the
  in-place path. A copy that is changed after it was
  prepared is replaced in the same way when it is drawn again. Budget rule: every import call, the first included, is
  charged the size of the PDF, and another one is made only while (calls made + 1) x size <= 64 MB. (3) A guard:
  flattening in place, still the last resort, is the only step that changes other original pages, so the objects of
  all planned pages are counted before it is done for the first time, and a page is drawn only while it has the number
  it had when it was read or prepared. Otherwise the job is aborted with UnknownError and a message of its own.
  A page flattened in place may also have at most one object more than before; otherwise it draws its own fields more
  than once, which cannot be undone, and it is refused in the same way. Failing is right here: wrong data on a form or
  label, reported as success, is worse than no print. What is left is
  that failure, when the budget does not cover the private copies or a page needs the in-place path. The message
  advises to print the pages one at a time, which always works because every job opens the PDF afresh. Pages with
  content arrays of their own are never affected. Not covered: a content stream that is the whole content of one page
  and also part of another page's array. Flattening the first page in place wraps that stream in `q`/`Q`, so if it
  leaves the graphics state changed on purpose, the rest of the other page is drawn at another size or place. No field
  value moves to another page, and the object count does not show it. Also accepted: a page that inherits its
  /Resources loses what it draws through them when it is flattened in place, and the objects lost can hide the ones
  gained, so on such a page a see-through field of its own can still be drawn more than once and print darker (with one
  inherited image, page 2 is drawn at grey 125 and page 3 is refused). Finding that would take three more native
  functions and a guess based on object bounds, for a page that has already lost part of its content. `PdfiumAssumptionTests` pins what this needs
  from PDFium and `SharedContentArrayTests` the result. If reloading the flattened page or copy
  fails after a flatten, the unflattened page is drawn with blank form fields and status Ok; this is accepted
  because the same page index loaded moments earlier.
- **Where a page lands, and what it costs.** Decided and built for 1.0, from PDFium's source at chromium/8244
  (`fpdf_view.cpp`, `cpdf_page.cpp`) and from measurements with PDFium 162.0.8244. `FPDF_RenderPage` draws most pages
  straight onto the device context, but a page with an image mask or with a blend mode other than Normal and Multiply
  goes into a bitmap of the page's full size (4 bytes for every device pixel) at the offset it was given, then for a
  printer into a second one, and that is put on the device context at (0, 0). Two things follow. (1) Cropping: a page
  that does not start in the corner of the printable area lost a strip as wide as its offset, or everything, with status Ok.
  So the origin of the device context is moved instead, and PDFium always draws at (0, 0); pages it draws
  directly land on the same pixels as before (tested). (2) Memory: at actual size those bitmaps grew with the page the PDF
  declares, without limit. PDFium has no public function that tells exactly these pages apart, so the rule is about
  size only: the device context is used while the page as placed covers at
  most 1.5 times the printable area, which bounds the cost at 12 bytes for every device pixel of the area. 1.5 lets the
  paper's own size through, and US Legal on US Letter when the printer's margins are narrow (1.42 with a quarter of an
  inch, 1.59 with half an inch), and stops the next paper size, which is 2.0. Every larger page, and every page
  a driver refuses, is drawn with `FPDF_RenderPageBitmap` as pictures of its visible part, in bands of at most 16 MB. A
  picture pixel is a whole number of device pixels, at 300 dpi or a little more, counted from the corner of the page, so
  bands join without a gap or an overlap. PDFium moves points of paths more than 32,000 pixels from the bitmap's
  corner (measured), so for pages of about 200 inches or more the picture pixels get larger. Accepted: what
  PDFium draws inside a band is not always identical to the same rows of one large picture. An edge of any shape that
  falls exactly on a pixel boundary, or a baseline exactly between two rows, can sit one picture pixel (1/300 inch)
  apart in two bands, and so can a line of text on a page of 200 inches; soft edges of slanted shapes and
  glyphs differ slightly. The likely cause is rounding in single precision, which depends on where the bitmap begins. The font and image
  caches and nested transparency groups still cost what the content asks for. **Memory check.** When the second
  bitmap cannot be allocated, or GDI has no room to pass the picture on, PDFium ignores the failure and returns success,
  and the sheet stays blank (reproduced in a 32-bit process short of memory). So just before the drawing, under the
  same lock, four blocks of 4 bytes for every device pixel are allocated together and released, and when they cannot be had the
  page goes as pictures. Four, because two (PDFium's own) and three were measured to be too few; GDI's share is not
  documented. They come from the process heap, as PDFium's do (its build has no PartitionAlloc). The check is made only
  for a page that may take the bitmap path, otherwise plain text pages would turn into pictures in a 32-bit process on a
  1200 dpi printer: `FPDFPage_HasTransparency` returns exactly the blend mode flag, and a page with an image mask always
  has an image among its top-level objects, because PDFium's parser notes the mask only after adding that image and does not
  pass on the masks of forms, patterns and glyphs. `PdfiumAssumptionTests` pins both. What is left is a race: another thread
  of the program can take the memory between the check and PDFium's own allocation.
- **Diagnostics.** Decided on 2026-12-29: the library reports its decisions, failed Windows calls and durations as
  events of one `EventSource` named `PDFStream.NET`. **Not a logger interface**, because that would need a new parameter
  or a global setting in the public API and a dependency (`Microsoft.Extensions.Logging.Abstractions`), while an event
  source is part of .NET, can be listened to in a program that is already running and was never prepared for it, and
  costs next to nothing while nobody listens: a job asks once, at its start, whether something listens, and carries no
  report if not. **Privacy:** no event contains a printer name, a document name, a path, a password, anything read from
  the PDF but its size and page count, or the text of a message or an exception, so that a trace can be sent to somebody
  who may not see those. Numbers and the names of enum values, types and Windows functions are allowed. A test puts
  markers in all of the forbidden values and runs a success and every status a call can fail with. **Numbering:** every
  print call that is listened to gets the next number in the process, which is in all its events. The number and the
  counts travel in an internal record (`JobReport`) that is passed down explicitly, and the last events of a job are
  made from that record alone, so they could also report a job that ran in another process. Event numbers, names and
  payloads are fixed: a payload only grows at its end, and what has to change otherwise gets a new number. Events are
  raised outside the PDFium lock, because a listener runs inside the call that raises them.
- **Worker process.** Decided and built on 2026-12-29. A crash in PDFium ends the process it runs in, and .NET cannot catch
  it, so the only way to survive one is another process. **Opt-in** (`PrintOptions.Worker`), because it costs time and
  memory and because the program has to be prepared. **One process for each job**, not a pool: a job that spoils its
  process then spoils nothing else, and there is no state to keep right. Measured on one PC, a simple page took 0.15 to
  0.35 s longer (medians, four combinations of framework and architecture), 0.09 to 0.23 s of it until the worker was
  ready. **The program itself is the worker**, so that nothing more has to be deployed. It must never do its normal work a
  second time, so it is only started when it has called `TryRun` with exactly the arguments the process was started with,
  and only when the running process is its own executable, which rules out IIS, PowerShell and test hosts. They name a
  program in `ExecutablePath`. The library ships none, because it would be needed for each architecture and framework,
  and is one line of code.
  - *Starting.* `CreateProcessW` instead of `System.Diagnostics.Process`, which on .NET 8 and 10 can neither start a
    process suspended nor keep it from inheriting handles (a child really did inherit one). The worker is created
    suspended, put into a job object and then resumed, so it never runs without its limits. The job object ends it with
    the last handle, so also when the program crashes. If any step fails, there is no print.
  - *Silent breakaway.* Programs the worker starts leave the job object. Measured with a 32-bit worker in a logon session
    of its own: without breakaway, the `splwow64.exe` it started was in the job object and ended with it, and the next 10
    of 10 prints of another 32-bit program failed. With breakaway, all 12 worked. The price: what a worker starts is
    neither limited nor ended.
  - *Channel.* A named pipe for the current user only, with 128 random bits in its name; the program checks that the
    process that connects is the one it started. The command line shows only a marker and that name. Everything goes over
    it in frames: a type, a length, the content. Lengths are checked before memory is taken. The first frame is the
    protocol version, now 3; it rises with every change of a frame, because a separate worker program can have been built
    with another version of the library.
  - *The reply is untrusted input.* A hostile PDF can have taken the worker over. The reply may only hold a result such a
    job can have; texts are limited and lose their control characters; anything else is `WorkerFailed`. What the program
    can check only itself (the program to start, the size of the PDF, the options) it checks before.
  - *Events.* A worker raises none. It sends them, one frame each, before the job goes on, and the program raises them on
    the calling thread after checking them. So a listener sees one source and one numbering, and gets the events before a
    crash. The number of events is limited.
  - *Time.* `Timeout` counts from sending the job, so a slow start does not use it up; the start has 30 s of its own.
    After a cancellation the worker has 10 s to finish its page, a third of the 30 s a .NET host gives its services to
    stop by default. After the end: at most 10 s for the process to be gone, 5 s for what is still in the channel (and
    5 s for a read that is under way), 10 s for the print job, 5 s for the last reads. That is 25 s at most when the
    process ends at once (each phase then normally takes no time worth mentioning). If it cannot be ended, the wait of
    10 s is made up to four times, which gives 60 s. So a cancelled call normally ends within those 30 s, but the
    limits alone do not promise it.
  - *Memory.* The limit is that of the job object for one process. The lowest accepted, 128 MB, is about five times what a
    simple page needed (it printed with 24 MB on x64 and 16 MB on x86, and not with 20 and 12). On 64-bit, .NET takes 75%
    of the limit as its heap limit (96 MB of 128; 93 MB could be had). With a page that unpacks to 400 MB, limits of 128 and
    256 MB gave `UnknownError` or `WorkerFailed`, and 1500 MB printed.
- **The print job of a worker that was ended.** Windows withdraws the unfinished job of a 64-bit program within
  seconds. The one of a 32-bit program on 64-bit Windows stays, because `splwow64.exe` holds it (inferred: it goes
  when that process ends), and is then completed with what was there. An ordinary 32-bit program that is ended leaves
  the same behind, so it is not the worker's doing. The library removes the job, for which it needs its number.
  `StartDoc` returns it, but .NET calls `StartDoc` and does not pass it on. **Not calling `StartDoc` ourselves**: that
  would replace .NET's print controller on the path every job takes, for a rare case. So the worker lists the queue
  just before and just after the start, and claims a job only if exactly one is new with this document name, account
  and computer. The program believes only the number and compares all of it again, with the time and the state, before
  it deletes (`JOB_CONTROL_DELETE`), and reads the job once more afterwards, because Windows can accept the deletion
  and not carry it out. In-process jobs do not do any of this. **Measured under load:** eight jobs at once with the
  default name on *Microsoft Print to PDF*, 5 to 20 rounds of each kind on x64 and on x86. Started at the same moment, 3 of 320 were
  claimed; a quarter of a second apart, 31 of 160; half a second apart, 158 of 160; with a name of their own, 80 of
  80. None of the 204 jobs with the default name that were claimed while others started was claimed wrongly or twice.
  The time between the two lists is that of `StartDoc`, which by these numbers can take some tenths of a second
  when several jobs start. A lock between the workers of one account around those few steps would make the claim
  certain with equal names as well; not built.
- **Known limits of the worker.** (1) If the program dies between creating the worker and putting it into the job
  object, a suspended process stays. Naming the job object in the creation attributes could close the gap; not tried.
  (2) A job that is not recognised, or that Windows retains, stays in the queue; mostly with a 32-bit worker. (3) If
  the worker's own job is not in the list yet while another new one looks the same, the wrong one would be claimed; it
  has not been seen, and a `DocumentName` of its own rules it out. (4) For a print server, the submission time is
  presumably that of the server's clock, and the computer name could be written in another way; if either differs,
  nothing is removed. The same goes for a PC whose name is longer than 15 characters: the name on the job is compared
  with `Environment.MachineName`, the NetBIOS name, which has at most 15, and what Windows writes on a job of such a PC
  has not been seen. (5) The account names compared for `SYSTEM`, `NetworkService` and application pool identities
  are what .NET says about the account; what Windows writes on their jobs has not been seen. (6) A worker that was
  taken over can choose a word for `failureType`. Accepting only types the program can find would lose honest ones it
  has not loaded. (7) A generic exception type loses its type arguments in `failureType`.
- **Publishing.** CI builds and packs the NuGet package; publishing a release is a manual step by a
  maintainer with the project's NuGet account. Copyright holder is P4 Software.

## Chosen during implementation

- Choice of PDFium binding, after checking each candidate's licence and net10 support.
- Exact public type and member names; internal structure; test framework.
- Details of the print path (device-context rendering vs bitmap fallback) and which drivers need
  the fallback.
- The wording of messages (plain language, in English and Spanish; the UI culture of the calling program chooses, and
  the texts are in resource files).
- CI and NuGet publishing mechanics.

## Open questions

1. **Funding and sustainability** of the project (open since 2026-11-20; does not block 1.0).
2. **NuGet package ID**: decided on 2026-11-21: the package is `PDFStream.NET` (capital NET, like the owner's
   SheetStream.NET; the owner's final decision), the only name shown on nuget.org; the assembly (`PDFStream.NET.dll`)
   and the C# namespace (`PDFStream.NET`) carry the same name, before any user depends on the library. NuGet looks
   package IDs up without regard to case but keeps the capitalisation of the first publish for good, which is why
   the spelling is fixed before the first release. Checked on 2026-11-21: nuget.org has no package with this ID (its
   package content API, which takes the ID in lowercase, answered 404 Not Found for `pdfstream.net`), so it is free
   until someone publishes one. (Plain `PDFStream` was also free on 2026-11-20, but it is no longer the chosen ID.)
