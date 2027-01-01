# Contributing to PDFStream.NET

Thank you for helping. Bug reports, printer and driver reports, documentation fixes and pull requests are all
welcome. Please open an [issue](https://github.com/P4Software/PDFStream.NET/issues) before a large change, so we
can agree on the approach first.

## What you need

- Windows 10 or 11, x64.
- The .NET 10 SDK, any 10.0.x version (it builds both targets, `net8.0-windows` and `net10.0-windows`). It is
  required because `global.json` pins it, so that every machine and CI build with the same SDK. A newer SDK may be
  installed alongside it, but on its own it is not enough: `dotnet` then stops and says no compatible SDK was found.
- The .NET 8 runtime, to run the `net8.0-windows` tests. Microsoft's support for .NET 8 ended on 10 November 2026, but
  the package keeps its `net8.0-windows` build for all 1.x versions, so that build is still tested on every change. It
  is planned to be removed in 2.0.
- For the 32-bit test runs: the x86 .NET 8 and .NET 10 runtimes.
- *Microsoft Print to PDF* (it ships with Windows 10 and 11) for the real-print tests. Without it those tests,
  and the library tests that need a real printer name, skip themselves and say why.

## Always run commands from the repository root

`global.json` in the repository root switches `dotnet test` to Microsoft Testing Platform. The .NET SDK only
finds that file from the current folder upwards, so run every command below from the root of your clone.

From any other folder, `dotnet test` falls back to the older VSTest mode and fails. With the Testing Platform
options it does not understand `--project`:

```text
MSBUILD : error MSB1001: Unknown switch.
Switch: --project
```

and with a VSTest-style project argument it stops with:

```text
error : Testing with VSTest target is no longer supported by Microsoft.Testing.Platform on .NET 10 SDK and later.
```

For the same reason, filter tests with the Testing Platform options (`--filter-method`, `--filter-class`,
`--filter-trait`), never with the VSTest `--filter` option.

## Build and test

```text
dotnet build
dotnet test --project tests/PDFStream.NET.Tests/PDFStream.NET.Tests.csproj --framework net8.0-windows
dotnet test --project tests/PDFStream.NET.Tests/PDFStream.NET.Tests.csproj --framework net10.0-windows
```

Run both frameworks before you open a pull request. The sample's tests only exist for `net10.0-windows`,
because the sample targets only that framework.

One test, one class, or one category:

```text
dotnet test --project tests/PDFStream.NET.Tests/PDFStream.NET.Tests.csproj --framework net10.0-windows --filter-method "PDFStream.NET.Tests.Acceptance.RealPrintTests.Prints_three_page_pdf_to_file_with_three_pages_and_non_blank_output"
dotnet test --project tests/PDFStream.NET.Tests/PDFStream.NET.Tests.csproj --framework net10.0-windows --filter-class "PDFStream.NET.Tests.PdfPrinterTests"
dotnet test --project tests/PDFStream.NET.Tests --filter-trait "Category=RealPrinter" --framework net8.0-windows
```

32-bit (x86) runs, which load the x86 `pdfium.dll`:

```text
dotnet test --project tests/PDFStream.NET.Tests/PDFStream.NET.Tests.csproj --arch x86 --framework net8.0-windows
dotnet test --project tests/PDFStream.NET.Tests/PDFStream.NET.Tests.csproj --arch x86 --framework net10.0-windows
```

CI repeats these on every push and pull request: one job runs both suites in a 32-bit process, and another builds and
runs them on GitHub's Arm64 Windows runner, so you do not need such a machine to see whether a change breaks Arm64.
Arm64 cannot be tested on an x64 machine, and the Arm64 job does not replace the check in the release checklist:
printing on a real Arm64 PC, and looking at the result, stays a manual check.

The real-print tests print to *Microsoft Print to PDF* into a temporary folder, open the produced PDF again and
count its pages and the ink on each page. A real print must never be judged by its status alone. These tests can leave
small folders named `PDFStream.NET-*` in the temporary folder, when Windows is still writing the output file while the
folder is being deleted. You can delete them.

**When a real-print test says that the printer did not finish writing a file**, keep the whole message before you run the
test again. It says how long before the end of the wait the last problem with the file was seen: a small number means that
the file was locked or missing to the end, a large one that it could be opened later but stayed empty. It also says whether
the file exists and how large it is, which processes Windows names as having it open, and which jobs are in the queue, each
with its status, its pages and the time it was submitted (in UTC). This failure happened once in CI, on 2026-12-30. The
cause is not confirmed; the [release checklist](docs/release-checklist.md#1-automated-checks-run-by-the-test-suite) says
what was seen. Please add what you find to an issue, and do not make the test wait longer or try again: that would only
hide it.

**The print log of Windows** says what happened to a job after the print call returned. In CI it is with the test results,
in the artifact `test-results`, `test-results-x86` or `test-results-arm64` of the run: `print-log-admin.txt`,
`print-log-operational.txt` and `print-queue.txt`. On your own PC, look in Event Viewer under Applications and Services
Logs, Microsoft, Windows, PrintService; the Operational log there is off until you switch it on. A job that failed has event
372 in the Admin log and mostly event 824 in the Operational log. Event 372 calls every job "Print Document"; the name of the
job is in event 824. A CI run that passes has such events too:

- **Normal:** event 824 for a job named `PDFStream.NET-test-` and a long number, with 0x80511001 or 0x80070057 (in event 372:
  2152796161 or 87). In the CI runs of 2026-12-30, each of these was the job of a worker that
  `UnfinishedJobTests.The_job_of_a_worker_that_was_ended_does_not_stay` ends on purpose, two for each suite on x64 and
  Arm64. In a 32-bit run the same jobs have no such event; they stay in the queue as "Deleting".
- **Not explained:** event 372 with error 3 (the path is not found) and no event 824. It was seen three times, only in 32-bit
  runs that passed. The logs do not show which test printed the job.
- **The Windows fault:** event 824 with 0x88985006 (in event 372: 2291683334), for a job named "PDF document", which is the
  default name, among the first jobs of the machine. The result of the print was `Ok`, but its file is not written. Five of
  the first six CI jobs with a print log had one or two of these, and passed, because the tests that print those jobs do
  not look at the file. See [troubleshooting.md](docs/troubleshooting.md#it-says-printed-but-nothing-came-out).

### The tests of the worker process

A print with `PrintOptions.Worker` starts a second process, so the tests need a program to start. That is
`tests/PDFStream.NET.TestWorker`: an ordinary worker that calls `PdfPrintWorker.TryRun`, and the bad ones as well. It
decides by the name of its own `.exe` which one it is, and `WorkerFixture.PathOf` makes a copy with the right name next to
it: `PDFStream.NET.TestWorker.Hangs.exe` never answers, `...Crashes.exe` crashes, and `BadWorker.cs` has the list. To test
a new way to misbehave, add a value to `Behaviour` and a case. Building the test project builds this program too.

- A test that starts a worker checks with `WorkerWatch` that it is gone afterwards.
- What the program and the worker say to each other is in frames (`src/PDFStream.NET/Workers/WorkerFrame.cs`). **Raise
  `WorkerHost.ProtocolVersion` with every change of a frame**, of its content or of the order they come in: the two
  programs can have been built with different versions of the library, and the number is how they notice.
- What comes from a worker is checked as if a hostile PDF had sent it. A new frame or field needs a check, and a bad
  worker that sends a wrong one.

**A 32-bit test run leaves entries in the print queue.** Some tests end a worker in the middle of a real job. In a 32-bit
run on 64-bit Windows, two such jobs for each run stay in the queue of *Microsoft Print to PDF* as "Deleting" until
`splwow64.exe`, the helper through which 32-bit programs print, ends. They print nothing and do no harm. They go when you
sign out, or when you end `splwow64.exe` while no 32-bit program is printing. To leave none, run the 32-bit suites in a
logon session of their own, where Windows starts a helper of its own, and end that helper when the tests are done. The
Windows function `CreateProcessWithLogonW` with `LOGON_NETCREDENTIALS_ONLY` makes such a session; the name and the password
it takes can be anything, because they are only used for network access. `runas /netonly` should do the same from a command
prompt, but that has not been tried.

Telemetry: to keep the .NET CLI and the Testing Platform from sending usage data, set
`DOTNET_CLI_TELEMETRY_OPTOUT=1` and `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` in your environment (CI does).

## Package and sample

```text
dotnet pack src/PDFStream.NET/PDFStream.NET.csproj --configuration Release --output artifacts/package
dotnet publish samples/PDFStream.NET.TestPrint/PDFStream.NET.TestPrint.csproj --framework net10.0-windows --configuration Release --runtime win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -p:PublishDocumentationFiles=false --output artifacts/testprint
```

The package is named `PDFStream.NET`, so `dotnet pack` writes `artifacts/package/PDFStream.NET.<version>.nupkg`
(`PDFStream.NET.1.1.1.nupkg` for the current version). The version is set in one place, `VersionPrefix` (and
`VersionSuffix` for a prerelease) in `Directory.Build.props`, and the package check, `.github/scripts/check-package.ps1`, expects the
same version: change both together when a new version is released. The check also compares the PDFium version the
package depends on with the one its `THIRD-PARTY-NOTICES.md` describes, and the package's
`THIRD-PARTY-NOTICES-rust-library.html` with the size and SHA-256 those notices state; it has no PDFium version of its
own to keep up to date. Run the check locally after a pack:

```text
pwsh -File .github/scripts/check-package.ps1 -PackageFolder artifacts/package
```

`dotnet pack` also runs NuGet package validation. The pack fails when the two target frameworks do not expose a
compatible API, or when the public API breaks compatibility with the baseline version on nuget.org
(`PackageValidationBaselineVersion` in the library's project file). If a break is intended, run the pack once more
with `-p:ApiCompatGenerateSuppressionFile=true` and commit the `CompatibilitySuppressions.xml` it writes next to the
project file.

The package page on nuget.org is `src/PDFStream.NET/README.nuget.md`, packed as `README.md`; the repository's own
`README.md` is the GitHub page and is not packed. Write the package readme for nuget.org: no HTML, only absolute
`https` links, and images only from hosts nuget.org allows (for example `img.shields.io`). Its
`dotnet add package PDFStream.NET --version <version>` line must name the version being released; the package check
fails otherwise. The package icon, `src/PDFStream.NET/icon.png`, is drawn by `tools/make-icon.ps1`
(`pwsh -File tools/make-icon.ps1`): change the script and run it again rather than editing the picture.
The assembly inside it is `PDFStream.NET.dll` and the namespace is `PDFStream.NET`.

The package does not contain `pdfium.dll` itself: it depends on the `bblanchon.PDFium.Win32` package, whose
`runtimes/win-x64`, `win-x86` and `win-arm64` folders give a consuming app the right copy. If you change
anything about packaging, check it from a separate consumer app outside the repository: reference the package
with `<PackageReference Include="PDFStream.NET" Version="<version>" />`, add
`artifacts/package` as a package source in that app's `nuget.config`, point `NUGET_PACKAGES` at an empty
folder (so an older copy of the package in your cache cannot stand in for the new one), build and publish it
with `-r win-x64`, `-r win-x86`, `-r win-arm64` and with no runtime identifier, for `net8.0-windows` and
`net10.0-windows`, and check that the `pdfium.dll` next to the exe is the one for that architecture and that
`es\PDFStream.NET.resources.dll` is there. CI checks
the package's own contents (licence, both notices files, package readme, icon, the library and its Spanish texts for both
frameworks, metadata, the PDFium dependency) on every run.

The publish command makes one exe that includes .NET and `pdfium.dll`, so it runs by double-click on a
machine without .NET.

## Updating PDFium

The PDFium build is set in one place, the `PdfiumPackageVersion` property in `src/PDFStream.NET/PDFStream.NET.csproj`.
To only try another build, leave the file alone and add `-p:PdfiumPackageVersion=<version>` to `dotnet build` or
`dotnet pack`; run `dotnet restore` afterwards to go back to the set version.

Two things tell you about a new build. Every week the **Test with the newest PDFium** workflow
(`.github/workflows/pdfium-latest.yml`) runs both test suites against the newest package on nuget.org; it tests
behaviour only and does not compare the headers (step 2). And Dependabot opens a pull request that raises
`PdfiumPackageVersion`; its CI run fails at the package check on purpose, because the notices still describe the old
build. Treat that pull request as a reminder: do the steps below, on its branch or on your own, and never merge it as
it is.

To move to a new build:

1. Check both builds against their releases, the one in use first:

   ```text
   pwsh -File tools/check-pdfium-release.ps1 -PackageVersion <version in use>
   pwsh -File tools/check-pdfium-release.ps1 -PackageVersion <new version>
   ```

   The script downloads the release archives, checks them against their published digests and against the NuGet
   package, and compares the licence files, `VERSION` and build settings of the three architectures. If one of those
   checks fails, stop: do not use that build. For the version the notices describe it also compares
   `THIRD-PARTY-NOTICES-rust-library.html` with the archives and with the size and SHA-256 in the notices; if only that
   fails, the repository's notices are wrong and not the build.
2. Compare the headers in the two `include` folders the script names, before changing the version, for everything
   `src/PDFStream.NET/Engine/PdfiumNative.cs` relies on: the return type, parameters and `FPDF_CALLCONV` of each
   function, the structures, the constants, and the `FPDF_FORMFILLINFO` versions PDFium accepts. The declarations are
   written by hand, so a changed signature gives no error; it corrupts calls. Check too that the new `pdfium.dll`
   exports every one of those functions, under its plain name, for all three architectures.
3. Set `PdfiumPackageVersion` to the new version.
4. Update the notices: `pwsh -File tools/check-pdfium-release.ps1 -UpdateNotices` writes the version, what was
   checked, today's date and the licence texts into `THIRD-PARTY-NOTICES.md`. One text is too large for that file, the
   licence page of the Rust Standard Library: the script copies it to `THIRD-PARTY-NOTICES-rust-library.html`, byte for
   byte, and writes its size and SHA-256 into the notices. Commit the two files together and never edit the page;
   `.gitattributes` keeps git from converting its line endings. The script stops if a licence file was added or
   removed: read the new licence, correct the list in the script, the table "Libraries compiled into pdfium.dll" and
   the credit lines, and run it again. Read the diff of both files even when it does not stop, because a licence can
   change under the same file name. The paragraphs about the Rust Standard Library below that table are written by hand
   for one build: they name crates, versions, a Rust commit and a search of `pdfium.dll`. Repeat those checks for the
   new build and correct the text, and look in the page for other licences that are not permissive.
5. Run the test suites on both frameworks, in a 64-bit and in a 32-bit (x86) process, with the commands under
   [Build and test](#build-and-test). A pixel or form test that fails is a change in how PDFium draws: find out what
   changed, do not adjust the test. CI runs the suites on an Arm64 runner too, but printing on a real Arm64 PC is a
   manual check; say so if it was not done.
6. Pack and run the package check. It fails while the notices and the dependency name different PDFium versions, or
   while the two notices files do not belong together.
7. Search the documents for the old version (`git grep <old build number>`). Records of what was measured or checked
   with a given build stay as they are; repeat a measurement before you give it the new number. Add the update to
   `CHANGELOG.md`.

## Before a release

Work through the [manual release checklist](docs/release-checklist.md). Nothing in it counts as verified until
someone has run the check and written the machine, the date and the result in the row. Never mark a row from
memory.

## Releasing

Releases are published to nuget.org by the **Publish to NuGet** workflow (`.github/workflows/publish.yml`) with
NuGet Trusted Publishing: GitHub gives the workflow a short-lived token, nuget.org exchanges it for an API key that
is valid for one hour, and the workflow pushes with it. No API key is stored anywhere, so there is none to rotate
or leak. The workflow runs only when started by hand and only from `main`. After a check of the branch it has three
jobs:

1. **build** restores, builds with warnings as errors, runs both test suites, packs and runs the package check. It
   has no access to nuget.org and cannot change the repository.
2. **publish** waits for a reviewer. The build and the tests have passed by then, so what is approved is a package
   that already exists. The job checks that it received that same package (by SHA-256), runs the package check again,
   attests the package and pushes it.
3. **release** creates the tag `v<version>` at the commit that was built and a GitHub Release with the package
   attached. It runs only when a new version was really published.

One-time set-up (the owner):

1. On nuget.org, open your name menu, choose **Trusted Publishing** and add a policy: Repository Owner
   `P4Software`, Repository `PDFStream.NET`, Workflow File `publish.yml` (the file name only), Environment
   `release`, with the scope to push new versions of the package `PDFStream.NET`.
2. On GitHub, in the repository settings, create the environment `release` with a required reviewer.
3. Add the repository secret `NUGET_USER` with the nuget.org profile name (not an e-mail address) as its value.
4. Protect `main` with the ruleset in `.github/rulesets/main.json`: in the repository settings open **Rulesets**, then
   **New ruleset** > **Import a ruleset**, choose the file, check what it shows and click **Create**. GitHub does not
   read that folder by itself: the file does nothing until it is imported, and a later change to it has to be made in
   the settings as well. The ruleset blocks deleting `main` and force pushes to it, and lets changes in only through a
   pull request whose "Build, test and pack (windows-latest)" check passed. It asks for no approval, because the
   repository has one maintainer, and nobody can bypass it, the owner included. The 32-bit and Arm64 jobs are not
   required checks.
5. Switch on Dependabot security updates: in the repository settings open **Advanced Security** and click **Enable**
   next to **Dependabot security updates**. The weekly version updates need no setting; `.github/dependabot.yml`
   starts them once it is on `main`.

If nuget.org shows the new policy as temporarily active (it does this when it cannot yet look up the repository's
IDs, usually for private repositories), it stays active for 7 days and becomes permanently active with the first
successful publish.

Each release:

1. Set the version: `VersionPrefix` (and `VersionSuffix` for a prerelease) in `Directory.Build.props`, the pinned version in
   `.github/scripts/check-package.ps1`, and the status and the `--version` install line in
   `src/PDFStream.NET/README.nuget.md`.
   Add the version's section to `CHANGELOG.md` and update `PackageReleaseNotes` in the library's project file.
   In the same project file, move `PackageValidationBaselineVersion` to the version that was last published on
   nuget.org (not the one being released, which is not there yet).
2. Merge to `main` once CI is green.
3. On GitHub, open **Actions**, choose **Publish to NuGet**, then **Run workflow** with `main` selected.
4. Wait for the build job. If it fails, nothing is published and nobody is asked to approve anything.
5. Approve the run when GitHub asks (the `release` environment). The package is an artifact of the run, so it can be
   downloaded and looked at first. After the approval the workflow attests it, pushes it, and makes the tag and the
   GitHub Release. Do not merge a change under `.github/workflows` to `main` while a run is going: GitHub does not let
   a workflow tag a commit whose workflow files differ from those on `main`.
6. Wait while nuget.org shows the new version as **Validating**; it can be installed once that is done, usually
   within some minutes. A version on nuget.org can never be changed or reused: a mistake means a new version.

7. Verify the release: download the `.nupkg` from the GitHub Release and run

   ```text
   gh attestation verify PDFStream.NET.<version>.nupkg -R P4Software/PDFStream.NET
   ```

   Use that file and not the copy from nuget.org, which nuget.org has signed and which is therefore a different file;
   see "Checking where a package comes from" in [SECURITY.md](SECURITY.md#checking-where-a-package-comes-from).
8. Once the version is on nuget.org, write the date into the documents: the version's heading in `CHANGELOG.md`, the
   status and the install text in `README.md`, the paragraph under the supported versions in `SECURITY.md`, and the
   "Releases so far" table in `docs/release-checklist.md`.

Starting the workflow again for a version that is already on nuget.org pushes nothing (`--skip-duplicate`) and makes no
tag or release. It does attest the package it built that time, which was then not published; that attestation is
harmless and belongs to no released file. If the push worked and only the release job failed, do not start a new run:
use **Re-run failed jobs** on the same run, which makes the tag and the release for the package that was pushed. If the
release exists already, that job says so and succeeds.

## Rules for code

- The public API never throws for bad input or printer problems: it returns a `PrintResult` with a status and
  a plain-language message that says what happened and what to do next.
- Every text a user can see comes from the resource files, in English and Spanish in the same change:
  `Resources/Strings.resx` and `Resources/Strings.es.resx`, in the library's folder for the messages and in the
  sample's folder for the sample. Never write such a text in the code. The tests fail when a text is missing in one
  language, is a copy of the other, or has other placeholders, and when `docs/troubleshooting.md` or `docs/usage.md`
  does not quote a message as it is. In Spanish, address the reader formally ("Compruebe", "Abra") and use the names
  Spanish Windows shows. `PrintResult.Details` and the exceptions for programming errors stay in English.
- Every public type and member has XML documentation (a missing one fails the build), and non-obvious code
  has a comment saying why.
- "Printed" means pages were rendered and sent. Tests check output pixels, not only the status.
- A native import never searches the current directory or `PATH`. The attribute at the top of `PdfiumNative.cs` covers
  `pdfium.dll`; an import from one of Windows' own DLLs gets
  `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]`. A test fails otherwise.
- PDFium is not thread-safe: every call into it goes through the one process-wide lock in `PdfiumLibrary`.
- A diagnostic event (`PdfStreamEventSource`) never contains a name, a path, a password, content of the PDF or the text
  of a message or an exception, and is never raised while that lock is held. Its number, name and payload do not change
  once released; [docs/usage.md](docs/usage.md#diagnostics) lists them, and tests check all of this.
- No telemetry, network calls, licence keys, watermarks or expiry dates, ever.
- Every dependency must be permissively licensed (MIT, BSD, Apache-2.0) and redistributable. Read its licence
  file before you add it, and add it to [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The complete set of licence
  texts is that file and [THIRD-PARTY-NOTICES-rust-library.html](THIRD-PARTY-NOTICES-rust-library.html), which it refers
  to: whatever ships one of them ships both. PDFsharp in the test
  project is pinned to 6.2.4 on purpose: later versions are AGPL.

## Commits and pull requests

- Commits are authored by you, under your own name and e-mail address.
- Never commit secrets: no keys, passwords, tokens, certificates or private settings files.
- Do not copy code from commercial PDF libraries or from private applications.
- By contributing you agree that your contribution is released under the project's [MIT licence](LICENSE).
