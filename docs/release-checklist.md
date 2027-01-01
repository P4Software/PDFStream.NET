# PDFStream.NET release checklist

Run these checks before each release. Rows marked "Not run" have not been done: nothing here counts as
verified until someone has run it, written the machine, the date, the result and their initials in the row,
and (for a failure) opened an issue. Never change a result to Pass from memory.

How to read the result column: **Pass**, **Fail** (write what happened), **Not run**.

## Releases so far

| Version | On nuget.org | Manual checks (section 2) at the time |
| --- | --- | --- |
| 1.0.0-rc.1 | Published on 2026-11-21, as a prerelease | All rows Not run |
| 1.0.0-rc.2 | Never published. It was prepared on 2026-11-21 (icon, package readme, description, tags, release notes; the library code of 1.0.0-rc.1), and everything in it ships in 1.0.0-rc.3 | All rows Not run |
| 1.0.0-rc.3 | Never published. It had the package page of 1.0.0-rc.2 and the library changes since 1.0.0-rc.1, and everything in it ships in 1.1.1 | All rows Not run |
| 1.1.1 | Published on 2027-01-01, the first stable version. The library code is that of 1.0.0-rc.3 | One physical printer Pass (section 2), the others Not run |

The owner decided on 2026-12-31 to release 1.1.1 as stable with the rows in section 2 still open. They stay open until
someone has run them, and the README and the package page say so.

## 1. Automated checks (run by the test suite)

The real-print acceptance tests print through *Microsoft Print to PDF* into a temporary file, re-open the
produced PDF with the library's own engine and check the page count and that no page is blank. Run them with:

```
dotnet test --project tests/PDFStream.NET.Tests --filter-trait "Category=RealPrinter"
dotnet test --project tests/PDFStream.NET.Tests --filter-trait "Category=RealPrinter" -f net10.0-windows --arch x86
```

The first command runs both frameworks in a 64-bit process, the second net10.0-windows in a 32-bit one. They run only the
tests with the trait `Category=RealPrinter`, 14 on each framework, and none of these prints through a worker process. The full suites do: they contain these 14 and other real prints to the same printer, in the test
process and in a worker process. For a release, run the full suites with the commands in
[CONTRIBUTING.md](../CONTRIBUTING.md#build-and-test).

A machine without the printer skips them and says why. They do not replace the manual checks in section 2:
Print to PDF has no paper, no tray, no duplex unit and no queue that can go offline.

| Check | Machine | Date | Result | Initials |
| --- | --- | --- | --- | --- |
| Real-print tests, x64 host, net10.0-windows | Windows 11 x64 developer workstation | 2026-11-21 | Pass (8 of 8), including the vector-path and form-field checks, in the full net10.0-windows suite (475 of 475, Release, none skipped) on the code with that day's form-printing changes | |
| Real-print tests, x86 (32-bit) host, net10.0-windows | Windows 11 x64 developer workstation | 2026-11-21 | Pass (8 of 8), including the vector-path and form-field checks, in the full suite with `--arch x86 --framework net10.0-windows` (475 of 475, Release, none skipped) on the code with that day's form-printing changes; an earlier run that day failed one test (`Copies_two_produces_doubled_pages`: Print to PDF had not finished writing the file after 30 seconds; the wait is now 120 seconds) | |
| Real-print tests, x64 host, net8.0-windows | Windows 11 x64 developer workstation | 2026-11-21 | Pass (8 of 8), in the full net8.0-windows suite (450 of 450, Release, none skipped) on the code with that day's form-printing changes | |
| Real-print tests, x86 (32-bit) host, net8.0-windows | Windows 11 x64 developer workstation | 2026-11-21 | Pass (8 of 8), in the full suite with `--arch x86 --framework net8.0-windows` (450 of 450, Release, none skipped) on the code with that day's form-printing changes | |
| Real-print tests, x64 host, net10.0-windows, on the code of 1.0.0-rc.3 | Windows 11 x64 developer workstation | 2026-12-29 | Pass (14 of 14), in the full net10.0-windows suite, which also prints through worker processes (1124 tests, Release: 1123 passed, 1 skipped, see below) | |
| Real-print tests, x86 (32-bit) host, net10.0-windows, on the code of 1.0.0-rc.3 | Windows 11 x64 developer workstation | 2026-12-29 | Pass (14 of 14), in the full suite with `--arch x86 --framework net10.0-windows`, which also prints through worker processes (1124 tests, Release: 1123 passed, 1 skipped, see below) | |
| Real-print tests, x64 host, net8.0-windows, on the code of 1.0.0-rc.3 | Windows 11 x64 developer workstation | 2026-12-29 | Pass (14 of 14), in the full net8.0-windows suite, which also prints through worker processes (1065 tests, Release: 1064 passed, 1 skipped, see below) | |
| Real-print tests, x86 (32-bit) host, net8.0-windows, on the code of 1.0.0-rc.3 | Windows 11 x64 developer workstation | 2026-12-29 | Pass (14 of 14), in the full suite with `--arch x86 --framework net8.0-windows`, which also prints through worker processes (1065 tests, Release: 1064 passed, 1 skipped, see below) | |
| Full suites, x64 host, both frameworks, on the code of 1.0.0-rc.3 | GitHub-hosted runner, `windows-latest` (x64) | 2026-12-30 | Pass, in the CI job "Build, test and pack (windows-latest)". The full suites contain the real-print tests and also print through worker processes (net10.0-windows: 1124 tests, 1122 passed, 2 skipped; net8.0-windows: 1065 tests, 1063 passed, 2 skipped; Release, see below) | |
| Full suites, x86 (32-bit) host, both frameworks, on the code of 1.0.0-rc.3 | GitHub-hosted runner, `windows-latest`, in a 32-bit process | 2026-12-30 | Pass, in the CI job "Test in a 32-bit process (windows-latest, x86)". The full suites contain the real-print tests and also print through worker processes (net10.0-windows: 1124 tests, 1122 passed, 2 skipped; net8.0-windows: 1065 tests, 1063 passed, 2 skipped; Release, see below) | |
| Full suites, Arm64 host, both frameworks, on the code of 1.0.0-rc.3 | GitHub-hosted runner, `windows-11-arm`, built and run natively on Arm64 | 2026-12-30 | Pass, in the CI job "Build and test on Arm64 (windows-11-arm)". The full suites contain the real-print tests and also print through worker processes (net10.0-windows: 1124 tests, 1122 passed, 2 skipped; net8.0-windows: 1065 tests, 1063 passed, 2 skipped; Release, see below) | |

The test skipped on 2026-12-29 is about paper sources. It needs the printer *Microsoft XPS Document Writer*, which is not
installed on that machine. It is not one of the real-print tests.

The two tests skipped on 2026-12-30 are the same in all three jobs. `PrinterLocatorTests.Known_paper_source_is_applied_ignoring_case`
is that same test: the runners do not have that printer either. `WorkerPrintTests.A_relative_output_file_is_taken_from_the_folder_of_the_caller`
is skipped because the temporary folder there is on another drive than the current folder. The run was for commit 856aed9.
The Arm64 job does not replace the manual check on an Arm64 PC in section 2.1, where someone prints and looks at the result.

One later CI job on 2026-12-30 failed, on commit b8a5f2f, which changed only pages. Five of the six jobs on that commit
passed. In the pull request's job "Test in a 32-bit process (windows-latest, x86)", the `net8.0-windows` step failed in one
test, `RealPrintTests.Print_to_pdf_uses_the_vector_path_not_the_bitmap_fallback`. The print call had returned with success
after drawing three pages, and the output file existed, but it was not finished within the 120 seconds the test waits. The
last problem the test saw when it opened the file was that another process was using it. The message did not say when that
was. The file may have been locked to the end, or locked for a moment and then left empty.

The printer was not merely slow. The six CI runs up to then hold 34 runs of a suite. In the other 33, this test took 0.7 to
2.9 seconds, and no other real-print test in any of them took more than 3.9 seconds. In the failed run, the 13 real-print
tests after it passed in 1 to 2.4 seconds each, and the worker tests that printed during the 120 seconds passed. In every
32-bit `net8.0-windows` run, this test is the first real-print test, 8 to 12 seconds after the start, while five to seven
worker tests are running; that was so in the runs that passed too. The message counted two jobs in the queue, which tells
nothing, because a 32-bit run leaves two "Deleting" entries there anyway.

CI has kept the Windows print log since commit 15ec6d6. Its first two runs, also on 2026-12-30, passed in all six jobs, but
the logs show that Windows lost nine print jobs with the error 0x88985006, the one
[troubleshooting.md](troubleshooting.md#it-says-printed-but-nothing-came-out) describes:

- Each x64 and each Arm64 CI job lost two of its first four print jobs, and one of the two 32-bit CI jobs lost one of its
  first two. So five of the six CI jobs were hit. No later print job was, although later tests start four together too.
  The error came 1.4 to 2.4 seconds after the first print job was spooled: event 824 in the Operational log ("The print
  filter pipeline process was terminated") and event 372 in the Admin log.
- All nine were printed by worker processes. Their results were `Ok`, and the tests that print them do not look at the
  output file, which is why CI passed.
- In a 32-bit CI job, the first two print jobs are the one of the test that failed on b8a5f2f, printed in the test process,
  and one of a worker, about 0.1 seconds later or at the same moment. The one that was lost was the worker's.

This is a lead and not the cause. There is no print log of the failed run, so it is not confirmed that this error stopped
that file, and no job printed in the program's own process has been seen to be lost to it. If the test fails again, its
message now says how long before the end of the wait the last problem was seen, how large the file is, which processes
Windows names as having it open, and every job in the queue.

What the 14 tests cover: three pages in, three pages out and none blank; five pages of mixed sizes and
orientations; pages at actual size, small ones and ones of 200 x 200 inches, with plain content, an image mask and a
blend mode, whose middle comes out in the middle of the sheet; a page range; two software copies (Print to PDF reports a
maximum of 1 copy); a password-protected PDF with the right password; a wrong password returning PasswordInvalid and
writing no file; a filled-in form (a text field and a ticked checkbox) whose fields come out inked; and that Print to PDF
received the pages as drawing commands on the device context (vector path), not as bitmaps.

What the full suites print through a worker process: the same pages as without one; a job with the lowest memory limit and
a time limit; a job cancelled between two pages; a worker that is ended in the middle of a job, and what becomes of its
print job; and several workers that print to one queue at the same moment.

Known behaviour found while writing them: when the print call returns, *Microsoft Print to PDF* may not have
finished writing the output file yet (a read straight afterwards failed with "file in use" in the 32-bit
host). The tests wait for the file to be complete. A program that opens the output file right after printing
must do the same.

## 2. Manual checks

Each check needs real hardware or a real Windows setup that the test suite cannot reproduce.

### 2.1 Processor architectures

Print a multi-page PDF with the sample or your own program built for each architecture and look at the paper
(or the produced file): all pages, right orientation, nothing cut off.

| Check | Machine | Date | Result | Initials |
| --- | --- | --- | --- | --- |
| Print on x86 (32-bit) Windows or a 32-bit process on a physical printer | | | Not run | |
| Print on arm64 Windows (a real arm64 PC, not an emulator of x64) | | | Not run | |

### 2.2 Where the program runs

| Check | Machine | Date | Result | Initials |
| --- | --- | --- | --- | --- |
| Run from a Windows service under a normal service account (not LocalSystem, not an administrator), printing to a printer that account can use | | | Not run | |
| Run from a Task Scheduler task ("Run whether user is logged on or not") | | | Not run | |
| Run from an IIS application pool: an ASP.NET Core app printing to a printer visible to the app pool identity | | | Not run | |
| Worker process in a Windows service under a normal service account: the service prints with `PrintOptions.Worker` and starts itself as the worker | | | Not run | |
| Worker process under IIS: an ASP.NET Core app, hosted in-process, prints through a small worker program named in `PrintWorkerOptions.ExecutablePath`, under the application pool identity | | | Not run | |
| Worker process of another architecture: a 32-bit program prints through a 64-bit worker program | | | Not run | |
| Worker ended by `Timeout` in the middle of a job on a physical printer, once with a 64-bit and once with a 32-bit worker: write down what `Details` and `printJob` in the `WorkerEnded` event say, what is left in the queue and what comes out on paper | | | Not run | |
| The same under `LocalService`, `NetworkService` or an application pool identity: write down whether the unfinished job is recognised, and the account name Windows writes on it | | | Not run | |
| The same on a printer shared by a print server: write down whether the unfinished job is recognised and removed | | | Not run | |
| The same on a PC whose name is longer than 15 characters: write down whether the unfinished job is recognised, and the computer name Windows writes on it | | | Not run | |

Reported, not signed off: on 2026-11-21, one real print through an installed print service on one PC was
reported as working. The Windows service row above stays Not run until someone records the machine, the
service account, the printer, the date and the result in it.

### 2.3 Printers and paper

| Check | Machine | Date | Result | Initials |
| --- | --- | --- | --- | --- |
| A physical printer: a multi-page PDF comes out complete, correctly scaled and in the right orientation | HP Color LaserJet MFP M281fdw (network, HP PCL-6 V4 driver), Windows 11 x64 workstation, package 1.1.1, net10.0-windows, 64-bit | 2026-12-31 | Pass: 2 Letter pages in colour, text, coloured squares and the border on all four sides came out right. One more page printed the same way through a worker process | GT |
| A physical duplex printer: `DuplexMode.LongEdge` and `DuplexMode.ShortEdge` give the right binding edge on a 4-page PDF | | | Not run as written. On 2026-12-31 `LongEdge` put a 2-page PDF on both sides of one sheet, on the HP printer above; `ShortEdge` and 4 pages are open | |
| A 5-page PDF with mixed sizes and orientations (A4 portrait and Letter landscape alternating): every page fits the sheet, landscape pages are turned, nothing is cut off | | | Not run | |
| A network printer that Windows lists as Offline (the status comes from SNMP) but that is on and reachable still prints | | | Not run | |
| Duplex with software copies (`Copies` above what the driver supports) and a PDF with an odd page count: the copies are collated | | | Not run | |

Known limitation for the duplex row: with software copies and an odd page count, the next copy starts on
the back of the last sheet of the previous copy. Record in the row that this was seen, and do not mark the
check as Fail for it.

### 2.4 Printer problems return a result, never an exception

Each of these must return `PrintStatus.PrinterUnavailable` with the matching plain-language message and must
not throw or hang.

| Check | Machine | Date | Result | Initials |
| --- | --- | --- | --- | --- |
| A paused print queue: the message says the printer is paused and to resume it | | | Not run | |
| The Print Spooler service stopped: the message says the Print Spooler is not running and to start it | | | Not run | |

## 3. Vector path on other drivers

The automated test confirms that *Microsoft Print to PDF* gets vector drawing commands and not the bitmap
fallback. For another driver, the diagnostics say which path each page took: the event `PagePainted` has `method`
(`DrawingCommands` or `Pictures`) and `pictureReason`, and `JobStop` has `pagesAsCommands` and `pagesAsPictures`. Listen
as described under [Diagnostics](usage.md#diagnostics) in the usage guide, at the level Verbose. The events say what was
sent to the driver, not what it made of it, so look at the paper as well.

| Check | Machine | Date | Result | Initials |
| --- | --- | --- | --- | --- |
| Physical printer, a PDF with small text and barcodes: `PagePainted` says `DrawingCommands` for every page and `JobStop` has 0 in `pagesAsPictures` (if not, write down `pictureReason`), and small text and barcodes are sharp on the paper | | | Not run | |
