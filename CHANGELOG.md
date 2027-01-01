# Changelog

All notable changes to PDFStream.NET are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[Semantic Versioning](https://semver.org/).

## 1.1.1 - 2027-01-01

The first stable version. The library code is that of 1.0.0-rc.3, which was prepared and never published, so for users of
1.0.0-rc.1 everything listed under 1.0.0-rc.3 and 1.0.0-rc.2 is new. `dotnet add package PDFStream.NET` now finds it
without `--prerelease`.

### Changed

- The pages no longer call the package a release candidate. They still say what has not been checked by hand: most
  physical printers (one HP Color LaserJet was checked on 2026-12-31), a Windows service, a scheduled task, IIS and an Arm64 PC.
- The test libraries are updated: Microsoft.NET.Test.Sdk 18.13.0, xunit.v3 4.0.4 and xunit.runner.visualstudio 4.0.2. They
  are not part of the package.
- This is the first version published by `.github/workflows/publish.yml`, with NuGet Trusted Publishing and a build
  provenance attestation. The notes under 1.0.0-rc.3 and 1.0.0-rc.2 that the workflow had not run were written before that.

## 1.0.0-rc.3 - prepared on 2026-12-29, never published

Everything in it ships in 1.1.1.

The first version with library changes since 1.0.0-rc.1. It also carries the package page that was prepared as
1.0.0-rc.2, which was never published.

### Added

- Printing in a worker process, off by default. With `PrintOptions.Worker` set, the PDF is opened and printed in a process
  of its own, so a PDF that crashes PDFium, hangs or eats memory ends that process and not the program. New API:
  - `PrintOptions.Worker`, of the new type `PrintWorkerOptions`, with `ExecutablePath` (the worker program; by default the
    program itself), `MemoryLimitBytes` (at least 128 MB) and `Timeout`. Both limits are off by default.
  - `PdfPrintWorker.TryRun`, which has to be the first call in `Main` of a program that is started as a worker.
  - `PrintStatus.WorkerUnavailable`, `WorkerFailed` and `TimedOut`, at the end of the enum, so the numbers of the others
    are unchanged. They come with messages in English and Spanish; a wrong setting in `Worker` is `InvalidOptions`. A
    program with a `switch` over all statuses should add cases for them.

  A worker is not a sandbox: it runs with the rights of the same account. `docs/usage.md` has a new section, "Printing in a
  worker process"; `docs/services-and-iis.md` says how to use it in a service and under IIS, neither of which has been run
  yet; `docs/troubleshooting.md` has every message, the exit codes and the memory limit.
- The print job of a worker that ended without a result is removed from the print queue, when it can be recognised for
  certain. Windows removes such a job of a 64-bit worker itself, but keeps that of a 32-bit one on 64-bit Windows and can
  print part of it much later. `PrintResult.Details` says what became of the job. Jobs that start at the same time with the
  same `DocumentName` cannot be told apart and are left alone.
- The diagnostic event `WorkerEnded` (number 7): `job`, `exitCode`, `startMs`, `peakMemoryBytes`, `outcome` and `printJob`.
  The other events of a job in a worker are raised in the calling program, as for any other job. `WindowsCallFailed` can
  name `EnumJobs` and the functions that start, limit and end a worker or remove its print job.
- The test-print sample can print in a worker process: `SeparateProcess`, `MemoryLimitMB` and `TimeLimitSeconds` in
  `settings.json`, off by default. An existing `settings.json` works as before.
- Diagnostics with the standard .NET tools: an event source named `PDFStream.NET` reports the start and stop of every
  print call, each page (as drawing commands or as pictures, and why), how each page with form fields was prepared,
  failed Windows calls with their error codes, and failed jobs. It is off until something listens, costs next to nothing
  then, and is never sent anywhere. No event contains a printer or document name, a path, a password, content of the PDF
  or the text of a message. There is no new API. `docs/usage.md` has a new section, "Diagnostics", with all the events,
  a listener to copy and the `dotnet-trace` command; `docs/troubleshooting.md` says which event to look for.
- Two limits for programs that print PDFs from others, both off by default (0): `PrintOptions.MaxPdfBytes`, the largest
  PDF a call accepts, and `PrintOptions.MaxPagesPerJob`, the most pages a call may send to the printer, counted as the
  pages of the range times the copies. A file over the size limit is not read, and a stream is read at most one byte past
  it. A negative limit returns `InvalidOptions`.
- `PrintStatus.LimitExceeded`: the job was refused before anything was sent to the printer, because of one of these limits
  or because the PDF is larger than the library can open (2 GB or more). It is the last value of the enum, so the
  numbers of the others are unchanged. It comes with four messages in English and Spanish, and `PrintResult.Details` has
  the numbers of bytes or pages. A program with a `switch` over all statuses should add a case for it.
- `docs/usage.md` and `SECURITY.md` say which values must not come from an untrusted source, and why; `docs/usage.md`
  has starting values for the limits.
- Messages in Spanish. `PrintResult.Message` is in Spanish when `CultureInfo.CurrentUICulture` is any Spanish culture
  (es-PA, es-MX, es-ES, ...) at the moment of the call, and in English for every other one. There is no new API: a
  program that wants a certain language sets that culture before it prints. `PrintResult.Details` is not translated.
  `docs/usage.md` has a new section about it, and `docs/troubleshooting.md` quotes every message in both languages.
- The test-print sample in Spanish: everything it shows, and the comments in the `settings.json` it creates. It
  follows the display language of Windows.
- The `Language` setting of the test-print sample: `"es"`, `"en"` or another culture name chooses the language of the
  program and of the library's messages it shows; empty, the default, is the display language of Windows. A name .NET
  does not know is reported as a problem in the settings. An existing `settings.json` without it works as before.
- `PrintResult.Details`: technical text about the cause of a failure, for a log or a support ticket. It is the full
  text of the exception (type, message, inner exceptions and stack trace), or one line with the Windows call and its
  error code, such as `OpenPrinter failed with Win32 error 5 (Access is denied.)`. It is `null` when there is nothing
  technical to add and after a successful print. It can name files and folders, so do not show it to end users. The
  test-print sample prints it below the message.
- NuGet package validation for the library: `dotnet pack` now fails when the two target frameworks do not expose a
  compatible API, or when the public API breaks compatibility with the baseline version on nuget.org, 1.0.0-rc.1.
  `CONTRIBUTING.md` says how an intended break is recorded and when the baseline moves.
- `tools/check-pdfium-release.ps1`: checks a PDFium build before it is used. It downloads the three release archives,
  checks them against the SHA-256 digests GitHub publishes, compares their `pdfium.dll` files with those in the NuGet
  package, and compares the licence files, `VERSION` and build settings of the three architectures. With
  `-UpdateNotices` it writes the result and the licence texts into `THIRD-PARTY-NOTICES.md` and
  `THIRD-PARTY-NOTICES-rust-library.html`; without it, it checks that those two files match the release.
  `CONTRIBUTING.md` has a new section, "Updating PDFium", with all the steps.
- `THIRD-PARTY-NOTICES-rust-library.html`: the licence page of the Rust Standard Library, an exact copy of the one in
  the PDFium release archives. It ships in the NuGet package and next to the test-print sample, beside
  `THIRD-PARTY-NOTICES.md`. A program that redistributes `pdfium.dll` has to carry both files.
- `.gitattributes`, with one rule: git never converts the line endings of that page, so it is the same file in every
  clone.
- CI runs both test suites in a 32-bit (x86) process, and builds and runs them natively on GitHub's Arm64 Windows
  runner. The Arm64 job is extra evidence; the Arm64 row of the release checklist stays a manual check.
- CI keeps the Windows print log and the jobs left in the print queue with the test results. A real-print test whose output
  file is not finished in time now says when the last problem with the file was seen, how large the file is, which
  processes Windows names as having it open, and which jobs are in the queue.
- `.github/workflows/pdfium-latest.yml` ("Test with the newest PDFium"): once a week, and when started by hand, it runs
  both test suites against the newest stable `bblanchon.PDFium.Win32` on nuget.org. It publishes nothing.
- `.github/dependabot.yml`: weekly update pull requests for the NuGet packages and the GitHub Actions. PDFsharp is
  never updated (later versions are AGPL), and `System.Drawing.Common` and `System.Security.Cryptography.Pkcs` stay
  within their major version.
- The publish workflow attests each package (build provenance), and after a push that published a new version it creates
  the tag `v<version>` and a GitHub Release with the original package attached. `SECURITY.md` says how to check a
  package, and why the copy from nuget.org does not pass that check.
- `.github/rulesets/main.json`: a ruleset for `main` (no deletion, no force push, changes only through a pull request
  whose 64-bit CI build passed). It was imported on 2026-12-30 and is active for `main`.

### Changed

- `SECURITY.md` and the guides described a hostile PDF only as one that crashes the engine. They now say that a flaw in a
  PDF engine can also let a PDF run code with the rights of the account that prints, and advise an account with few rights
  for a service that prints PDFs from outside. `SECURITY.md` has two new sections: what a hostile PDF can do, and what a
  worker process contains and what not. This is a correction of the text, not news about a particular flaw.
- With `ScaleMode.ActualSize`, a page that covers more than one and a half times the printable area, such as an A3 page or a poster
  on A4 paper, prints as a picture of its visible part at about 300 dpi instead of as drawing commands. The memory it
  takes no longer grows with the size of the page: a page of 200 x 200 inches takes about 50 to 75 MB, where some took
  gigabytes or failed. Pages of about the paper's size and every page with `FitToPage` print as before.
- When a driver refuses drawing commands, the page is sent in strips of at most 16 MB instead of as one picture.
- The message for a page that cannot be sent as a picture says that memory ran out, no longer that the page is too large,
  and advises to restart the program or split the document. `docs/services-and-iis.md` has a new section on the memory
  a page takes.
- A PDF of 2 GB or more, which does not fit in one .NET array, is reported as `LimitExceeded` with a message that says so.
  Before, a file gave `FileNotFound` ("could not be found or read"). A stream was read for 2 GB first and then gave
  `InvalidPdf` ("not a valid PDF"), or `UnknownError` when it was only just too large or the program ran out of memory
  on the way, as a 32-bit one did. A stream that reports its length is now refused without being read. One that does
  not is still read that far, and a program that runs out of memory before that still gets `UnknownError`.
- A stream that reports its length is read into one buffer of that size instead of being copied twice.
- The texts of the messages, and those of the sample, come from resource files instead of the code. The English texts
  are the same as before. A program that runs with a Spanish UI culture now gets Spanish messages without any change
  to its code, so a program that compares the text of a message has to compare `Status` instead.
- The package contains a satellite assembly with the Spanish texts for each target framework,
  `es/PDFStream.NET.resources.dll`. A build copies it into a folder `es` next to the program; deploy that folder too.
  The package check fails when one of the two is missing.
- `PrintResult.Message` no longer contains technical details, so it can be shown to the person who started the print.
  This changes the text of two messages compared with 1.0.0-rc.1: "Printing failed for an unexpected reason. ..." and
  "Page &lt;n&gt; of the PDF could not be drawn, ..." no longer end with "Details: &lt;technical reason&gt;". That text
  is now in `PrintResult.Details`. A program that reads the reason from the message has to read `Details` instead.
- More failures say what caused them, in `Details`: a file or stream that could not be read, an error of the print
  system, a printer list that could not be read, a printer queue that could not be opened, a stopped Print Spooler, a
  page there was no memory to send as a picture, and an output file path that was refused with an exception. Their
  statuses are the same as before, and so are their messages, except the one about the picture (above).
- PDFium is updated from 160.0.8165 to 162.0.8244 (package `bblanchon.PDFium.Win32`). Before the update, the public
  headers of both builds were compared for every function, structure and constant PDFStream.NET uses: none of them
  changed, and the new `pdfium.dll` exports all the functions on x64, x86 and Arm64. The full test suite gave the
  same results as before on both frameworks, in a 64-bit and in a 32-bit process. Arm64 was not
  part of that comparison; the suites have since passed on GitHub's Arm64 runner (see Verified below).
- `THIRD-PARTY-NOTICES.md` is redone for that build. Its release archives have new licence files for Brotli, libyuv
  and the Rust Standard Library and no longer have one for libpng. The Rust file alone is about 2.6 MB, so it is not
  reproduced in the notices, which stay at about 0.15 MB: it is a second file, and the notices state its size and
  SHA-256. The package grows by about 0.2 MB, nearly all of it that file, compressed. The page lists two crates under
  LGPL-3.0+ and one under MPL-2.0; the notices say what the Rust source shows about them and what is not known.
- The PDFium version is one property, `PdfiumPackageVersion`, in the library's project file, and can be set on the
  command line to build and test against another PDFium.
- The package check no longer has a PDFium version of its own. It now fails when the PDFium version the package
  depends on is not the one the `THIRD-PARTY-NOTICES.md` inside the package describes. It also fails when
  `THIRD-PARTY-NOTICES-rust-library.html` is missing from the package, or is not the file whose size and SHA-256 those
  notices state.
- `global.json` pins the .NET 10 SDK (any 10.0.x), so every machine and CI build with the same SDK. A machine that
  only has a newer SDK now needs the .NET 10 SDK as well.
- The publish workflow is split into three jobs. The build and the tests now run in a job that cannot reach nuget.org,
  and the approval comes after them, for a package that already exists, instead of before.
- CI builds with warnings as errors, as the publish workflow does, and its actions are pinned to full commit SHAs.
- The Spanish message about a stopped Print Spooler names the service only as "Cola de impresión" (Spooler), the name
  Spanish Windows shows in Services. It no longer mentions a second name.
- `pdfium.dll` is no longer looked for in the current directory or in the folders of `PATH`. A program that has the file
  where a build or publish puts it prints as before. One that has lost it now always gets `UnknownError`; before,
  Windows could load a `pdfium.dll` that somebody else had put in one of those folders, and run it inside a service. A
  program that relied on `PATH` has to put the file next to `PDFStream.NET.dll`. The Windows system folder is still
  searched, and for the Windows DLLs the library calls itself it is the only folder it names. `SECURITY.md` lists the
  folders.
- Decided on 2026-12-29: all 1.x versions keep both builds, `net8.0-windows` and `net10.0-windows`, and
  `net8.0-windows` is planned to be removed in 2.0. Microsoft's support for .NET 8 ended on 10 November 2026, so the
  documentation now advises moving programs on .NET 8 to .NET 10.

### Fixed

- Pages with an image mask (many scans, logos and stamps) or with a blend mode such as Screen or Darken lost a strip on the
  right and at the bottom when they did not start in the corner of the printable area, for example a page that is less
  tall than the paper, centred on it. A small page at `ActualSize` could come out completely blank. The result was `Ok`
  in both cases. Such pages now print whole.
- A page far larger than the paper with such content could fail at `ActualSize` or, in a 32-bit process, print a blank
  sheet with the result `Ok`. It now prints its visible part.
- A page with an image mask or such a blend mode could come out blank with the result `Ok` in a process short of memory,
  mostly a 32-bit one. Before a page with an image or such a blend mode is sent as drawing commands, the memory for it is
  now checked, and when it is not there the page prints as pictures of about 300 dpi. In a 32-bit process on a 1200 dpi
  printer that is every such page of A4 size. Pages with only text and lines are not affected. What is left
  is a race: another thread of the program can take the memory between the check and PDFium's own allocation.
- A form page can no longer print the field values of another page. In a PDF whose pages share one indirect
  `/Contents` array, drawing the fields of one page changed the content of the others, and the result was still `Ok`.
  This was listed as a known limitation of 1.0.0-rc.1 for three or more form pages, but it went further: a page with a
  blank field could show the next page's value on the second copy of a job, and a page without fields could show the
  fields of a form page. On some of these PDFs a page's own see-through fields were drawn more than once and got darker
  from page to page; a page that inherits its fonts or images and has to be flattened itself can still show this. Such
  pages are now printed from private copies, each with its own values only. When that is
  not possible (the 64 MB copy budget does not cover the copies, or the fields have to be drawn into a page itself),
  the job stops with `UnknownError` and a new message, in English and Spanish, that names the page and says what to
  do. A PDF whose pages do not share a content array prints as before.

Of the new and changed workflows, only CI has run on GitHub, since 2026-12-30; "Verified" below says what passed there and
what did not. The publish workflow and the weekly workflow "Test with the newest PDFium" have not run there yet; they have
only been checked on a developer machine. The ruleset is active and Dependabot security updates are on since 2026-12-30,
and pull request #3 was the first change to go into `main` under the ruleset, on 2026-12-31. The weekly version updates
of Dependabot started that day.

### Verified

On one Windows 11 x64 machine, .NET SDK 10.0.405, on 2026-12-29:

- `dotnet build --configuration Release -warnaserror --no-incremental` from the repository root: 0 warnings, 0 errors, on
  `net8.0-windows` and `net10.0-windows`.
- The full test suite (Release), including real prints to *Microsoft Print to PDF* in the test process and in a worker
  process. In a 64-bit process: `net10.0-windows` 1124 tests, 1123 passed, 1 skipped; `net8.0-windows` 1065 tests, 1064
  passed, 1 skipped. In a 32-bit (x86) process: the same numbers on both. The skipped test is the same one each time: it
  needs the printer *Microsoft XPS Document Writer*, which is not installed on that machine.
- `dotnet pack --configuration Release` into a folder outside the repository gave `PDFStream.NET.1.0.0-rc.3.nupkg` and
  passed package validation against 1.0.0-rc.1 without a suppression file. The package check passed against it, and
  failed, as it must, against a copy whose readme named another version in its `--version` line.
- A separate app outside the repository, built with .NET SDK 11.0.101, restored the package from that folder into an empty
  package cache and printed a one-page PDF to *Microsoft Print to PDF* with `OutputFile`, once in its own process and
  once with `PrintOptions.Worker` (a memory limit of 512 MB and a time limit of two minutes), on `net10.0-windows` and
  `net8.0-windows`, for win-x64 and win-x86. All eight prints gave status Ok, one page sent and an output file. In the four with a worker, a second process of
  the same program printed. The `pdfium.dll` next to each exe was that of the PDFium package for its architecture (same
  SHA-256).
- The same app with a Spanish UI culture, a worker process and the name of a printer that does not exist: `PrinterNotFound`
  with the message in Spanish.

On GitHub-hosted runners, on 2026-12-30:

- The CI workflow passed for pull request #3, on commit 856aed9, in all three jobs: a 64-bit process on an x64 runner
  (`windows-latest`), a 32-bit (x86) process on `windows-latest`, and a native build and run on an Arm64 runner
  (`windows-11-arm`). Each job gave the same numbers: `net10.0-windows` 1124 tests, 1122 passed, 2 skipped;
  `net8.0-windows` 1065 tests, 1063 passed, 2 skipped. The suites include the real prints to *Microsoft Print to PDF*, in
  the test process and in a worker process. The two skipped tests are the same in every job:
  `PrinterLocatorTests.Known_paper_source_is_applied_ignoring_case` needs the printer *Microsoft XPS Document Writer*,
  which is not installed there, and `WorkerPrintTests.A_relative_output_file_is_taken_from_the_folder_of_the_caller` cannot
  run there because the temporary folder is on another drive than the current folder. The first job also packed
  `PDFStream.NET.1.0.0-rc.3.nupkg`, and the package check passed.
- On commit b8a5f2f, which changed only pages, five of the six CI jobs passed. In the sixth, a 32-bit job, one real-print
  test failed on `net8.0-windows`: the print call returned with success, but the output file was not finished within the
  120 seconds the test waits. In the other 33 suite runs up to then the same test took 0.7 to 2.9 seconds. The print logs of
  the next two CI runs, which passed, point to the Windows fault that `docs/troubleshooting.md` describes (0x88985006), but
  that is not confirmed for the failed run. `docs/release-checklist.md` has the details.

### Not verified

Physical printers, drivers other than *Microsoft Print to PDF*, Arm64 hardware, a Windows service, a scheduled task, IIS,
service accounts and application pool identities, a print server, and, on GitHub, the publish workflow and the weekly
workflow "Test with the newest PDFium".

## 1.0.0-rc.2 - prepared on 2026-11-21, never published

This version was prepared but never published; everything in it ships in 1.1.1.

A package-page release. A version on nuget.org can never be edited, so the new nuget.org page ships as a new
version. There is no library code change: the assemblies are built from the same code as 1.0.0-rc.1, and the
manual release checklist rows are as open as they were for 1.0.0-rc.1.

### Added

- A package icon, `src/PDFStream.NET/icon.png` (256 x 256, flat P4 Software brand colours): a PDF page with a
  folded orange corner whose downward "stream" chevrons lead into a printer, with the printed sheet coming out.
  It is drawn by `tools/make-icon.ps1` (PowerShell 7 and System.Drawing, no other tools), so it can be rebuilt
  and reviewed like code; running the script twice gives the same file.
- A package readme written for nuget.org, `src/PDFStream.NET/README.nuget.md`, packed as `README.md`: a one-line
  pitch, badges, why, features, a quick start, a stream, page range and duplex example, install, requirements, a
  status box with what is and is not verified, security and limits, and links. It uses no HTML, only absolute
  https links, and images only from shields.io. The repository `README.md` stays the GitHub page and is no longer
  packed.
- `.github/scripts/check-package.ps1`: the package check, moved out of `ci.yml` into one script, the only place
  that pins the version being released.
- `.github/workflows/publish.yml` ("Publish to NuGet"): publishes to nuget.org with NuGet Trusted Publishing, so
  no API key is stored. It runs only when started by hand, only from `main`, in the `release` environment (which
  needs an approval); it builds with warnings as errors, runs both test suites, packs, runs the same package
  check as CI, uploads the package, then asks nuget.org for a one-hour key and pushes with `--skip-duplicate`.
  `CONTRIBUTING.md` describes the one-time set-up and the steps of each release. It has not run yet: the
  nuget.org policy, the environment and the secret it needs do not exist yet.

### Changed

- Package metadata: a benefit-led description, search tags (`pdf print printing printer silent windows pdfium
  batch automation server service pdf-printing`), release notes with a link to this changelog, and the icon.
- The package check now also fails without `icon.png` at the package root or `<icon>icon.png</icon>` in the
  nuspec, for an icon that is not a square PNG of at least 128 px and at most 1 MB, without release notes, and
  when `README.md` in the package is not the package readme (raw HTML, a link or image that is not absolute
  https, or no install command for the version being released). It expects version 1.0.0-rc.2.
- `README.md`, `SECURITY.md` and `CONTRIBUTING.md` no longer say the package is unpublished: 1.0.0-rc.1 was
  published on nuget.org on 2026-11-21. `README.md` has a NuGet badge, and `CONTRIBUTING.md` says where the
  package readme, the icon and the version pin live. `docs/usage.md` adds `--prerelease` to its install line.
- `docs/release-checklist.md` records that 1.0.0-rc.1 was published with the manual rows still Not run, and one
  reported (not signed-off) print through an installed print service.

### Verified

On one Windows 11 x64 machine, .NET SDK 11.0.100, on 2026-11-21:

- `dotnet build -warnaserror` from the repository root: 0 warnings, 0 errors, on `net8.0-windows` and
  `net10.0-windows`.
- The full test suite in a 64-bit process: `net8.0-windows` 452 passed and `net10.0-windows` 477 passed, none
  skipped (Debug). The 32-bit runs were not repeated for this version, which has no library code change.
- `dotnet pack -c Release` into a folder outside the repository gave `PDFStream.NET.1.0.0-rc.2.nupkg` with
  `icon.png`, `README.md` (byte for byte `README.nuget.md`), `LICENSE`, `THIRD-PARTY-NOTICES.md` and
  `lib/net8.0-windows7.0/PDFStream.NET.dll` and `lib/net10.0-windows7.0/PDFStream.NET.dll`; the nuspec has the
  icon, the readme, the tags and the release notes. The package check passed against it, and failed, as it must,
  against copies without `icon.png`, without `<icon>`, without `README.md` and with the GitHub README in its place.
- The two C# samples in `README.nuget.md`, compiled unchanged as console programs against the library for both
  frameworks with warnings as errors: 0 warnings, 0 errors.
- A separate win-x64 app on `net10.0-windows` restored the package (`<PackageReference Include="PDFStream.NET"
  Version="1.0.0-rc.2" />`) from that folder into an empty package cache and printed a one-page PDF to
  *Microsoft Print to PDF* with `OutputFile` (status Ok, one page sent, a one-page PDF written), and the
  `pdfium.dll` next to its exe was the x64 one from the PDFium package (same SHA-256).
- `README.nuget.md` rendered through GitHub's markdown API: one table, two block quotes, all links and images
  absolute https. nuget.org renders with its own engine, which was not seen before publishing.
- The published 1.0.0-rc.1 package names commit `e8cf1df` in its nuspec, the commit this version branches from:
  `git diff e8cf1df -- '*.cs'` is empty, and both versions have the same dependency groups (System.Drawing.Common
  8.0.34 and 10.0.15, bblanchon.PDFium.Win32 160.0.8165).
- Against nuget.org: a plain `dotnet add package PDFStream.NET` stops with "There are no stable versions
  available, 1.0.0-rc.1 is the best available. Consider adding the --prerelease option", and
  `dotnet add package PDFStream.NET --prerelease` adds 1.0.0-rc.1.

## 1.0.0-rc.1 - 2026-11-21

The first release of PDFStream.NET, a release candidate (a prerelease on NuGet). The stable 1.0.0 follows once the
remaining manual release checklist rows are verified (Arm64, a scheduled task, IIS, other physical and duplex
printers); see "Verified" below for what was run and what was not.

### Added

- Solution scaffold: the `PDFStream.NET` library and its xUnit.net test project, targeting
  `net8.0-windows` and `net10.0-windows`.
- `PdfPrinter.Print` for a file path, a stream or a byte array, with `PrintOptions` (printer name, document
  name, password, page range, copies, duplex, colour, fit to page or actual size, paper source, output file)
  and an optional `CancellationToken`. It never throws for bad input or printer problems: it returns a
  `PrintResult` with a `PrintStatus`, a plain-language message that says what happened and what to do next,
  and the number of pages sent.
- Page ranges such as `1-5, 8, 10-12`, printed in the order written.
- Printer lookup by the exact name Windows lists (network names included), and a check of the printer's queue
  before printing: a paused queue, "Use printer offline", a printer that is not available or being deleted,
  and a queue that cannot be opened (a stopped Print Spooler included) are refused with a message naming the
  cause. A printer that only reports Offline is not refused.
- Filled-in form fields (text fields, checkboxes and the other fields of an ordinary PDF form) print on both
  print paths. PDFium never draws form fields when it draws a page, so PDFStream.NET copies the pages with fields
  that a print call prints, in one go, inside its own in-memory copy of the PDF, with everything each page
  inherits from the PDF's page tree (its fonts, images and page boxes included), flattens the fields into the
  copies as they print, and prints the copies in place of the pages. What the pages share is copied once, and
  the copies are made only for a PDF of at most 64 MB (the copy budget). A copy is used only if it carries all
  of the page's annotations and looks exactly like the page; otherwise (for example on a page with layers the
  PDF switches off, a page with a damaged reference, or a PDF over the budget) the fields are drawn into the
  page itself, and they still print. Everything else on the page prints as before; fields not marked for
  printing stay off the paper, and pages without fields are untouched. Known limitation: a page with fields
  that takes fonts or images from the PDF's page tree, and whose copy cannot be used, prints without those
  fonts or images. Copying relies on `FPDF_ImportPagesByIndex`, which PDFium marks as experimental, tested only
  with the bundled PDFium 160.0.8165. XFA-only forms are not supported (the bundled PDFium is built without
  XFA).
- Printing straight onto the printer's page as drawing commands, with a picture fallback (at most 300 dpi)
  for drivers that refuse that; each page is scaled and turned on its own. Copies are made by the driver when
  it can, otherwise by sending the document again in the same job.
- Internal PDF engine behind an `IPdfEngine` / `IPdfDocument` seam, implemented with PDFium:
  loads a PDF from memory; tells "no password given" apart from "wrong password"; opens PDFs that
  only have an owner password without asking for one; reports page sizes in points; renders a page
  straight onto a Windows device context (with PDFium's printing flag) or onto a white bitmap at any
  resolution.
- One process-wide lock around every PDFium call, because PDFium is not thread-safe. Calls from
  several threads are safe; the lock is held per engine call, so concurrent jobs interleave at page level (the first form page of a document is a longer call; see Known limitations).
- PDFium 160.0.8165 native binaries for win-x64, win-x86 and win-arm64 (package
  `bblanchon.PDFium.Win32`), with their licences in `THIRD-PARTY-NOTICES.md`.
- Real-print acceptance tests through *Microsoft Print to PDF* that check the produced pages for ink, and a
  manual release checklist (`docs/release-checklist.md`).
- `samples/PDFStream.NET.TestPrint`: a double-click test-print program (net10.0-windows). It reads a
  commented `settings.json` next to the exe (created on the first run), lists the installed printers,
  and does a dry run by default; `ReallyPrint` set to `true` really prints. It always waits for a key
  press so the result can be read, uses only the public API, and accepts paths pasted with quote marks.
- NuGet package metadata: the package id and title `PDFStream.NET`, the README as the package page, the MIT
  licence expression, the repository and project address, tags, and `LICENSE` and `THIRD-PARTY-NOTICES.md`
  inside the package.
- Documentation: `docs/usage.md`, `docs/services-and-iis.md`, `docs/troubleshooting.md` and `CONTRIBUTING.md`.
- CI (`.github/workflows/ci.yml`): on every push and pull request, build and test both frameworks on
  `windows-latest`, report whether *Microsoft Print to PDF* exists and how many tests were skipped, pack and
  check the NuGet package, and publish the test-print sample as one self-contained exe, with `LICENSE` and
  `THIRD-PARTY-NOTICES.md` next to it (the exe carries the .NET runtime and `pdfium.dll`). Artifacts only; it
  publishes nothing and uses no secrets.

### Changed

- The product is named `PDFStream.NET` everywhere: the NuGet package (`dotnet add package PDFStream.NET`), the
  assembly (`PDFStream.NET.dll`) and the C# namespace, so code says `using PDFStream.NET;`. The projects, the
  solution and the test-print sample carry the same name. The type names (`PdfPrinter`, `PrintOptions`, ...) are
  unchanged. This was decided before the first release, while no program depends on the library yet.
- The name is written PDFStream.NET, with a capital NET (like SheetStream.NET), in the package id and title, the
  assembly, the namespace, the folders and project files, the repository address
  (https://github.com/P4Software/PDFStream.NET) and all the documentation. NuGet keeps the capitalisation of the
  first publish permanently, so it is fixed before the first release. Earlier drafts wrote it `PDFStream.net`.

- The C# language version is pinned to 12.0 instead of "latest", so the language no longer changes with the
  installed SDK. C# 12 is the newest version the .NET 8 SDK supports.

### Known limitations

- Form fields: in a PDF with three or more form pages that share one indirect `/Contents` array (and one
  indirect `/Resources` dictionary), later pages can also print the fields of earlier pages, with status `Ok`.
  The check of each page copy catches the first affected page, but the fallback that draws the fields into the
  page itself edits the shared array again. Workaround: flatten such a PDF before printing, or print its pages as
  separate documents. A characterization test pins this behaviour; fixing it means changing that test and the
  documentation. Planned for 1.0.
- Form fields: a crafted PDF with inline inherited values can make form printing use a lot of memory (about
  600 MB measured for a 1.2 MB PDF with 100 form pages); print untrusted PDFs in a separate worker process.
- The first page with form fields of a document runs one longer engine call that copies every form page the call
  prints (about 77 ms on x64 and 95 ms on x86 for 500 form pages, as measured in a review); it holds the
  process-wide lock and cannot be cancelled.
- If reloading a flattened page fails, which is practically unreachable, the page is drawn with blank form
  fields and status `Ok`.

### Verified

Test hosts actually run for this change (one Windows 11 x64 machine, .NET SDK 11.0.100; the test counts are
from the last run, on 2026-11-21, Debug build, after the name was set to PDFStream.NET):

- win-x64: `net8.0-windows` (452 tests) and `net10.0-windows` (477 tests), all passed, none skipped.
- win-x86: `net8.0-windows` (452 tests) and `net10.0-windows` (477 tests)
  (`dotnet test --project tests/PDFStream.NET.Tests/PDFStream.NET.Tests.csproj --arch x86`), all passed, none
  skipped; the form, engine, real-print and memory tests logged `Process architecture: X86`. On an earlier
  32-bit `net10.0-windows` run that day, one real-print test timed out after 30 seconds waiting for
  *Microsoft Print to PDF* to finish writing its file, and the re-run passed; that wait is now 120 seconds, and
  a timeout reports the state of the print queue.
- win-arm64: **not run**. No arm64 machine was available, and an x64 machine cannot execute arm64
  code. The arm64 `pdfium.dll` is present in the package and exports the same functions, but
  loading it is unverified.
- On 2026-11-20, under the package's earlier id (before the name PDFStream.net was chosen): the NuGet package
  from a separate consumer app outside the repository, restored from a local folder
  into an empty package cache, with the .NET 10 SDK (10.0.404) on `net8.0-windows` and `net10.0-windows` and
  the .NET 8 SDK (8.0.428) on `net8.0-windows`: for win-x64, win-x86 and win-arm64, both `dotnet build -r`
  and `dotnet publish -r` put the `pdfium.dll` of that architecture next to the exe (checked by SHA-256
  against the PDFium package and by the file's machine type); a build with no runtime identifier puts all
  three under `runtimes`. The x64, x86 and no-runtime-identifier builds were run and printed a two-page PDF
  to *Microsoft Print to PDF* (two pages in the output file). The arm64 builds were checked as files only.
- On 2026-11-21, under the spelling `PDFStream.net` (lowercase, before the final spelling PDFStream.NET was chosen):
  the package was packed again and
  used from separate win-x64 and win-x86 apps outside the repository (empty package cache, local folder feed,
  `using PDFStream.net;`); both printed a two-page PDF to *Microsoft Print to PDF* (two pages in the output file) and
  `pdfium.dll` of the right architecture was next to the exe. The package holds `lib/net8.0-windows7.0/PDFStream.net.dll`
  and `lib/net10.0-windows7.0/PDFStream.net.dll`; the self-contained test-print sample was published as
  `PDFStream.net.TestPrint.exe` and its dry run says `PDFStream.net test print`.
- On 2026-11-21, still under the lowercase spelling, after the form-printing changes of that day: `dotnet pack -c Release` into a folder outside the
  repository gave `PDFStream.net.1.0.0-preview.nupkg`, and the package check from `ci.yml` passed against it. A
  separate win-x64 app on `net10.0-windows` restored it from that folder into an empty package cache, reported
  the assembly and the namespace as `PDFStream.net`, and printed a one-page PDF with a filled form field to
  *Microsoft Print to PDF* (status Ok, one page, output file written; its content was not inspected).
- On 2026-11-20: the self-contained single-file test-print sample (win-x64) printed a two-page PDF to
  *Microsoft Print to PDF*.
- On 2026-11-21, still under the lowercase spelling, with the version set to 1.0.0-rc.1: `dotnet pack -c Release` into a folder outside the repository
  gave `PDFStream.net.1.0.0-rc.1.nupkg` (lowercase spelling; nuspec version `1.0.0-rc.1`; `AssemblyVersion` and `FileVersion` 1.0.0.0; the
  informational version is `1.0.0-rc.1` plus the commit hash), and the package check from `ci.yml` passed against it.
  A separate win-x64 app on `net10.0-windows` restored it (`<PackageReference Include="PDFStream.net" Version="1.0.0-rc.1" />`)
  from that folder into an empty package cache and printed a two-page PDF to *Microsoft Print to PDF* (status Ok,
  two pages, output file written with two pages).
- On 2026-11-21, after the name was set to `PDFStream.NET` (capital NET): `dotnet build -warnaserror` gave 0 warnings
  on both frameworks; `dotnet pack -c Release` into a folder outside the repository gave
  `PDFStream.NET.1.0.0-rc.1.nupkg` (nuspec id and title `PDFStream.NET`, repository
  `https://github.com/P4Software/PDFStream.NET`, `lib/net8.0-windows7.0/PDFStream.NET.dll` and
  `lib/net10.0-windows7.0/PDFStream.NET.dll`), and the package check from `ci.yml` passed against it. The check
  failed, as it must, against a pack with the lowercase id, one with a lowercase assembly name and one with the
  lowercase repository address. A separate win-x64 app on `net10.0-windows` restored it into an empty package cache,
  wrote `using PDFStream.NET;`, printed a one-page PDF to *Microsoft Print to PDF* (status Ok, output file written),
  and `pdfium.dll` of the right architecture was next to the exe. The test-print sample was published the way CI does
  it: `PDFStream.NET.TestPrint.exe` with `LICENSE` and `THIRD-PARTY-NOTICES.md` beside it, and its dry run says
  `PDFStream.NET test print`.
