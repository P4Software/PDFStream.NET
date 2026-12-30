# Security policy

## Reporting a vulnerability

Please do not report security problems in public issues, discussions or pull requests.

Report them privately through GitHub's private vulnerability reporting on this repository: open the
**Security** tab of [P4Software/PDFStream.NET](https://github.com/P4Software/PDFStream.NET) and choose
**Report a vulnerability** (or go straight to
[the reporting form](https://github.com/P4Software/PDFStream.NET/security/advisories/new)). Only the maintainers and
you can see the report.

Please include:

- the PDFStream.NET version (or commit), the .NET version, the Windows version and the processor architecture;
- what happens (a crash of the process that prints, a hang, a file read or written that should not be, and so on), and
  whether you print in a worker process;
- if you can, a PDF or the steps that reproduce it. A PDF that crashes a print service is often a real
  document: remove anything confidential before you attach it, or describe how to build an equivalent file.

We will answer in the report, keep you informed while a fix is prepared, and credit you in the published
advisory unless you prefer not to be named.

## Supported versions

| Version | Security fixes |
| --- | --- |
| 1.0.0-rc.x and later releases (the latest release on NuGet) | Yes |
| Older releases | No: update to the latest release |
| Builds from source | No: use the latest release, or the latest commit on `main` |

Version 1.0.0-rc.1, the first release of PDFStream.NET (the package `PDFStream.NET`), was published on
[nuget.org](https://www.nuget.org/packages/PDFStream.NET) on 2026-11-21 and is the latest release there. Version
1.0.0-rc.3 is the next one and is not published yet; 1.0.0-rc.2 was never published. The changes in 1.0.0-rc.3 that matter
for security, such as the worker process, the limits for PDFs from others and the newer PDFium build, reach users only
when it is published: 1.0.0-rc.1 has none of them, although this page describes them. Security fixes are released as new
versions on nuget.org, so update to the latest 1.0.0-rc.x (and later the stable 1.0.0) to receive them.

Each new 1.x version contains both builds, `net8.0-windows` and `net10.0-windows`, so its fixes reach both; the
`net8.0-windows` build is planned to be removed in 2.0. These fixes do not cover .NET itself: Microsoft's support for
.NET 8 [ended on 10 November 2026](https://dotnet.microsoft.com/platform/support/policy/dotnet-core), so the .NET 8
runtime no longer gets security fixes from Microsoft. Move a program that runs on .NET 8 to .NET 10.

## Checking where a package comes from

Every version published by the current release workflow gets a build provenance attestation: a signed statement, kept
by GitHub, that the package file with a given SHA-256 was produced by this repository's workflow, and from which commit.
Versions published before that, 1.0.0-rc.1 included, have none. To check a version, download its `.nupkg` from the
[GitHub Release](https://github.com/P4Software/PDFStream.NET/releases) and run, with the
[GitHub CLI](https://cli.github.com):

```text
gh attestation verify PDFStream.NET.<version>.nupkg -R P4Software/PDFStream.NET
```

What this does and does not tell you:

- It proves that this exact file came out of a workflow of this repository, at the commit the statement names, and was
  not changed since. Add `--signer-workflow P4Software/PDFStream.NET/.github/workflows/publish.yml` to accept only the
  release workflow.
- It does not prove that the code is free of faults, only where the file comes from.
- **It does not work on the copy from nuget.org.** nuget.org adds its own signature to
  [every package uploaded to it](https://learn.microsoft.com/nuget/reference/signed-packages-reference), so the file you
  download or restore from there is not the file that was pushed, its SHA-256 is different, and the command above fails
  for it. That failure is expected and is not a sign of tampering. The nuget.org copy carries nuget.org's signature
  instead, which `dotnet nuget verify` checks: it proves that the file comes from nuget.org unchanged, not how it was
  built. If you need the attested file itself, use the one from the GitHub Release.

## PDFium, the PDF engine

PDFStream.NET does not build or change PDFium: it calls the prebuilt `pdfium.dll` from the
[`bblanchon.PDFium.Win32`](https://www.nuget.org/packages/bblanchon.PDFium.Win32) NuGet package. Security fixes in
PDFium are taken by updating that dependency to a newer build and releasing a new PDFStream.NET version. An
application can also reference a newer `bblanchon.PDFium.Win32` directly, which NuGet then uses instead; PDFStream.NET
has only been tested with the version it depends on.

Printing form fields uses one PDFium function that PDFium marks as experimental: `FPDF_ImportPagesByIndex`, which
copies pages within PDFStream.NET's in-memory copy of the PDF. It has been tested only with the PDFium
build PDFStream.NET depends on, which [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) names. With a `pdfium.dll` in
which that function is missing or fails, form fields still print, drawn into each page itself, but a page that
takes its fonts or images from the PDF's page tree then prints
without them; see [Form fields](docs/usage.md#form-fields).

## Where the native DLLs are loaded from

`pdfium.dll` is loaded only from folders that belong to the program, to the .NET it runs on or to Windows: those the
`.deps.json` files lead to, the folder of `PDFStream.NET.dll`, the folder of the running `.exe`, a folder the program
itself has added with the Windows functions `SetDllDirectory` or `AddDllDirectory`, and the Windows system folder,
which only administrators can write to. A single `.exe` that carries the file inside loads it from the folder .NET
extracts it to, by default under the account's temporary folder. The current directory and the folders of `PATH` are
not searched, so a `pdfium.dll` that somebody puts there is not loaded, even when the program has lost its own; the
print then fails with `UnknownError`. For the two Windows DLLs that PDFStream.NET calls itself, `gdi32.dll` and
`winspool.drv`, it names the Windows system folder only; .NET still looks in the folders of the `.deps.json` files
before that. Two things are not covered: whoever can write to the program's own folders can replace any of its files,
so protect them, and a `pdfium.dll` that other code in the same process has already loaded is used again.

## Known limits

The limits that matter for security are in this section. [Security and limits](docs/usage.md#security-and-limits) in the
usage guide has them too, together with those that only concern reliability. A PDF that crashes or hangs PDFStream.NET is
worth reporting as described above, also when it was printed in a worker process.

### What a hostile PDF can do

PDFium is a large native program that reads a complicated format, and it runs without a sandbox: by default inside the
program that calls PDFStream.NET, otherwise in a worker process. A damaged or hostile PDF can

- **crash it**, which ends the process it runs in;
- **keep it busy** for a very long time, or make it take a lot of memory;
- **run code of its own**, if it finds a flaw that allows that. The code then has the rights of the account that prints: it
  can read and change the files that account can, and reach the network as that account.

This says what a flaw in such an engine can lead to. It is not a statement about a particular flaw. Three things reduce
what a hostile PDF can do, and they do not replace each other:

- **Give the program that prints PDFs from outside an account with few rights**: not an administrator, not `SYSTEM`, with
  access to the printer and to the files it needs, and to nothing else. Only this limits code that a PDF manages to run.
- **Print such PDFs in a worker process**, with a memory limit and a time limit; see the next section.
- **Update** PDFStream.NET when a new version brings a newer PDFium; see [PDFium, the PDF engine](#pdfium-the-pdf-engine).

### What a worker process contains and what not

With `PrintOptions.Worker`, the PDF is opened and printed in a process of its own (see
[Printing in a worker process](docs/usage.md#printing-in-a-worker-process)). Your program never gives the PDF to PDFium
then.

| Contained | How |
| --- | --- |
| A crash | The worker ends; your program gets `WorkerFailed`. |
| A hang, also inside a printer driver | `PrintWorkerOptions.Timeout`: the worker is ended. Off by default. |
| Memory without end, such as form pages that inherit a large list, or nested transparency groups | `PrintWorkerOptions.MemoryLimitBytes`. Off by default. |

**It is not a sandbox.** The worker runs as the same account, with the same files, the same printers and the same network.
Code that a hostile PDF runs in it can do everything the account can do, including to your program, which runs as the same
account.

**Programs that the worker starts are neither limited nor ended with it.** The worker is in a Windows job object, and
programs it starts leave that object on purpose. In a 32-bit worker, printing can start `splwow64.exe`, a helper through
which other 32-bit programs of the session print as well. When it was kept inside, ending the worker ended the helper, and
the next ten prints of another program all failed.

**What a worker that was taken over can tell your program.** Nothing it sends is trusted:

- *A result*: only one that such a job can have, with a number of pages that can be right. Its texts are limited in length
  and lose their control characters. So it can lie about whether the document was printed, but not make your program
  do anything. `Message` can then be any text, so encode it in a web page.
- *Diagnostic events*: only the known ones, with values that are possible, and limited in number. One gap is left: the
  name of an exception type (`failureType`) is only checked for its characters, so it can be a word of the worker's choice.
- *The number of a print job*, which your program may remove when the worker ends without a result. Only the number is
  taken. The job is deleted only if it has the document name of this call, was created on this computer by this account
  (Windows gives the name without the domain), was submitted while the worker existed, and is unfinished. Such a worker
  could delete such a job itself.

**How it is started.** The worker inherits no handles, has the Windows system folder as its current directory, and is put
into its job object before it runs its first instruction. Its command line holds only the program, a fixed marker and the
name of the channel. The path of the PDF and its password are not in it: the options and the PDF go over the channel. That is a named pipe with a random name,
open to the same account only, and your program checks that the process which connects is the one it started.
`PrintWorkerOptions.ExecutablePath` is started as a program: keep it in a folder that only administrators can write to.

**Known limits of the worker:**

- If your program itself ends in the instant between creating the worker and putting it into the job object, a suspended
  process stays behind. It has run nothing and does nothing, but it stays until somebody ends it.
- The print job of a worker that was ended can stay in the queue, and part of it can print later: when the job could not be
  recognised for certain, or Windows would not delete it. This concerns mostly 32-bit workers. See
  [The print job of a worker that did not finish](docs/usage.md#the-print-job-of-a-worker-that-did-not-finish).
- Not verified: a Windows service, IIS, the accounts `SYSTEM`, `LocalService` and `NetworkService` and application pool
  identities, printers on a print server, physical printers, drivers other than *Microsoft Print to PDF*, and an
  Arm64 PC (the automated tests, which also print through a worker, passed on GitHub's Arm64 runner).

### Values that must not come from an untrusted source

PDFStream.NET uses the values it is given; checking where they come from is up to the program that calls it.

- `OutputFile`: whoever controls it chooses a file that is created or replaced with the permissions of the account the
  program runs under. A network path also makes the account connect to the server it names.
- The path overload of `Print`: whoever controls the path chooses a PDF the account can read, which is then printed. A
  network path (`\\server\share\...`) makes the account connect to that server and normally authenticate to it. Use the
  stream or byte array overload for uploaded content.
- `PrinterName`: the name is only compared with the printers installed for the account, and one that is not among them is
  never passed to Windows. Whoever controls it can still choose any of those printers.
- `Copies` and `Pages`: only `MaxPagesPerJob` limits how many pages they add up to, and it is off by default. So is
  `MaxPdfBytes`, the limit for the size of the PDF. Set both when you print PDFs from others.
- `Worker.ExecutablePath`: whoever controls it chooses a program that is started with the rights of the account. The two
  limits in `Worker` must not come from the one who sends the PDF either.
- `PrintResult.Message` can contain values the caller passed in, unchanged (the printer name, the output file path, the
  paper source name). A web page that shows it must encode it like any other text.

The reasons, and starting values for the limits, are in the usage guide:
[Values that must not come from an untrusted source](docs/usage.md#values-that-must-not-come-from-an-untrusted-source) and
[Limits for programs that print PDFs from others](docs/usage.md#limits-for-programs-that-print-pdfs-from-others).

### What the diagnostic events contain

PDFStream.NET describes its work in events of the .NET event source `PDFStream.NET` (see
[Diagnostics](docs/usage.md#diagnostics)). They are off until something listens: a listener in the program itself, or a
tool run by the same user or an administrator. The library does not store them and does not send them anywhere.

- They contain numbers (a job number, page numbers, sizes, durations, error codes) and the names of enum values, .NET
  types and Windows functions.
- They never contain a printer name, a document name, a file path, a password, text or field values from the PDF, or the
  text of a message, of `PrintResult.Details` or of an exception. An event that does is a vulnerability: report it as
  described above.
- Both are true for a job in a worker process as well. Your program raises those events itself, after checking what the
  worker sent. The one gap is `failureType` from a worker that was taken over; see
  [What a worker process contains and what not](#what-a-worker-process-contains-and-what-not).
- A trace file from a tool such as `dotnet-trace` also holds what .NET adds, among it the command line of the program.

### Accepted for the first release

Two more limits are known and accepted for the first release:

- **A crafted PDF can make form printing use a lot of memory.** A value that pages inherit from the page tree,
  written inline, is copied once for every page with fields, and the copy budget does not bound it. In a
  measurement, a 1.2 MB PDF with 100 form pages grew memory by about 600 MB (with PDFium 160.0.8165; a
  similar file gave about the same with 162.0.8244). Print PDFs you do not trust in a worker process with a
  memory limit, so that a file like this costs one job and not your service.
- **A PDF whose form pages share one content array can stop a print job.** In such a PDF, drawing the fields of one
  page would also put them on the other pages. PDFStream.NET gives those pages private copies, within a limit of 64 MB
  per document. When that is not possible, the job stops with `UnknownError` and a message that names the page. It
  does not print another page's values. See [Form fields](docs/usage.md#form-fields).

### Memory while a page is drawn

The size a PDF gives its pages does not decide how much memory printing takes, but two limits remain:

- **Nested transparency groups take memory for every level.** In a measurement, an A4 page with 20 groups inside each
  other made memory grow by about 640 MB at 600 dpi (PDFium 162.0.8244, 64-bit). PDFStream.NET sets no
  limit on this by itself. A memory limit on the process bounds it: in a worker process that is
  `PrintWorkerOptions.MemoryLimitBytes`. A process that reaches such a limit can end in the middle of a job, because PDFium
  stops the process when some of its own allocations fail; for a worker that is `WorkerFailed`.
- **A blank sheet with the result `Ok` is still possible in a race.** Before PDFStream.NET sends a page with an image or
  certain blend modes as drawing commands, it checks that the memory PDFium may need can be had, and prints the page
  as pictures of about 300 dpi when it cannot. What is left is that another thread of the program takes the memory
  between the check and PDFium's own allocation. See
  [What a page costs in memory](docs/services-and-iis.md#what-a-page-costs-in-memory).
