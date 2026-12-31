# Printing from Windows services, scheduled tasks and IIS

PDFStream.NET is built for programs that print with nobody at the screen: a Windows service, a scheduled task,
a web application in IIS. It never shows a dialog and never waits for a person. This page explains what such
a program needs from Windows.

**Status: not yet verified.** Running from a Windows service, from a scheduled task and from IIS are on the
[release checklist](release-checklist.md) and have not been run yet. Microsoft's documentation also states
that the `System.Drawing.Printing` classes, which PDFStream.NET prints through, are not supported in a Windows
service or an ASP.NET application. PDFStream.NET turns every failure into a result with a message instead of an
exception, but until those checklist rows are run, test printing under your real account and printer before
you rely on it. The same goes for printing in a worker process: it has been run from ordinary programs only.

**Untrusted PDFs.** PDFium runs inside your service without a sandbox, so a malformed or hostile PDF that
crashes it ends the whole service process, which .NET cannot catch. Print PDFs you do not trust
[in a worker process](#a-worker-process-in-a-service), and run the service under an account with few rights: a hostile PDF
that manages to run code of its own can do what that account can do, in a worker too (see
[SECURITY.md](../SECURITY.md#what-a-hostile-pdf-can-do)).

**Set the limits.** A service that prints what others send it should set `PrintOptions.MaxPdfBytes` and
`PrintOptions.MaxPagesPerJob`: both are off by default, and without them one job can fill the memory or empty the paper
tray. With a worker process, set its `MemoryLimitBytes` and `Timeout` too. [Limits for programs that print PDFs from
others](usage.md#limits-for-programs-that-print-pdfs-from-others) has starting values, and the section after it says
which values a service must never take from outside.

## The account must see the printer

A program prints as the account it runs under, and it can only use the printers that account can see. That
is the most common reason a service gets `PrinterNotFound` for a printer that is plainly installed.

- **Printers installed on the machine** (a local USB printer, or a network printer added with a Standard
  TCP/IP port, by an administrator) are visible to every account, services included. This is the most
  reliable set-up for a service.
- **Per-user printer connections** are not visible to a service. A connection to a shared printer
  (`\\server\printer`) added from a user's own session, through "Add a printer" or by double-clicking the
  share, belongs to that user only. A service, a scheduled task running as another account, and an IIS app pool
  do not see it, even on the same machine.
- **Machine-wide connections** to a shared printer can be added by an administrator, for example with
  `rundll32 printui.dll,PrintUIEntry /ga /n"\\server\printer"`, after which the Print Spooler service must be
  restarted; or through Group Policy (Deployed Printers, "per computer"). Every account then sees the printer.
- **Permission to print.** The account also needs the Print permission on the printer (Printer properties,
  Security tab) and, for a shared printer, on the print server's share.
- **Which identity reaches the network.** `LocalSystem` and `NetworkService` reach a print server as the
  computer account (`DOMAIN\COMPUTERNAME$`), so that account needs permission on the server's printer.
  `LocalService` reaches the network anonymously and normally cannot use a shared printer at all. A normal
  domain user account used as the service account reaches the network as itself.

Give the printer name exactly as Windows lists it for that account; network names look like
`\\server\printer`. To see what the account sees, run the test-print sample as that account (for example
with "Run as different user"), or log `PrinterSettings.InstalledPrinters` from the service itself.

## Windows services

- Run the service under an account that can see and use the printer (see above). A dedicated, normal (not
  administrator) account is the safest choice and the one the release checklist tests. Give it only the rights the
  service needs: it is also the account a hostile PDF would act as.
- Set `PrinterName` on every call: a service has no default printer of its own.
- Never print to a print-to-file printer (such as *Microsoft Print to PDF*) without `OutputFile`. Without it,
  the printer asks where to save the file, and a service has no screen to ask on, so the job cannot finish
  normally: it may be cancelled or it may wait. (This case has not been tried in a service.)
- Use full paths for `OutputFile` and for PDF files. A service's current folder is usually
  `C:\Windows\System32`, and mapped drive letters belong to user sessions, not to services.
- Log the message and the details. `PrintResult.Message` says what to fix in words the person reading the log
  understands, and `PrintResult.Details` has the technical cause (an exception or a Windows error code) when there
  is one. Write both to the log or the event log. A web application should not show `Details` on a page: it can name
  files, folders and internal parts of the program.
- To see what happens inside the jobs, collect the diagnostics; see
  [Diagnostics from a service or a web application](#diagnostics-from-a-service-or-a-web-application).

### A worker process in a service

[Printing in a worker process](usage.md#printing-in-a-worker-process) keeps the service running when a PDF crashes PDFium,
hangs or eats memory. The call has to come before the host is built:

```csharp
using PDFStream.NET;

if (PdfPrintWorker.TryRun(args, out int exitCode))
{
    return exitCode;   // Started to print one job: no host, no service.
}

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService();
builder.Services.AddHostedService<PrintService>();
builder.Build().Run();
return 0;
```

- The worker runs under the account of the service and sees the same printers.
- When the service ends, also when it crashes or is killed, Windows ends its workers with it.
- Pass the stopping token of the service to `Print`. A worker that does not stop is ended after 10 seconds. The call
  normally returns right after that, but it can take up to 25 seconds more, or 60 when Windows cannot end the process
  (see [Cancellation and the time limit](usage.md#cancellation-and-the-time-limit)). A .NET host waits 30 seconds for
  its services by default; set `HostOptions.ShutdownTimeout` higher if the service has to see the result in every case.
- Give every job a `DocumentName` of its own. Otherwise the library often cannot tell which print job belonged to a
  worker that was ended, and that of a 32-bit worker then stays in the queue. See [The print job of a worker that did
  not finish](usage.md#the-print-job-of-a-worker-that-did-not-finish).
- A 32-bit service on 64-bit Windows should use a
  [64-bit worker program](usage.md#a-worker-program-of-its-own).

**What has been run:** a program with the generic host, started from the command line, on .NET 8 and .NET 10. **Not
verified:** all of this in an installed Windows service (session 0), and under `SYSTEM`, `LocalService`, `NetworkService`
or a managed service account. The name Windows writes on a print job of such an account decides whether an unfinished job is
recognised; if it is not the expected one, the job is left alone.

## The language of the messages

`PrintResult.Message` is in English or Spanish, after the display language of the account the program runs under. For a
service account or an application pool identity that is usually the language Windows was installed in, not the language
of the people who read the message. If that is not the one you want, set it once when the program starts, before
anything prints:

```csharp
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("es");
```

It applies to every thread that has no UI culture of its own. A web application that serves people in both languages
should use ASP.NET Core's request localisation instead, and pass the user's culture on to the background worker that
prints. See [The language of the message](usage.md#the-language-of-the-message).

## Scheduled tasks

A task set to "Run whether user is logged on or not" behaves like a service: it runs as its account without a
screen, so everything above applies. A task set to "Run only when user is logged on" runs in that user's
session and sees that user's printers, including per-user connections.

## IIS

A web application prints as its application pool's identity.

- The default identity, `ApplicationPoolIdentity`, is a virtual account named `IIS AppPool\<pool name>`. It
  sees the printers installed on the machine (and machine-wide connections), not anyone's per-user
  connections. To give it permission on a printer, add `IIS AppPool\<pool name>` on the printer's Security tab.
  On the network it acts as the computer account, as described above.
- Alternatively, run the pool as a dedicated domain account that has permission on the printer.
- Printing takes seconds, not milliseconds. Do not print inside the request if you can avoid it: put the job in
  a queue and print from a background worker, so a slow or stuck printer never holds up a web request.

### A worker process under IIS

A crash of PDFium in a web application takes down everything in the same process, so a worker process is worth more here
than anywhere else. How it is set up depends on the hosting model of the application.

**In-process hosting** (the default of ASP.NET Core in IIS): the application runs inside `w3wp.exe`, which belongs to IIS.
The library does not start that program a second time, and a print with `Worker` and without `ExecutablePath` returns
`WorkerUnavailable`. Use a small program of its own:

1. Make the worker program from [the usage guide](usage.md#a-worker-program-of-its-own): one line of code.
2. Publish it into a folder `PrintWorker` below the application, with all its files.
3. Give the application pool's identity the right to read and run the files in that folder, but not to change them.
4. Name it in the options. A full path leaves no doubt about the folder:

   ```csharp
   Worker = new PrintWorkerOptions
   {
       ExecutablePath = Path.Combine(AppContext.BaseDirectory, "PrintWorker", "PrintWorker.exe"),
       MemoryLimitBytes = 1024L * 1024 * 1024,
       Timeout = TimeSpan.FromMinutes(2),
   },
   ```

If "Enable 32-Bit Applications" is True for the pool, publish the worker for `win-x64` all the same.

**Out-of-process hosting, and Kestrel without IIS:** the application is a program of its own and can start itself. Call
`PdfPrintWorker.TryRun` before `WebApplication.CreateBuilder`.

An application that impersonates its user cannot print in a worker while it does so, because the worker would print as the
application pool's identity. The call is refused.

**What has been run:** a web application on Kestrel without IIS, started as an `.exe` and with `dotnet`, on .NET 8 and .NET
10; and the refusal inside a program that is not the application's own (PowerShell). **IIS itself has not been run**, with
neither hosting model, nor has an application pool identity.

## Diagnostics from a service or a web application

The library reports what it does with each job and page as events, which are off until something listens;
[Diagnostics](usage.md#diagnostics) in the usage guide lists them.

- **The simple way is a listener in the program.** Create the `PrintDiagnostics` class from the usage guide when the
  service or the web application starts (after `TryRun`, if you use a worker process), and let it write to the log you
  already have. It needs no extra rights and no tool on the server. Level Informational gives two lines for a job, and
  more for one that failed; use Verbose while you look into something.
- **With a worker process, watch `WorkerEnded`.** It comes once for every worker, on level Informational. `outcome` shows
  the workers that crashed or were ended, `printJob` the print jobs that may still be in the queue (`NotIdentified` and
  `NotRemoved`), and `peakMemoryBytes` how close to the memory limit your documents come. The events of a job in a worker
  are raised in the service itself, so one listener there is enough.
- **`dotnet-trace` works from outside, without a change in the program**, but it has to run as the account of the service
  or the application pool, or from a prompt opened as administrator. In IIS, look for the `w3wp` process of the right
  application pool. (Collecting has been tried with an ordinary program only, not yet with a service or under IIS.)
- The events contain no printer names, document names, paths or passwords, so a log of them can be shared. A `.nettrace`
  file also holds the command line of the program, which .NET adds.

## 32-bit and 64-bit

The program must load the `pdfium.dll` built for the processor mode it runs in. The `PDFStream.NET` package brings all three
(x64, x86 and Arm64) and your build places the right one:

- **A build or publish for one runtime identifier** (for example `-r win-x64` or `-r win-x86`) puts that
  architecture's `pdfium.dll` next to your program. Make sure it matches how the program really runs: an IIS
  pool with "Enable 32-Bit Applications" set to True runs a 32-bit process and needs the x86 copy.
- **A build without a runtime identifier** puts all three under `runtimes\win-x64`, `runtimes\win-x86` and
  `runtimes\win-arm64`, and .NET loads the right one when the program starts. Copy the whole output folder,
  including `runtimes` and the `.deps.json` file, when you deploy.

- **A program that loads `PDFStream.NET.dll` itself from another folder** (a plug-in, or `Add-Type` in PowerShell) needs
  the right `pdfium.dll` next to `PDFStream.NET.dll`. A `runtimes` folder there is only used when the program resolves it,
  as .NET's `AssemblyDependencyResolver` does.

Apart from these places only the Windows system folder is searched. The file is never taken from the current directory
or from `PATH`, which for a service can be folders that others can write to. A program that kept its `pdfium.dll` in
such a folder has to put it in one of the places above. If the copy is missing or is for another processor, every print
returns `UnknownError`, and `PrintResult.Details` has the reason; see
[troubleshooting.md](troubleshooting.md#printing-failed-for-an-unexpected-reason).

## What a page costs in memory

Drawing a page takes memory that depends on the printer's resolution and the size of the sheet. The size the PDF gives
the page does not matter: a page of 200 x 200 inches takes no more than one of the paper's size. Plan with these
numbers, on top of the PDF itself, which stays in memory during the job:

| Page | A4 at 600 dpi | A4 at 1200 dpi |
| --- | --- | --- |
| Text and lines | about 15 MB | about 15 MB |
| Transparency groups and soft masks | about 140 MB | about 560 MB |
| An image mask, or a blend mode other than Normal and Multiply | about 280 MB | about 1.1 GB |
| The same, at `ActualSize` and up to one and a half times as large as the printable area | up to 420 MB | up to 1.7 GB |
| Any page larger than that at `ActualSize` | about 50 to 75 MB | about 50 to 75 MB |

The numbers for 600 dpi were measured with *Microsoft Print to PDF* in 64-bit and 32-bit processes, except the 420 MB,
which is calculated: PDFium takes up to 8 bytes for every printer pixel the page covers. The numbers for 1200 dpi are
calculated as well. US Letter paper takes about the same, and A3 twice as much. A large photograph adds its own decoded size, and
transparency groups inside each other add memory for every level.

PDFium draws one page at a time in one process, so two jobs in the same process should not need the largest of these
amounts at the same moment (this follows from the lock and was not measured). Each job does hold its own PDF, and one strip
of up to 16 MB while it sends a page as pictures. A memory limit on the process, such as the private memory limit of an IIS
application pool, has to leave room for them.

**With worker processes, the amounts add up.** Every worker has its own engine, so several can draw a large page at the same
moment. Plan with the amount in the table, the PDF and the memory of a .NET process for each job that runs at the same time,
and the PDF once more in your own program. `PrintWorkerOptions.MemoryLimitBytes` is the most one worker can take; see
[How much memory a worker needs](usage.md#how-much-memory-a-worker-needs).

**When memory is short, such pages print as pictures.** PDFium draws a page with an image mask or such a blend mode in
bitmaps of the page's size, and when there is no room for them the sheet would stay blank without an error. So
before PDFStream.NET sends a page that has an image or such a blend mode as drawing commands, it checks that the memory
can be had. If not, the page goes as pictures of about 300 dpi, which need little memory: it is all there, but small text
is less sharp on a printer of 600 dpi or more. Pages with only text and lines are not affected.

The check asks for twice what the table says, because Windows needs room for the picture as well: about 560 MB for A4 at
600 dpi and 2.2 GB at 1200 dpi, for a moment and without filling it. A 32-bit process has about 2 GB of addresses in
all, so on a 1200 dpi printer it always prints these pages as pictures. Run the program as a 64-bit process, or print in
a [64-bit worker](usage.md#a-worker-program-of-its-own), to avoid that. A memory limit on a worker has the same effect:
below the amount the check asks for, these pages go as pictures.

One case is left in which the sheet can be blank although the result is `Ok`: another thread of the program takes the
memory between the check and PDFium's own allocation.

## Several jobs at once

A service or web application often prints from several threads. That is safe. PDFium, the engine that reads
and draws PDFs, is not thread-safe, so PDFStream.NET makes every call into it under one lock for each
process. The lock is held for one engine call at a time (opening a PDF, drawing one page, closing it), not for
a whole job, so jobs that run at the same time interleave at page level: each is still its own print job with
its pages in order, but each takes longer than it would alone. If timing matters, print from one queue.

**Jobs in worker processes really run side by side.** Each worker has its own engine and its own lock, so a slow page or a
hung driver holds up its own job only. Keep three things in mind:

- Their memory adds up; see [What a page costs in memory](#what-a-page-costs-in-memory). The library sets no limit on the
  number of workers, so print from a queue that lets only a few jobs run at a time.
- Give every job a `DocumentName` of its own. Jobs with the same name that start within the same half second cannot be
  told apart in the print queue. If such a worker is ended, the library leaves its print job alone: Windows clears that
  of a 64-bit worker itself, but that of a 32-bit one stays.
- `Ok` means that the pages were handed to Windows. In the tests with several jobs at a time, *Microsoft Print to PDF*
  did not write 5 of about 1,750 files although the results were `Ok`. All five came from workers, and from the first
  jobs after a pause of a minute or more, when Windows starts a part of the driver again. None of the 368 jobs without a
  worker lost a file, 80 of them after such a pause. The same happened on freshly started test machines at GitHub: when the
  first two to four jobs were sent within a second, one or two of them were lost on 5 of 6 machines, and no later job was.
  Every lost job there came from a worker too, but nearly all of those first jobs did. So this does not show that workers
  are the reason, and the cause is not known. The Windows print log names a lost job, in event 372 (Admin) and event 824
  (Operational), with the error 0x88985006. Check that the file is there if it matters; see [It says printed but nothing came
  out](troubleshooting.md#it-says-printed-but-nothing-came-out).

## "Printing not allowed" PDFs

Owner permissions inside a PDF, such as "printing not allowed", are ignored: such a PDF prints like any other.
That is what server automation expects (a service printing a supplier's packing slip cannot ask anyone to lift
a restriction). Only an open password stops PDFStream.NET from
reading a PDF, and you supply that in `PrintOptions.Password`.
