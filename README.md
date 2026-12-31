<div align="center">

# PDFStream.NET

**Free, open-source PDF printing for .NET.**
Send a PDF to any Windows printer in one line of code. No Adobe Reader, no licence keys, no watermarks.

[![NuGet](https://img.shields.io/nuget/vpre/PDFStream.NET?label=NuGet)](https://www.nuget.org/packages/PDFStream.NET)
![Platform: Windows](https://img.shields.io/badge/platform-Windows-0078D4)
![.NET 8 and 10](https://img.shields.io/badge/.NET-8%20%7C%2010-512BD4)
![Licence: MIT](https://img.shields.io/badge/licence-MIT-brightgreen)

</div>

---

> **Status: a release candidate, on NuGet as a prerelease.** Version 1.0.0-rc.1, the first release, was
> published on [nuget.org](https://www.nuget.org/packages/PDFStream.NET) on 2026-11-21. The next version is
> 1.0.0-rc.3, which is **not published yet**; 1.0.0-rc.2 was never published. 1.0.0-rc.3 brings an optional worker
> process for PDFs you do not trust, diagnostics, limits, messages in Spanish, a newer PDFium and several fixes. This page
> describes 1.0.0-rc.3, so not all of it is in 1.0.0-rc.1; the
> [changelog](https://github.com/P4Software/PDFStream.NET/blob/main/CHANGELOG.md) lists the differences. The library is
> complete and its automated tests pass, including real prints to *Microsoft Print to PDF* in 64-bit and 32-bit
> processes. The manual release checklist (physical printers, a Windows service, a scheduled task, Arm64
> hardware) is **not complete yet**. The stable 1.0.0 follows once the remaining checklist rows (Arm64, a
> scheduled task, IIS, other physical and duplex printers) are verified. PDF to image conversion is planned after
> 1.0.
> See [what has been verified](#what-has-been-verified).

## Why PDFStream.NET?

Printing a PDF from a .NET application should not need a paid licence, a licence key that expires, or a copy
of Adobe Reader installed on every server. Yet today most developers either pay for a commercial library or
fight with the Windows print system themselves.

PDFStream.NET is a small, focused library that does one job well: **take a PDF and print it, silently, on the
printer you choose.** It is built by [P4 Software](https://github.com/P4Software) because we needed it for our
own warehouse software, and we are sharing it so nobody else has to pay for it.

## What it does

- **Silent printing**: no dialogs, no user interaction, for programs that print with nobody at the screen.
- **Any printer Windows can see**: physical printers and virtual ones such as *Microsoft Print to PDF*.
- **Any input**: a file path, a stream or a byte array.
- **Print options**: page ranges, copies, duplex, colour or black and white, fit to page or actual size,
  paper source, and printing to a file.
- **Password-protected PDFs.**
- **Limits you choose** for the size of a PDF and the number of pages per job (off by default), for programs that
  [print PDFs from others](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#limits-for-programs-that-print-pdfs-from-others).
- **Plain-language results**: every failure comes back as a status and a message that says what went wrong
  and what to do next, in English or Spanish. It never throws managed exceptions for bad input or printer
  problems, such as a bad file or a paused printer.
- **[A worker process](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#printing-in-a-worker-process) when you want one**: a PDF that crashes or hangs the
  native PDF engine, or eats memory, then ends that process and not your program, and comes back as a result too. It can
  have a memory limit and a time limit. It is not a sandbox; see [Security](https://github.com/P4Software/PDFStream.NET/blob/main/SECURITY.md#what-a-worker-process-contains-and-what-not).
- **[Diagnostics](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#diagnostics) with the standard .NET tools**: what happened to each job
  and page, and why, without names, paths or content; off until you listen, and never sent anywhere.
- **No Adobe, nothing else to install**: the PDF engine (PDFium) comes with the package for x64, x86 and Arm64.
- **No licence keys, watermarks, expiry dates, telemetry or network calls. Ever.**

## Install

PDFStream.NET is on [nuget.org](https://www.nuget.org/packages/PDFStream.NET) as a prerelease: 1.0.0-rc.1 was
published on 2026-11-21. The next version, 1.0.0-rc.3, is not published yet (1.0.0-rc.2 never was). Until the stable
1.0.0 exists, a plain `dotnet add package PDFStream.NET` finds no stable version, so add the prerelease explicitly:

```text
dotnet add package PDFStream.NET --prerelease
```

This installs the newest version on nuget.org, which is 1.0.0-rc.1 until 1.0.0-rc.3 is published. From then on you can
also name the version: `dotnet add package PDFStream.NET --version 1.0.0-rc.3`. In the Visual Studio package manager,
tick "Include prerelease" to see it.

The package, the assembly and the namespace are all called `PDFStream.NET`: in your code you write
`using PDFStream.NET;`.

To build the package yourself from this repository, see [CONTRIBUTING.md](https://github.com/P4Software/PDFStream.NET/blob/main/CONTRIBUTING.md).

Requirements:

- Windows 10 or Windows Server 2016, or newer.
- A project that targets a Windows framework: `net8.0-windows`, `net10.0-windows` or newer. (Plain `net8.0`
  cannot reference it, because printing goes through the Windows print system.)
- Microsoft's support for .NET 8 ended on 10 November 2026, so a program on .NET 8 should move to .NET 10.
  PDFStream.NET keeps its `net8.0-windows` build for all 1.x versions and plans to remove it in 2.0; see
  [.NET versions](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#net-versions).

The package brings the PDF engine's `pdfium.dll` for 64-bit, 32-bit and Arm64 Windows, and your build puts the
right one next to your program. There is nothing else to install.

## Use it

```csharp
using PDFStream.NET;

// Print a PDF that is already in memory, for example one just downloaded from an API.
byte[] pdf = await File.ReadAllBytesAsync("packing-slip.pdf");

PrintResult result = PdfPrinter.Print(pdf, new PrintOptions
{
    PrinterName = "Warehouse Printer 1",   // exactly as Windows lists it, or \\server\printer
    Copies = 2,
});

if (!result.Succeeded)
{
    // The message is written for people: show it to the person running the program. The technical cause,
    // when there is one, is in result.Details: write that to a log, and keep it out of public web pages.
    Console.WriteLine(result.Message);
}
```

The same call accepts a file path or a stream, and an optional `CancellationToken`:

```csharp
PrintResult fromFile = PdfPrinter.Print(@"C:\Slips\slip-1042.pdf", new PrintOptions
{
    PrinterName = "Warehouse Printer 1",
    Pages = "1-3, 5",
    Duplex = DuplexMode.LongEdge,
    Color = false,
});

using FileStream stream = File.OpenRead("invoice.pdf");
PrintResult fromStream = PdfPrinter.Print(stream, new PrintOptions
{
    PrinterName = "Microsoft Print to PDF",
    OutputFile = @"C:\Out\invoice-copy.pdf",   // print to a file, no Save As dialog
}, cancellationToken);
```

`result.Status` tells your code what happened (`Ok`, `FileNotFound`, `PasswordRequired`, `PrinterNotFound`,
`PrinterUnavailable`, `LimitExceeded`, ...), `result.Message` tells a person, `result.Details` has the technical cause of a
failure for your log (or `null`), and `result.PagesPrinted` says how many pages were sent.

Messages are in Spanish when the program's UI culture (`CultureInfo.CurrentUICulture`) is any Spanish one, and in
English otherwise. How to choose the language is in the
[usage guide](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#the-language-of-the-message).

### PDFs you do not trust: a worker process

PDFium, the PDF engine, is native code, so a damaged or hostile PDF that crashes it takes down the process it runs in. Let
that be a process of its own: make this the first line of your program, and set `Worker` when you print.

```csharp
if (PdfPrintWorker.TryRun(args, out int exitCode)) return exitCode;   // started to print one job

// ... the rest of your program

PrintResult result = PdfPrinter.Print(pdf, new PrintOptions
{
    PrinterName = "Warehouse Printer 1",
    Worker = new PrintWorkerOptions { MemoryLimitBytes = 1024L * 1024 * 1024, Timeout = TimeSpan.FromMinutes(2) },
});
```

A crash is then `PrintStatus.WorkerFailed`, a hang `TimedOut`, and your program goes on. What it costs, how it is set up
under IIS and what it does not protect from is in the
[usage guide](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#printing-in-a-worker-process).

## Documentation

- [Usage guide](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md): every option, every status and its message, copies, passwords, printing
  to a file, cancelling, printing in a worker process, threads, diagnostics.
- [Services, scheduled tasks and IIS](https://github.com/P4Software/PDFStream.NET/blob/main/docs/services-and-iis.md): the account must be able to see the
  printer, and other things a program without a screen needs.
- [Troubleshooting](https://github.com/P4Software/PDFStream.NET/blob/main/docs/troubleshooting.md), organised by the message you got.
- [Contributing](https://github.com/P4Software/PDFStream.NET/blob/main/CONTRIBUTING.md): building, testing and the release checklist.
- [Security](https://github.com/P4Software/PDFStream.NET/blob/main/SECURITY.md): how to report a vulnerability privately; read
  [Security and limits](https://github.com/P4Software/PDFStream.NET/blob/main/docs/usage.md#security-and-limits) before printing PDFs you do not trust.
  It also says which options must never come from an untrusted source.

## Try it without writing code

`samples/PDFStream.NET.TestPrint` is a small program you run by double-clicking `PDFStream.NET.TestPrint.exe`. On the
first run it creates a commented `settings.json` next to itself and lists your printers. Fill in the printer
name and a PDF, and run it again: by default it is a **dry run** that only checks your settings and shows what
it would send. Set `ReallyPrint` to `true` to print. The program speaks English and Spanish and follows the display
language of Windows; set `Language` to `"es"` or `"en"` in `settings.json` to choose one, for example where Windows is
in English and the person at the keyboard reads Spanish. Set `SeparateProcess` to `true` to print in a worker process, with
`MemoryLimitMB` and `TimeLimitSeconds` as its limits (0 means no limit). Paths copied with Explorer's "Copy as path" work even
though they carry quote marks. It is also a short example of using the public API.

Every CI build keeps a ready-to-run copy (the `PDFStream.NET.TestPrint-win-x64` artifact): a single exe for 64-bit
(x64) Windows only, which includes .NET and `pdfium.dll`, so .NET does not have to be installed. It is not signed,
so Windows SmartScreen may warn before it runs, and on its first run it extracts `pdfium.dll` to a folder under
your temporary folder. `LICENSE`, `THIRD-PARTY-NOTICES.md` and `THIRD-PARTY-NOTICES-rust-library.html` come next to
the exe: it carries the .NET runtime (MIT; its own third-party notices apply too) and PDFium, and any program that
redistributes `pdfium.dll` must carry the PDFium section of those notices and the separate Rust page. Built from
source without those publish options, the sample needs the .NET 10 runtime.

## What has been verified

On one Windows 11 x64 machine:

- The full test suite for `net8.0-windows` and `net10.0-windows`, in a 64-bit and in a 32-bit (x86) process,
  including real prints to *Microsoft Print to PDF* whose output is checked page by page for ink. Run on
  2026-11-21, after the name was set to PDFStream.NET: all tests passed, none skipped (452 on `net8.0-windows`,
  477 on `net10.0-windows`).
- The package, from a separate app outside this repository. Under the package's earlier names, on 2026-11-20 and
  2026-11-21: built and published for win-x64, win-x86 and win-arm64 on both frameworks, the right `pdfium.dll`
  lands next to the app, and the x64 and x86 builds printed a two-page PDF to *Microsoft Print to PDF* (the
  CHANGELOG lists each run and the spelling of the name at the time). Under its final name PDFStream.NET, on
  2026-11-21: the package was packed as `PDFStream.NET.1.0.0-rc.1.nupkg` and used from a separate win-x64 app on
  `net10.0-windows` with `using PDFStream.NET;`, which printed a PDF to *Microsoft Print to PDF*, and the right
  `pdfium.dll` landed next to the exe.
- Version 1.0.0-rc.2, which was prepared but never published (the package page; the library code is that of
  1.0.0-rc.1), on 2026-11-21, in a 64-bit process only:
  the full test suite passed on both frameworks (452 on `net8.0-windows`, 477 on `net10.0-windows`, none
  skipped); `PDFStream.NET.1.0.0-rc.2.nupkg` passed the package check with the icon and the package readme
  inside; and a separate win-x64 app on `net10.0-windows` restored it into an empty package cache and printed a
  one-page PDF to *Microsoft Print to PDF* with `OutputFile` (status Ok, one page in the output file).
- Version 1.0.0-rc.3, on 2026-12-29: the full test suite in a 64-bit and in a 32-bit (x86) process, 1123 passed and
  1 skipped on `net10.0-windows` and 1064 passed and 1 skipped on `net8.0-windows` in both. The skipped test needs the
  printer *Microsoft XPS Document Writer*, which that machine does not have. `PDFStream.NET.1.0.0-rc.3.nupkg` passed
  package validation against 1.0.0-rc.1 and the package check. A separate app restored it into an empty package cache and
  printed a one-page PDF to *Microsoft Print to PDF*, once in its own process and once in a worker process, on both
  frameworks, for win-x64 and win-x86: status Ok, one page sent and an output file each time. On 2026-12-30 the full test
  suite also passed in CI on GitHub's own machines, in a 64-bit process on x64, in a 32-bit process and on an Arm64
  runner: 1122 passed and 2 skipped on `net10.0-windows` and 1063 passed and 2 skipped on `net8.0-windows` in each. That
  does not replace the manual check on an Arm64 PC, where someone prints and looks at the result. One later 32-bit run that
  day failed in one real-print test, because the output file was not finished in time. The print logs of later runs point to
  a Windows fault that the guides describe, but that is not confirmed for that run (see the
  [release checklist](https://github.com/P4Software/PDFStream.NET/blob/main/docs/release-checklist.md)).

Not verified yet (they are on the [release checklist](https://github.com/P4Software/PDFStream.NET/blob/main/docs/release-checklist.md)): running on an Arm64
PC, physical printers (duplex, network printers), and printing from a Windows service, a scheduled task
or IIS; the same goes for printing in a worker process, which has only run from ordinary programs. One real print through an installed print service on one PC has been reported as working; that is a
single report, so the checklist row for Windows services stays open.

## Roadmap

| Step | What | Status |
|------|------|--------|
| 1 | Project set-up, licence, build pipeline | Done |
| 2 | Silent printing of a PDF to a chosen printer | Done |
| 3 | Print options (ranges, copies, duplex, colour, scaling, paper source, print to file) | Done |
| 4 | Password-protected PDFs and clear error messages | Done |
| 5 | First NuGet release (1.0.0-rc.1, published 2026-11-21) | Done |
| 6 | 1.0.0-rc.3 (a worker process for PDFs you do not trust, diagnostics, limits, fixes and a proper package page; not published yet), the manual release checklist, then the stable 1.0.0 | In progress |
| 7 | PDF to image conversion (PNG, JPG, TIFF), planned after 1.0 | Planned |

## Get involved

PDFStream.NET is open source and built in the open. Bug reports, printer and driver reports and pull requests
are welcome: open an [issue](https://github.com/P4Software/PDFStream.NET/issues), especially about the printers,
servers and PDF files that give you trouble today. See [CONTRIBUTING.md](https://github.com/P4Software/PDFStream.NET/blob/main/CONTRIBUTING.md).

## Licence

PDFStream.NET is free and open source under the [MIT License](https://github.com/P4Software/PDFStream.NET/blob/main/LICENSE), copyright 2026 P4 Software. Use it in
personal, commercial and closed-source projects, with no fees and no licence keys. The PDF engine and the
libraries inside it keep their own permissive licences; see
[THIRD-PARTY-NOTICES.md](https://github.com/P4Software/PDFStream.NET/blob/main/THIRD-PARTY-NOTICES.md), which also
names the one licence text that is kept in a separate file.

---

<div align="center">

Made by [P4 Software](https://github.com/P4Software)

</div>
