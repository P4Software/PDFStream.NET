# PDFStream.NET

**Silent PDF printing for .NET on Windows.** Send a PDF to any printer Windows can see in one call: no print
dialog, no Adobe Reader, no licence key.

[![NuGet](https://img.shields.io/nuget/vpre/PDFStream.NET?label=NuGet&color=0A5FAD)](https://www.nuget.org/packages/PDFStream.NET) [![Licence: MIT](https://img.shields.io/badge/licence-MIT-0A5FAD)](https://github.com/P4Software/PDFStream.NET/blob/main/LICENSE) [![Platform: Windows](https://img.shields.io/badge/platform-Windows-0A5FAD)](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#requirements) [![.NET 8 and 10](https://img.shields.io/badge/.NET-8%20%7C%2010-0A5FAD)](https://dotnet.microsoft.com/download)

> **Release candidate.** The library is complete and its automated tests pass. Some manual release checks are
> still open; the **Status** section below says exactly what has and has not been verified.

## Why PDFStream.NET

- **Free and open source.** MIT licence: use it in personal, commercial and closed-source software, with no fees.
- **Nothing to activate.** No licence keys, watermarks, expiry dates, telemetry or network calls.
- **Nothing else to install.** No Adobe Reader or other PDF viewer: the PDFium engine comes with the package.
- **Made for unattended printing.** Background jobs, Windows services and servers that print with nobody at the
  screen.
- **Plain-language results.** Bad input and printer problems come back as a status and a message that says what
  went wrong and what to do next, in English or Spanish, not as exceptions.

## Features

| Feature | Details |
| --- | --- |
| **Input** | A file path, a `Stream` or a `byte[]` |
| **Printers** | Any printer Windows lists, local or network (`\\server\printer`), including virtual printers such as *Microsoft Print to PDF* |
| **Options** | Page ranges (`"1-3, 7"`), copies, duplex, colour or black and white, fit to page or actual size, paper source, print to a file, limits for the size of a PDF and the pages of a job |
| **PDFs** | Password-protected PDFs; filled-in form fields (AcroForm) print with their values |
| **Results** | `PrintResult`: a `PrintStatus` to branch on, a message for people in English or Spanish, technical details for a log, and the number of pages sent |
| **Diagnostics** | [Events for the standard .NET tools](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#diagnostics) about each job and page, without names, paths or content; off until you listen, and never sent anywhere |
| **Threads** | Safe to call from several threads at once |
| **Worker process** | Optional: prints in a process of its own, with a memory limit and a time limit, so that a PDF that crashes or hangs the engine does not take your program with it |
| **Cancelling** | An optional `CancellationToken`, checked between pages |
| **Engine** | PDFium, the open-source engine of Chrome, for x64, x86 and Arm64 Windows |

## Quick start

```csharp
using PDFStream.NET;

PrintResult result = PdfPrinter.Print("invoice.pdf", new PrintOptions
{
    PrinterName = "Office Printer",       // exactly as Windows lists it, or \\server\printer
    Copies = 2,
});

Console.WriteLine(result.Succeeded
    ? $"Sent {result.PagesPrinted} pages to the printer."
    : $"Not printed ({result.Status}): {result.Message}");
```

`result.Status` tells your code what happened (`Ok`, `FileNotFound`, `PasswordRequired`, `PrinterNotFound`,
`PrinterUnavailable`, ...) and `result.Message` tells a person what to do about it. When a failure has a
technical cause, it is in `result.Details`, for a log and not for end users.

Messages follow `CultureInfo.CurrentUICulture`: Spanish for any Spanish culture, English for every other one. The
[usage guide](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#the-language-of-the-message) says how to choose the language.

## Streams, page ranges and duplex

```csharp
using PDFStream.NET;

// A PDF from a stream: an upload, a download or a database column. It is read from its current position.
using FileStream pdf = File.OpenRead("monthly-report.pdf");
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));

PrintResult result = PdfPrinter.Print(pdf, new PrintOptions
{
    PrinterName = @"\\print-server\Finance",
    DocumentName = "Monthly report",      // the name shown in the print queue
    Pages = "1-3, 7",                     // printed in the order written
    Duplex = DuplexMode.LongEdge,         // both sides, bound like a book
    Color = false,                        // black and white
}, timeout.Token);
```

To print to a file instead of paper, set `PrinterName = "Microsoft Print to PDF"` and
`OutputFile = @"C:\Out\copy.pdf"`: the file is written with no Save As dialog.

## PDFs you do not trust

A damaged or hostile PDF can crash the native PDF engine. Print it in a worker process, and it ends that process and not
your program:

```csharp
using PDFStream.NET;

// The first line of your program: true when it was started to print one job.
if (PdfPrintWorker.TryRun(args, out int exitCode)) return exitCode;

PrintResult result = PdfPrinter.Print("upload.pdf", new PrintOptions
{
    PrinterName = "Office Printer",
    Worker = new PrintWorkerOptions { MemoryLimitBytes = 1024L * 1024 * 1024, Timeout = TimeSpan.FromMinutes(2) },
});
return result.Succeeded ? 0 : 1;
```

The [usage guide](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#printing-in-a-worker-process) has the whole example, what it costs and how to use it
under IIS.

## Install

```text
dotnet add package PDFStream.NET --prerelease
```

or name the version:

```text
dotnet add package PDFStream.NET --version 1.0.0-rc.3
```

Until the stable 1.0.0 is released, add `--prerelease` or the version, and tick "Include prerelease" in the
Visual Studio package manager. The package, the assembly and the namespace are all `PDFStream.NET`.

## Requirements

- Windows 10 or Windows Server 2016, or newer.
- A project that targets `net8.0-windows` or `net10.0-windows` (or newer). Plain `net8.0` cannot reference it,
  because printing goes through the Windows print system.
- Microsoft's support for .NET 8 ended on 10 November 2026, so a program on .NET 8 should move to .NET 10.
  PDFStream.NET keeps its `net8.0-windows` build for all 1.x versions and plans to remove it in 2.0; see
  [.NET versions](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#net-versions).
- Nothing else on the machine. The `bblanchon.PDFium.Win32` dependency brings `pdfium.dll` for x64, x86 and
  Arm64, and your build puts the right one next to your program.

## Status

> **Version 1.0.0-rc.3 is a release candidate (a prerelease).** Since 1.0.0-rc.1 it adds the worker process, the
> diagnostic events, the limits, messages in Spanish and `PrintResult.Details`, and uses PDFium 162.0.8244. It fixes pages
> with an image mask or a blend mode that came out cut off or blank, and form pages that could show the values of another
> page. The [changelog](https://github.com/P4Software/PDFStream.NET/blob/main/CHANGELOG.md) lists every change. 1.0.0-rc.2
> was never published.
>
> **Verified**, on one Windows 11 x64 machine on 2026-12-29: the full automated test suite, in a 64-bit and in a 32-bit
> process, including real prints to *Microsoft Print to PDF* whose output is checked page by page. On `net10.0-windows`
> 1123 tests passed and 1 was skipped, on `net8.0-windows` 1064 passed and 1 was skipped, in both kinds of process; the
> skipped test needs a printer that machine does not have. The package was also used from a separate app that printed
> through it, in its own process and in a worker process, on both frameworks, as a 64-bit and as a 32-bit program.
> On 2026-12-30 the test suite also passed on GitHub's x64 and Arm64 runners, with 2 tests skipped on each framework; that
> does not replace the manual check on an Arm64 PC. One later 32-bit run there failed in one real-print test, because the
> output file was not finished in time. The print logs of later runs point to a
> [Windows fault](https://github.com/P4Software/PDFStream.NET/blob/main/docs/troubleshooting.md#it-says-printed-but-nothing-came-out),
> but that is not confirmed for that run.
>
> **Reported, not verified:** one real print through an installed print service on one PC was reported as
> working. That is a single report, so the checklist row for Windows services stays open.
>
> **Not verified yet:** Arm64 hardware, a Windows service, a scheduled task, IIS, a worker process in a service or under
> IIS, and physical and duplex printers. These rows of the
> [release checklist](https://github.com/P4Software/PDFStream.NET/blob/main/docs/release-checklist.md) are still open. The
> stable 1.0.0 follows once they are verified.

## Security and limits

- **PDFium runs without a sandbox, by default inside your process.** A malformed or hostile PDF that crashes it ends the
  whole process, and a flaw in the engine can let a PDF run code with the rights of your account. Print PDFs you do not
  trust in a worker process, which contains a crash, a hang and memory use but is not a sandbox either, and under an
  account with few rights.
- **One hung printer driver stalls every print in the process**, because one lock guards the PDF engine.
  Cancellation is checked between pages, so it cannot interrupt a page that is being drawn. A worker process avoids both.
- **Form printing has two known limits:** a crafted PDF can make it use a lot of memory, and a PDF whose form pages
  share one content array can, in rare cases, stop with an error, because field values could have been printed
  wrongly on a page.
- **Set limits for PDFs from others.** `MaxPdfBytes` and `MaxPagesPerJob` refuse a PDF that is too large or a job with too
  many pages; both are [off by default](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#limits-for-programs-that-print-pdfs-from-others).

Read [Security and limits](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#security-and-limits) before printing PDFs from outside
your organisation, and report vulnerabilities privately as described in the
[security policy](https://github.com/P4Software/PDFStream.NET/blob/main/SECURITY.md).

## Documentation

- [Usage guide](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md): every option, every status and its message.
- [Services, scheduled tasks and IIS](https://github.com/P4Software/PDFStream.NET/blob/main/docs/services-and-iis.md): printing with nobody at the screen.
- [Troubleshooting](https://github.com/P4Software/PDFStream.NET/blob/main/docs/troubleshooting.md), organised by the message you got.
- [Changelog](https://github.com/P4Software/PDFStream.NET/blob/main/CHANGELOG.md) and [release checklist](https://github.com/P4Software/PDFStream.NET/blob/main/docs/release-checklist.md).
- [Issues](https://github.com/P4Software/PDFStream.NET/issues): bugs, printer and driver reports, questions.
- [MIT licence](https://github.com/P4Software/PDFStream.NET/blob/main/LICENSE) and [third-party notices](https://github.com/P4Software/PDFStream.NET/blob/main/THIRD-PARTY-NOTICES.md).

Made by [P4 Software](https://github.com/P4Software). Source code: [github.com/P4Software/PDFStream.NET](https://github.com/P4Software/PDFStream.NET).
