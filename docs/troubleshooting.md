# Troubleshooting

Find the message you got below; each section says what it means and what to check. The messages are the
exact texts PDFStream.NET returns in `PrintResult.Message` (text in angle brackets is filled in for the actual
job). Problems that come with no error at all are at the end, starting with
[It says printed but nothing came out](#it-says-printed-but-nothing-came-out).

Messages come in English and in Spanish, and each section quotes both. If you got the Spanish one, search this page
for its first words. Which language a program shows is explained in
[usage.md](usage.md#the-language-of-the-message).

When a failure has a technical cause, such as an exception or a Windows error code, it is in `PrintResult.Details`
and not in the message. Look there next, and keep that text for a bug report (it can name files and folders, so
read it before you share it).

When you need to see what happened inside a job, turn the diagnostics on: the library then reports every job, page and
failed Windows call to a listener in your program or to a tool. [usage.md](usage.md#diagnostics) says how, and the
sections below say which event to look for.

## Problems with the PDF

### "The PDF file could not be found or read."

> The PDF file could not be found or read. Check that the file path is correct and that this account is allowed to open the file.
>
> In Spanish: No se pudo encontrar o leer el archivo PDF. Compruebe que la ruta del archivo es correcta y que esta cuenta tiene permiso para abrir el archivo.

Status `FileNotFound`. The path is blank, wrong, points at a folder, or the account running the program may
not read the file, or another program holds it locked. In a Windows service, remember that a relative path is
taken from the service's current folder (usually `C:\Windows\System32`), and that mapped drive letters
such as `Z:` belong to a user session: use a full local path or a UNC path (`\\server\share\file.pdf`)
that the service account can read. When reading the file failed, `Details` says which of these it was.

### "The file is not a valid PDF, or it is damaged and cannot be opened."

> The file is not a valid PDF, or it is damaged and cannot be opened. Check that the file is a complete PDF and try opening it in a PDF viewer.
>
> In Spanish: El archivo no es un PDF válido, o está dañado y no se puede abrir. Compruebe que el archivo es un PDF completo e intente abrirlo en un visor de PDF.

Status `InvalidPdf`. The bytes are not a PDF (an HTML error page saved as .pdf is a common case), the file
is cut short, the stream or byte array was empty, or the PDF has no pages. If you pass a stream, check that it
is positioned at the start of the PDF: it is read from its current position. If reading the stream itself failed,
the reason is in `Details`.

### "The PDF is protected with a password and none was given."

> The PDF is protected with a password and none was given. Enter the password in the print options and try again.
>
> In Spanish: El PDF está protegido con contraseña y no se indicó ninguna. Escriba la contraseña en las opciones de impresión e inténtelo de nuevo.

Status `PasswordRequired`. Set `PrintOptions.Password` to the PDF's open password.

### "The password given for the PDF is not correct."

> The password given for the PDF is not correct. Check the password and try again.
>
> In Spanish: La contraseña indicada para el PDF no es correcta. Compruebe la contraseña e inténtelo de nuevo.

Status `PasswordInvalid`. The PDF needs an open password and the one given is wrong. (A PDF protected only by
an owner password prints whatever password you pass, so this message always means the open password.)

## Problems with the page range

### "The page range is not valid."

> The page range is not valid. Use page numbers starting at 1, separated by commas, and write ranges from the lower to the higher number, for example 1-5, 8, 10-12.
>
> In Spanish: El intervalo de páginas no es válido. Use números de página a partir de 1, separados por comas, y escriba los intervalos del número menor al mayor, por ejemplo 1-5, 8, 10-12.

Status `InvalidPageRange`. The text of `Pages` is not a page range: letters, 0, a minus sign, an empty piece
between commas, or a range written backwards such as `5-2`.

### "The page range includes a page that is not in the PDF."

> The page range includes a page that is not in the PDF. Check the number of pages in the document and choose pages within it.
>
> In Spanish: El intervalo de páginas incluye una página que no está en el PDF. Compruebe cuántas páginas tiene el documento y elija páginas que existan en él.

Status `PageNotFound`. The range is well written but names a page after the last one.

## Problems with the options

### "The print options are not valid, ..."

> The print options are not valid, for example the printer name is empty or the number of copies is less than 1. Check the print options and try again.
>
> In Spanish: Las opciones de impresión no son válidas; por ejemplo, el nombre de la impresora está vacío o el número de copias es menor que 1. Compruebe las opciones de impresión e inténtelo de nuevo.

Status `InvalidOptions`. One of: the options object is `null`, `PrinterName` is empty, `Copies` is below 1
or above 32767, `Duplex` / `Scale` holds a number that is not one of their named values, or `MaxPdfBytes` or
`MaxPagesPerJob` is negative.

### "The paper source "&lt;name&gt;" is not available ..."

> The paper source "&lt;name&gt;" is not available on this printer. The available paper sources are: &lt;list&gt;. Use one of these names exactly, or leave the paper source empty to use the printer's default tray.
>
> In Spanish: El origen del papel "&lt;nombre&gt;" no está disponible en esta impresora. Los orígenes del papel disponibles son: &lt;lista&gt;. Use uno de estos nombres exactamente como aparece, o deje vacío el origen del papel para usar la bandeja predeterminada de la impresora.

> The paper source "&lt;name&gt;" is not available because this printer does not report any selectable paper sources. Leave the paper source empty to use the printer's default tray.
>
> In Spanish: El origen del papel "&lt;nombre&gt;" no está disponible porque esta impresora no indica ningún origen del papel que se pueda elegir. Deje vacío el origen del papel para usar la bandeja predeterminada de la impresora.

Status `InvalidOptions`. Copy one of the listed names into `PaperSource` (letter case does not matter), or
leave it out. Tray names come from the printer driver, so they can differ between two models, or between two
drivers for the same model.

### "The output file "&lt;path&gt;" cannot be used."

> The output file "&lt;path&gt;" cannot be used. Check that the path is a file name (not a folder) and that the folder it is in already exists.
>
> In Spanish: No se puede usar el archivo de salida "&lt;ruta&gt;". Compruebe que la ruta es un nombre de archivo (no una carpeta) y que la carpeta en la que está ya existe.

Status `InvalidOptions`. `OutputFile` is blank, names a folder, contains characters Windows does not allow
in a file name, or its folder does not exist. PDFStream.NET never creates folders: create it first.

### "The settings of the separate print process are not valid, ..."

> The settings of the separate print process are not valid, so nothing was printed. The time limit must be 0 (no limit) or more, the memory limit 0 (no limit) or at least &lt;size&gt;, and the path of the worker program must not be empty. Correct these settings and print again.

> In Spanish: La configuración del proceso de impresión independiente no es válida, por lo que no se imprimió nada. El límite de tiempo debe ser 0 (sin límite) o mayor, el límite de memoria debe ser 0 (sin límite) o al menos &lt;tamaño&gt;, y la ruta del programa auxiliar de impresión no puede estar vacía. Corrija esta configuración y vuelva a imprimir.

Status `InvalidOptions`. A value in `PrintOptions.Worker` cannot be used: a negative `Timeout`, a `MemoryLimitBytes` that is
negative or below the size in the message (128 MB), or an `ExecutablePath` that is an empty text. What the values mean is
in [usage.md](usage.md#the-settings-of-the-worker).

## A limit was exceeded

Nothing was sent to the printer in any of these cases, and `Details` has the numbers in bytes or
pages. The first two limits are set by the program that prints, not by PDFStream.NET; see
[usage.md](usage.md#limits-for-programs-that-print-pdfs-from-others).

### "The PDF is larger than &lt;size&gt;, the largest size this program accepts, ..."

> The PDF is larger than &lt;size&gt;, the largest size this program accepts, so it was not printed. Make the PDF smaller or split it into smaller parts, or ask the person who looks after this program to raise the limit, then print again.
>
> In Spanish: El PDF ocupa más de &lt;tamaño&gt;, el tamaño máximo que admite este programa, por lo que no se imprimió. Reduzca el tamaño del PDF o divídalo en partes más pequeñas, o pida a la persona que se encarga de este programa que aumente el límite, y vuelva a imprimir.

Status `LimitExceeded`. The PDF has more bytes than `PrintOptions.MaxPdfBytes`. The size in the message is the limit, in
MB, KB or bytes, rounded down (1 MB is 1024 x 1024 bytes). Scanned pages and photos are what usually makes a PDF
large: scan at a lower resolution, or save the PDF with a "reduce file size" option. If such documents are normal for
you, raise the limit in the program.

### "This job has &lt;number&gt; pages, counting every copy, ..."

> This job has &lt;number&gt; pages, counting every copy, and this program allows at most &lt;limit&gt; in one job, so nothing was printed. Print fewer pages or fewer copies, or ask the person who looks after this program to raise the limit, then print again.
>
> In Spanish: Este trabajo tiene &lt;número&gt; páginas, contando todas las copias, y este programa permite como máximo &lt;límite&gt; por trabajo, por lo que no se imprimió nada. Imprima menos páginas o menos copias, o pida a la persona que se encarga de este programa que aumente el límite, y vuelva a imprimir.

Status `LimitExceeded`. The pages asked for, times the copies, are more than `PrintOptions.MaxPagesPerJob`. A page named
twice in `Pages` counts twice, and an empty `Pages` means every page. Check the number of copies first: a mistyped one
is a common reason. `Details` shows how the number was reached, for example `3 pages x 40 copies = 120 pages`.

### "The PDF is too large to be opened, ..."

> The PDF is too large to be opened, so it was not printed: only a PDF smaller than 2 GB can be printed. Make the PDF smaller or split it into smaller parts, then print again.
>
> In Spanish: El PDF es demasiado grande para abrirlo, por lo que no se imprimió: solo se puede imprimir un PDF de menos de 2 GB. Reduzca el tamaño del PDF o divídalo en partes más pequeñas, y vuelva a imprimir.

Status `LimitExceeded`. PDFStream.NET holds the PDF in one .NET array, which can have at most 2,147,483,591 bytes, just
under 2 GB. No setting changes that. A program can run out of memory with a smaller PDF, above all a 32-bit one; that is
reported as `UnknownError`, with an `OutOfMemoryException` in `Details`, and a 64-bit build usually solves it.

### "The document was not printed because it is larger, or has more pages, than is allowed."

> The document was not printed because it is larger, or has more pages, than is allowed. Choose a smaller document, fewer pages or fewer copies, or ask the person who looks after this program to raise the limit.
>
> In Spanish: El documento no se imprimió porque es más grande, o tiene más páginas, de lo permitido. Elija un documento más pequeño, menos páginas o menos copias, o pida a la persona que se encarga de este programa que aumente el límite.

Status `LimitExceeded`. The general text of the status. At present one of the three messages above is always used
instead.

## Problems with the printer

### "No printer with that name is installed on this computer."

> No printer with that name is installed on this computer. Check the printer name exactly as Windows lists it, and that the printer is visible to the account running this program.
>
> In Spanish: No hay ninguna impresora con ese nombre instalada en este equipo. Compruebe que el nombre de la impresora está escrito exactamente como aparece en Windows y que la impresora es visible para la cuenta que ejecuta este programa.

Status `PrinterNotFound`. Check the spelling against Settings, Printers & scanners (or run the test-print
sample, which lists the installed printers). If the name is right and the program runs as a Windows service,
a scheduled task or an IIS app pool, the printer is probably a per-user connection that only your own account
can see. See [services-and-iis.md](services-and-iis.md#the-account-must-see-the-printer).

### "The printer could not be opened, or it does not accept the requested settings."

> The printer could not be opened, or it does not accept the requested settings. Check that the printer is switched on and connected and that the Windows Print Spooler service is running, then try again or choose different print settings.
>
> In Spanish: No se pudo abrir la impresora, o la impresora no acepta la configuración solicitada. Compruebe que la impresora está encendida y conectada y que el servicio "Cola de impresión" (Spooler) de Windows se está ejecutando; después, inténtelo de nuevo o elija otra configuración de impresión.

Status `PrinterUnavailable`. The general printer message. It covers:

- `Duplex` set to `LongEdge` or `ShortEdge` on a printer whose driver cannot print on both sides (PDFStream.NET
  refuses rather than printing one-sided). Use `DuplexMode.PrinterDefault` or `None`, or another printer.
- Windows lists the printer but cannot open it, or rejects its settings.
- The print system failed while the job was running (for example the driver failed to start or end the job).
- The printer reports no printable area at all.
- The list of printers could not be read for a reason other than a stopped Print Spooler (a stopped spooler
  that Windows reports as such gets its own message, below).

When Windows or the print system reported an error, it is in `Details`. `Details` is `null` when the driver simply
cannot do what was asked, or when Windows did not say why the printer cannot be used.

With the [diagnostics](usage.md#diagnostics) on, look for `JobFailed`: its `errorCode` and `failureType` tell the same
without any names, so they are safe to share, and `pagesAsCommands` and `pagesAsPictures` in the `JobStop` after it say
how many pages had been drawn when it happened.

### "The printer "&lt;printer name&gt;" is paused in Windows, ..."

> The printer "&lt;printer name&gt;" is paused in Windows, so the document was not sent. Open the printer's queue (Settings, Printers & scanners), choose Resume, then print again.
>
> In Spanish: La impresora "&lt;nombre de la impresora&gt;" está en pausa en Windows, por lo que el documento no se envió. Abra la cola de la impresora (Configuración, Impresoras y escáneres), desactive "Pausar impresión" en el menú Impresora o elija Reanudar, y vuelva a imprimir.

Status `PrinterUnavailable`. A paused queue would accept the job and hold it, so PDFStream.NET refuses instead of
reporting a print that never comes out. Resume the queue.

### "The printer "&lt;printer name&gt;" is set to "Use printer offline" in Windows, ..."

> The printer "&lt;printer name&gt;" is set to "Use printer offline" in Windows, so the document was not sent. Open the printer's queue, clear "Use printer offline" in the Printer menu, then print again.
>
> In Spanish: La impresora "&lt;nombre de la impresora&gt;" tiene activada la opción "Usar impresora sin conexión" en Windows, por lo que el documento no se envió. Abra la cola de la impresora, desactive "Usar impresora sin conexión" en el menú Impresora y vuelva a imprimir.

Status `PrinterUnavailable`. Someone chose "Use printer offline" for this queue. Clear it.

### "The printer "&lt;printer name&gt;" is not available at the moment, ..."

> The printer "&lt;printer name&gt;" is not available at the moment, so the document was not sent. Check that the printer is switched on and connected, then print again.
>
> In Spanish: La impresora "&lt;nombre de la impresora&gt;" no está disponible en este momento, por lo que el documento no se envió. Compruebe que la impresora está encendida y conectada y vuelva a imprimir.

Status `PrinterUnavailable`. Windows itself marks the printer as not available.

### "The printer "&lt;printer name&gt;" is being removed from Windows ..."

> The printer "&lt;printer name&gt;" is being removed from Windows and no longer accepts documents, so the document was not sent. Choose another printer, or add this printer again, then print again.
>
> In Spanish: La impresora "&lt;nombre de la impresora&gt;" se está quitando de Windows y ya no acepta documentos, por lo que el documento no se envió. Elija otra impresora, o agregue de nuevo esta impresora, y vuelva a imprimir.

Status `PrinterUnavailable`. The printer is being deleted (often it waits for its last job to finish).

### "Windows could not open the printer "&lt;printer name&gt;", ..."

> Windows could not open the printer "&lt;printer name&gt;", so the document was not sent. Check that the Windows Print Spooler service is running and that the account running this program is allowed to use this printer, then print again.
>
> In Spanish: Windows no pudo abrir la impresora "&lt;nombre de la impresora&gt;", por lo que el documento no se envió. Compruebe que el servicio "Cola de impresión" (Spooler) de Windows se está ejecutando y que la cuenta que ejecuta este programa tiene permiso para usar esta impresora, y vuelva a imprimir.

Status `PrinterUnavailable`. The printer is in the list but its queue cannot be opened, usually because the
account has no permission to print to it (check the printer's Security tab, and on a print server the share's
permissions), or the print server cannot be reached. `Details` has the error code Windows gave, for example 5 when
access is denied. With the [diagnostics](usage.md#diagnostics) on, `WindowsCallFailed` has it too, with `call`
`OpenPrinter`.

### "The Windows Print Spooler service is not running, ..."

> The Windows Print Spooler service is not running, so no printer can be used and the document was not sent. Start the Print Spooler service (in Services, or ask the person who looks after this computer), then print again.
>
> In Spanish: El servicio "Cola de impresión" (Spooler) de Windows no se está ejecutando, por lo que no se puede usar ninguna impresora y el documento no se envió. Inicie ese servicio (en Servicios, o pídaselo a la persona que se encarga de este equipo) y vuelva a imprimir.

Status `PrinterUnavailable`. Start the Print Spooler service (`services.msc`, "Print Spooler", Start; set it
to start automatically).

What PDFStream.NET detects: Windows answers "The RPC server is unavailable" (error 1722) while the spooler service is
stopped, and PDFStream.NET gives this message when it gets that answer while reading the list of printers, while
opening the printer's queue, or when the printer you named is not in the list and the local spooler, asked
directly, gives that answer. What it does not do: it does not ask the Windows service manager about the
service, so a spooler that fails in some other way (still starting, crashing, refusing this account) gets the
general printer message above, which also says to check the spooler.

Not verified yet: this mapping is tested only with simulated answers. A machine with the spooler really stopped
is on the [release checklist](release-checklist.md) and has not been tried.

## The job stopped

### "Printing was cancelled before it finished, ..."

> Printing was cancelled before it finished, so some pages may not have been printed. Start the job again if the document is still needed.
>
> In Spanish: La impresión se canceló antes de terminar, por lo que es posible que algunas páginas no se hayan impreso. Inicie de nuevo el trabajo si el documento todavía es necesario.

Status `Cancelled`. Your cancellation token fired, or the print system cancelled the job by itself. Check
`PagesPrinted`: when your token stopped the job between pages it is the exact number of pages that print;
when it is 0, nothing was sent. A print-to-file printer used without `OutputFile` asks where to save, and
closing that dialog without saving cancels the job. Where there is no screen to show the dialog on (a service,
for example), the job cannot finish normally: it may be cancelled or it may wait. Always set `OutputFile` for
such printers.

### "Page &lt;n&gt; of the PDF could not be drawn, ..."

> Page &lt;n&gt; of the PDF could not be drawn, so printing was stopped and the unfinished job may have been withdrawn from the print queue. Check the print queue for a job left over from this document and delete it, then open the PDF in a PDF viewer to check that the page is not damaged and print the document again.
>
> In Spanish: No se pudo dibujar la página &lt;n&gt; del PDF, por lo que la impresión se detuvo y es posible que el trabajo sin terminar se haya retirado de la cola de impresión. Compruebe si en la cola de impresión queda un trabajo de este documento y elimínelo; después, abra el PDF en un visor de PDF para comprobar que la página no está dañada e imprima el documento de nuevo.

Status `UnknownError`, `PagesPrinted` 0. The PDF engine failed on that page. Check the queue for a leftover
job, open the PDF in a viewer, and keep the text of `Details` for a bug report.

### "Page &lt;n&gt; could not be printed: it had to be sent to the printer as a picture, ..."

> Page &lt;n&gt; could not be printed: it had to be sent to the printer as a picture, and there was not enough memory to make one. Printing was stopped and the unfinished job may have been withdrawn from the print queue, so check the print queue for a job left over from this document and delete it. Then restart this program, or split the document into smaller parts, and print again.
>
> In Spanish: No se pudo imprimir la página &lt;n&gt;: había que enviarla a la impresora como imagen, y no había memoria suficiente para crearla. La impresión se detuvo y es posible que el trabajo sin terminar se haya retirado de la cola de impresión, así que compruebe si en ella queda un trabajo de este documento y elimínelo. Después reinicie este programa, o divida el documento en partes más pequeñas, e imprima de nuevo.

Status `UnknownError`, `PagesPrinted` 0. A page is sent as pictures when the driver refuses it as drawing commands,
when it is far larger than the sheet at `ActualSize`, or when it has images or certain blend modes and the memory to
draw those as commands is not there. They are made one at a time and take at most 16 MB each,
whatever the size of the page, so this message means that the program had almost no memory left: look for what else
fills it (other jobs at the same time, very large PDFs, a memory limit on the process). It happens most in 32-bit
programs; a 64-bit build of your program usually solves it. See
[What a page costs in memory](services-and-iis.md#what-a-page-costs-in-memory).

### "Page &lt;n&gt; was not printed: it shares its content with another page of the PDF, ..."

> Page &lt;n&gt; was not printed: it shares its content with another page of the PDF, so form field values could have been printed wrongly on it: those of the other page, or its own more than once. Printing was stopped and the unfinished job may have been withdrawn from the print queue, so check the print queue for a job left over from this document and delete it. Then print the pages one at a time, each as a print job of its own, or use a PDF program to flatten the form fields (make them part of the pages) and print the PDF it saves.
>
> In Spanish: No se imprimió la página &lt;n&gt;: comparte su contenido con otra página del PDF, por lo que los valores de los campos de formulario podrían haberse impreso mal en ella: los de la otra página, o los suyos más de una vez. La impresión se detuvo y es posible que el trabajo sin terminar se haya retirado de la cola de impresión, así que compruebe si en ella queda un trabajo de este documento y elimínelo. Después, imprima las páginas de una en una, cada una como un trabajo de impresión independiente, o use un programa de PDF para acoplar los campos de formulario (convertirlos en parte de las páginas) e imprima el PDF que guarde.

Status `UnknownError`, `PagesPrinted` 0. Several pages of this PDF name one and the same `/Contents` array, and at
least one of them has form fields. Drawing the fields of one page changes that array for all of them, so page
&lt;n&gt; could have shown another page's values, or its own values drawn more than once. Normally PDFStream.NET avoids
this with a private copy of each page, and the PDF just prints. It stops when it cannot make one for page &lt;n&gt;: the
64 MB copy budget is used up (a large PDF, or many such pages), or copying the page failed. It also stops when another
page could not be printed from a copy at all (for example because the PDF switches layers off on it). See
[usage.md](usage.md#form-fields). The page named in the message is the first one affected; there can be more, and it
can be a page without fields. Two ways out:

- Print every page with a call of its own (`Pages = "1"`, then `Pages = "2"`, and so on). Each call opens the PDF
  afresh and draws the fields of that one page only, so nothing can carry over. A range of several pages can stop
  again.
- Flatten the PDF first, so that the fields are part of the pages: use the "flatten" option of the tool that filled
  it, or print the filled form to a plain PDF with "Microsoft Print to PDF" from a viewer. Print that file.

### "Printing failed for an unexpected reason."

> Printing failed for an unexpected reason. Try again, and if it keeps happening contact the person who looks after this program.
>
> In Spanish: La impresión falló por un motivo inesperado. Inténtelo de nuevo y, si sigue ocurriendo, póngase en contacto con la persona que se encarga de este programa.

Status `UnknownError`. Something none of the other statuses describes. `PrintResult.Details` has the technical reason.
If the program prints in a worker process with a memory limit, look first at [A worker process reaches its memory
limit](#a-worker-process-reaches-its-memory-limit). The most likely one in a new installation is that `pdfium.dll` is
missing for the processor the program runs on. The details then contain `DllNotFoundException`, in most programs with
the text "Unable to load DLL 'pdfium' or one of its dependencies: The specified module could not be found.
(0x8007007E)", and in one published as a single file with "Dll was not found." `BadImageFormatException` in the details
means that the `pdfium.dll` that was found is for another processor.

The file is looked for in the folders of your program: where its `.deps.json` file says (`runtimes\win-x64\native`, for
example), next to `PDFStream.NET.dll` and next to the `.exe`. The Windows system folder comes last, but do not put a
copy there: every program on the computer would share it. The current directory and the folders of `PATH` are not
searched, so a copy there does not help. See [services-and-iis.md](services-and-iis.md#32-bit-and-64-bit) for how the
right copy gets into your program's folder.

## Printing in a worker process

These messages appear only when the program sets `PrintOptions.Worker`; see
[Printing in a worker process](usage.md#printing-in-a-worker-process) for how it works and how a program is prepared for it.
`Details` says what exactly happened. With the [diagnostics](usage.md#diagnostics) on, the event `WorkerEnded` has the exit
code, the time the start took, the most memory the worker had, how it ended and what became of its print job.

### "The separate process that prints the document could not be started or did not answer, ..."

> The separate process that prints the document could not be started or did not answer, so nothing was printed. Try again, and if it keeps happening contact the person who looks after this program.

> In Spanish: El proceso independiente que imprime el documento no se pudo iniciar o no respondió, por lo que no se imprimió nada. Inténtelo de nuevo y, si sigue ocurriendo, póngase en contacto con la persona que se encarga de este programa.

Status `WorkerUnavailable`. Nothing was printed, so you can print again without getting a second copy. `Details` has one of
these reasons:

- **"was not ready for the job after 30 seconds and was ended"**: the program that was started does not call
  `PdfPrintWorker.TryRun`, or does a lot of other work first. Make it the first call in `Main`, before a host is built. A
  worker program named in `ExecutablePath` that never calls it ends up here as well. If it is right, the computer was so
  busy that 30 seconds were not enough.
- **"ended with exit code ... before it was ready for the job"**: the program that was started ended at once. Start the
  same `.exe` by hand in a command prompt, without arguments: if it cannot start, for example because its .NET is not
  installed or files are missing from its folder, it says so there. For the number, see
  [The exit code of a worker process](#the-exit-code-of-a-worker-process).
- **"CreateProcess failed with Win32 error ..."**: Windows did not start the program. 5 (access is denied) means that the
  account may not run the file, or that a security program or policy forbids it.
- **Another Windows function with an error code**: the process could not be put under its limits, so it was not allowed to
  run.
- **"closed the channel before it was ready for the job"**: the program that was started goes on running but gave up the
  connection. Look at what it does before and after `PdfPrintWorker.TryRun`.
- **"The texts of the print options need ... bytes, more than a worker takes"**: a text in the options, such as the document
  name, is far too long.
- **"sent something that is not allowed"**: something else answered in place of the worker. Report it if it happens again.

### "This program is not prepared to print in a separate process, ..."

> This program is not prepared to print in a separate process, so nothing was printed. Contact the person who looks after this program: it must call PdfPrintWorker.TryRun as the first thing when it starts or, when it runs inside another program such as IIS, name a worker program in PrintWorkerOptions.ExecutablePath.

> In Spanish: Este programa no está preparado para imprimir en un proceso independiente, por lo que no se imprimió nada. Póngase en contacto con la persona que se encarga de este programa: debe llamar a PdfPrintWorker.TryRun antes que nada al iniciarse o, si se ejecuta dentro de otro programa como IIS, indicar un programa auxiliar de impresión en PrintWorkerOptions.ExecutablePath.

Status `WorkerUnavailable`. One of:

- The program never calls `PdfPrintWorker.TryRun`, or calls it after the first print. See
  [Preparing your program](usage.md#preparing-your-program).
- It calls it with other arguments than the ones it was started with. Pass `args` as `Main` got them; a `Main` without
  parameters passes `Environment.GetCommandLineArgs().Skip(1).ToArray()`. Without the `Skip(1)`, the program's own path is
  taken for an argument.
- `ExecutablePath` names the program itself, which has not called `TryRun`.
- The code runs inside a program that is not its own, such as PowerShell or IIS, so there is nothing to start again. Use
  [a worker program of its own](usage.md#a-worker-program-of-its-own).

`Details` says which of them it is.

### "The worker program that prints the document was not found, ..."

> The worker program that prints the document was not found, so nothing was printed. Contact the person who looks after this program: PrintWorkerOptions.ExecutablePath must be the path of an .exe file that exists and that this account is allowed to run.

> In Spanish: No se encontró el programa auxiliar que imprime el documento, por lo que no se imprimió nada. Póngase en contacto con la persona que se encarga de este programa: PrintWorkerOptions.ExecutablePath debe ser la ruta de un archivo .exe que exista y que esta cuenta tenga permiso para ejecutar.

Status `WorkerUnavailable`. `Details` has the full path that was looked for. Check that the file was deployed, that its name
ends in `.exe` (a `.dll` or a `.cmd` file is not accepted), and that the account of the program can see it. A relative path
is taken from the folder of the program, not from the current folder.

### "Nothing was printed, because this program was acting as another user ..."

> Nothing was printed, because this program was acting as another user and a separate print process would print under a different account. Contact the person who looks after this program: it must start the print without impersonating a user, or print without a separate process.

> In Spanish: No se imprimió nada, porque este programa estaba actuando como otro usuario y un proceso de impresión independiente imprimiría con una cuenta distinta. Póngase en contacto con la persona que se encarga de este programa: debe iniciar la impresión sin suplantar a un usuario, o imprimir sin un proceso independiente.

Status `WorkerUnavailable`. Windows starts a new process with the account of the program, not with the one its thread
impersonates, so the document would have been printed as somebody else.

### "The worker program that prints the document does not fit this program, ..."

> The worker program that prints the document does not fit this program, so nothing was printed. Contact the person who looks after this program: both must be built with the same version of PDFStream.NET.

> In Spanish: El programa auxiliar que imprime el documento no es compatible con este programa, por lo que no se imprimió nada. Póngase en contacto con la persona que se encarga de este programa: ambos deben estar compilados con la misma versión de PDFStream.NET.

Status `WorkerUnavailable`. It happens when only one of the two programs was updated. Build both with the same version of the
package and deploy both. `Details` has both versions of the protocol between the two programs.

### "The separate process that was printing the document stopped unexpectedly, ..."

> The separate process that was printing the document stopped unexpectedly, which can happen with a damaged PDF. Pages may already have reached the printer, so check the print queue and the printer before you print again. Open the document in a PDF viewer to check that it is not damaged, and contact the person who looks after this program if it happens again.

> In Spanish: El proceso independiente que imprimía el documento se detuvo de forma inesperada, lo que puede ocurrir con un PDF dañado. Es posible que algunas páginas ya hayan llegado a la impresora, así que compruebe la cola de impresión y la impresora antes de volver a imprimir. Abra el documento en un visor de PDF para comprobar que no está dañado, y póngase en contacto con la persona que se encarga de este programa si vuelve a ocurrir.

Status `WorkerFailed`. The process got the document and ended, or answered wrongly, before it reported a result. The program
that asked for the print was not affected. `PagesPrinted` is 0 because the number is not known, not because nothing came
out.

1. Look at the printer and its queue before you print again. `Details` says at its end what became of the print job; see
   [A job stays in the print queue as "Deleting" or "Spooling"](#a-job-stays-in-the-print-queue-as-deleting-or-spooling).
2. Look at the exit code in `Details`; the next section says what the usual ones mean.
3. If a memory limit is set, see [A worker process reaches its memory limit](#a-worker-process-reaches-its-memory-limit).
4. If the same PDF does it every time, the PDF makes the engine or the printer driver crash. Try another printer to see
   which one it is, and [report it](../SECURITY.md#reporting-a-vulnerability) privately if you can share the PDF. Do not let
   a service try such a PDF again and again.

### The exit code of a worker process

`Details` writes it in both forms, for example `exit code 3221225477 (0xC0000005)`. In the event `WorkerEnded` it is the
decimal number.

| Exit code | Meaning |
|---|---|
| 0 | The worker delivered its result. In `Details` of a failure it means something else: the program that was started ended normally without doing the job, so it does not call `PdfPrintWorker.TryRun`, or did not wait for it. |
| 1 | The program that prints ended the worker: at the time limit, after a cancellation, or because it sent something that is not allowed. Many programs also use 1 for a failure of their own. |
| 80 | The worker program was started with the marker of a worker but without the rest. Somebody started it by hand, or a program in between changed the arguments. |
| 81 | The worker could not receive the job or send its result. The program that prints was gone, or the connection broke. |
| 3221225477 (0xC0000005) | A crash: the PDF engine or the printer driver used memory that is not its own. It can also happen at the memory limit. |
| 2148734214 (0x80131506) | .NET itself failed. In the tests it happened at the memory limit. |
| Another number from 3221225472 (0xC0000000) on | Windows ended the process because of an error; the number is a Windows status code. |
| Any other number | A number of the worker program's own: it went on past `TryRun`, or something else in it ended it. |

### "Printing took longer than this program allows, ..."

> Printing took longer than this program allows, so it was stopped. Pages may already have reached the printer, so check the print queue and the printer before you print again. Choose fewer pages at a time if the document is large, or ask the person who looks after this program to raise the time limit.

> In Spanish: La impresión tardó más de lo que permite este programa, por lo que se detuvo. Es posible que algunas páginas ya hayan llegado a la impresora, así que compruebe la cola de impresión y la impresora antes de volver a imprimir. Elija menos páginas cada vez si el documento es grande, o pida a la persona que se encarga de este programa que aumente el límite de tiempo.

Status `TimedOut`. The job was not finished within `PrintWorkerOptions.Timeout`, and the process was ended. The time counts
from the moment the job is sent to the worker; reading the PDF and starting the worker come before it. Look at the printer
and its queue before you print again, as with the message above.

- **It happens with large documents only**: allow more time, or print fewer pages at a time.
- **It happens with one PDF on every printer**: the PDF keeps the engine busy without end, or nearly.
- **It happens with one printer**: its driver hangs, or waits for something. With *Microsoft Print to PDF*, check that
  `OutputFile` is set: without it, Windows waits for somebody to choose a file.

The call can return some seconds later than the limit, because the process is ended and its print job removed first; see
[Cancellation and the time limit](usage.md#cancellation-and-the-time-limit).

### "Printing was cancelled and had to be stopped in the middle of a page. ..."

> Printing was cancelled and had to be stopped in the middle of a page. Pages may already have reached the printer, so check the print queue and the printer before you print again. Start the job again if the document is still needed.

> In Spanish: La impresión se canceló y hubo que detenerla en mitad de una página. Es posible que algunas páginas ya hayan llegado a la impresora, así que compruebe la cola de impresión y la impresora antes de volver a imprimir. Inicie de nuevo el trabajo si el documento todavía es necesario.

Status `Cancelled`. The process did not finish its page within 10 seconds after the cancellation, or before the time limit of
the job, and was ended. So the number of printed pages is not known and `PagesPrinted` is 0. A cancellation that the worker
follows in time gives the ordinary message, with the exact number of pages.

### A worker process reaches its memory limit

There is no message of its own for this, because a program that gets no more memory can fail anywhere. Signs of it, when
`PrintWorkerOptions.MemoryLimitBytes` is set:

- `UnknownError`, with `OutOfMemoryException` or `SEHException` in `Details`.
- `WorkerFailed`, with exit code 0xC0000005 or 0x80131506.
- The job succeeds, but pages with images are less sharp than usual: they went to the printer as pictures, and their
  `PagePainted` event has the `pictureReason` `NoMemoryForBitmaps`.

Look at `peakMemoryBytes` in the event `WorkerEnded`: near the limit, the limit is the likely cause. Print the document once
without a limit, look at the number again, and set the limit above it. In a 64-bit worker, .NET gets only 75% of the limit
for its own objects, the PDF among them. See [How much memory a worker needs](usage.md#how-much-memory-a-worker-needs).

### A job stays in the print queue as "Deleting" or "Spooling"

Only a worker that was ended, or crashed, in the middle of a job can leave this behind, and nearly always a 32-bit one on
64-bit Windows. There, Windows prints through a helper, `splwow64.exe`, which keeps the job open for as long as it runs.
The helper can run until the user signs out.

- **"Deleting"**: the library, or somebody else, has deleted the job. It is not printed any more, and it disappears when the
  helper ends. It does not keep other jobs from printing.
- **"Spooling"**: the job is unfinished and nobody has deleted it. In the tests Windows completed such a job when the helper
  ended, so part of the document may still come out. Delete it in the printer's queue. `Details` of the failed print says
  why the library did not: usually `printJob` in `WorkerEnded` is `NotIdentified`, because several jobs with the same
  `DocumentName` started at the same time.
- **It cannot be deleted, or comes back as completed**: Windows does not delete a job it has retained until that job has
  finished printing. Delete it again after the helper has ended.

To make such entries go now, sign out, or end `splwow64.exe` in Task Manager when no 32-bit program of the session is
printing: every 32-bit program of the session prints through it, and what it is printing would fail. To avoid them,
use a [64-bit worker](usage.md#a-worker-program-of-its-own), also for a 32-bit program, and give every job a `DocumentName`
of its own.

## Problems that come with no error

### The messages are in the wrong language

The messages follow the UI language of your program (`CultureInfo.CurrentUICulture`): Spanish for any Spanish culture,
English for every other one. Unless the program sets it, that is the display language of Windows for the account it
runs under, which for a service is often English. See [usage.md](usage.md#the-language-of-the-message) for how to
choose the language, and for the two build settings that remove the Spanish texts from a program.

### It says printed but nothing came out

> The document was printed. All requested pages were sent to the printer.
>
> In Spanish: El documento se imprimió. Todas las páginas solicitadas se enviaron a la impresora.

Status `Ok`. It means every page was rendered and handed to Windows. Paper coming out is up to the printer, and the job
can wait in the Windows queue:

- **The printer shows "Offline" in Windows but it really is on.** Network printers often report Offline
  through SNMP while they print perfectly well, so PDFStream.NET does not refuse a printer just because Windows
  says Offline. Only these queue states are refused (with their own messages above): paused, "Use printer
  offline", not available, being deleted, and a queue that cannot be opened (including a stopped Print
  Spooler).
- **The printer really is switched off or unplugged.** The job is accepted and waits in the queue; it prints
  when the printer comes back. Open the queue to see it.
- **Out of paper, jammed, out of toner, door open.** These are not refused either: the job waits in the queue
  and prints once someone fixes the printer.
- **Wrong printer.** Check `PrinterName`; network names look like `\\server\printer`.
- **The Windows log says that the document failed.** What goes wrong after the pages were handed over, Windows keeps to
  itself: look in Event Viewer under Applications and Services Logs, Microsoft, Windows, PrintService, Admin. In the
  tests with several jobs at a time, *Microsoft Print to PDF* did not write 5 of about 1,750 files although the result
  was `Ok`, always among the first jobs after a pause of a minute or more, and only from worker processes (cause not
  known). The log had event 372 for each of them, with the error 2291683334 (0x88985006), which comes from Windows' text
  drawing. The same was seen on freshly started test machines at GitHub: when the first two to four jobs were sent within
  a second, one or two of them were lost on 5 of 6 machines, and no later job was. Every lost job that could be identified
  came from a worker process. The Operational log next to Admin, which is off until you switch it on, names such a job in
  event 824 ("The print filter pipeline process was terminated", 0x88985006). If a file matters, check that it is there.
- **The sheet came out blank, and the program was very short of memory.** A page with an image or certain blend modes is
  printed as pictures of about 300 dpi when the memory for it is not there, so such a page that looks less sharp
  than others is a sign of it. A blank sheet is possible only when another thread of the program takes the memory between
  that check and the drawing. Run the program as a 64-bit process; see
  [What a page costs in memory](services-and-iis.md#what-a-page-costs-in-memory).

### A page is less sharp than expected

The page probably went to the printer as pictures of about 300 dpi instead of as drawing commands. Turn the
[diagnostics](usage.md#diagnostics) on at level Verbose and look for the `PagePainted` event of that page. When `method`
is `Pictures`, `pictureReason` says why:

- `PageFarLargerThanSheet`: the page is printed at `ActualSize` and is far larger than the paper. Use `FitToPage`, or
  larger paper.
- `NoMemoryForBitmaps`: the program was short of memory. Run it as a 64-bit process; see
  [What a page costs in memory](services-and-iis.md#what-a-page-costs-in-memory).
- `DeviceContextRefused`: normally the printer driver did not take the drawing commands. Try a newer driver, or another
  one for the same printer. A `WindowsCallFailed` event just before it names the Windows function, when it was one.

When `method` is `DrawingCommands`, the library sent the page as sharp as it can. Look at the quality settings of the
printer and at the PDF itself, which may hold a scanned picture.

### A job is slow

Turn the [diagnostics](usage.md#diagnostics) on at level Verbose and compare the `durationMs` of the job's `JobStop` with
those of its `PagePainted` events:

- The pages take most of the time: look at `method` and `bands`, and at how many jobs print at the same time. PDFium
  draws for one job at a time in one process, so the time of a page includes waiting for the pages of other jobs. Jobs in
  [worker processes](usage.md#printing-in-a-worker-process) do not wait for each other in this way.
- The pages take little of it: the rest is opening the PDF, asking Windows about the printer, and the driver and the
  Print Spooler taking the job. A slow network printer shows here. With a worker process its start is in there too:
  `startMs` in the event `WorkerEnded`.
- `FormPagePrepared` events mean that the PDF has form fields. The first of these pages takes longer, because all of them
  are copied then; see [Form fields](usage.md#form-fields).
- `copiesMadeBy` is `Library`: the driver cannot make the copies, so the whole document is sent again for each one.

### The output file is empty, locked or missing right after printing

*Microsoft Print to PDF* keeps writing the file for a moment after `Print` returns. Open the file only once it
can be opened on its own; [usage.md](usage.md#printing-to-a-file) has a short helper that waits for it. If the file never
gets there, look in the print log of Windows; see [It says printed but nothing came
out](#it-says-printed-but-nothing-came-out).

### More pages were counted than the PDF has

With software copies (a driver that supports fewer copies than you asked for, such as Print to PDF),
`PagesPrinted` counts every page sent, so 3 pages x 2 copies is 6. When the driver makes the copies itself,
each page is sent once and it is 3. See [usage.md](usage.md#copies).

### Duplex copies start on the back of the previous copy

Known limitation: with software copies, duplex on and an odd page count, the next copy starts on the back of
the last sheet of the previous copy. Print one copy per call when that matters.

### Form fields are missing on the paper

PDFStream.NET prints filled-in form fields (see [usage.md](usage.md#form-fields)). If some are missing:

- **The field is marked as not printable.** PDF forms can hide a field from paper (often instructions or
  buttons). Such fields stay off the paper on purpose, as they do when the PDF is printed from a viewer.
- **The page says "Please wait..." or the fields are empty and the form looks different in Adobe Reader.**
  The PDF is an XFA form. XFA forms are not supported: the bundled PDF engine is built without XFA, so it prints
  only the page content. Save or print the form to a plain PDF first (for example with "Microsoft Print to PDF"
  from a viewer that shows it correctly) and print that file.
- **A value shows in one format on screen and another on paper.** Form scripts do not run, so a value that a
  script formats (dates, currency) prints as it is stored in the PDF.
- **Every field of one page is blank, but the rest of that page prints.** The PDF engine refused to draw that
  page's fields at all, both into a copy of the page and into the page itself, so PDFStream.NET printed the page
  without them instead of failing the print. If you can share the PDF, open an issue with it.
- **The fields print, but images or text are missing from that page.** This is the known limitation of form
  printing (see [usage.md](usage.md#form-fields)). A page with fields is normally printed from a copy that has
  its fields drawn in. When that copy cannot be used, the fields are drawn into the page itself instead, and if
  the page takes its fonts or images from the PDF's page tree (instead of carrying them itself), those are then
  hidden. The copy cannot be used, for example, when the PDF switches layers off on that page, when the page
  refers to something the file does not contain (a damaged PDF), when the PDF is larger than 64 MB (the copy
  budget), or when your application uses a `pdfium.dll` other than the one PDFStream.NET was tested with (see
  [usage.md](usage.md#form-fields)). Print or save the filled form to a plain PDF first (for example with
  "Microsoft Print to PDF" from a viewer, or with the "flatten" option of the tool that filled it) and print
  that file. With the [diagnostics](usage.md#diagnostics) on at level Verbose, the `FormPagePrepared` event of the page
  shows whether this is the case: `preparation` is then `InPlace` or `DrawnAsItIs`, and `copyRejection` is the reason.

### Part of a page prints at another size or place

If the PDF has form fields, this can be a rare known limit of form printing: two pages use the same piece of content,
and drawing the fields into one page moves what follows that piece on the other. No field value of another page is
printed. See "Content that two pages share can move" in [usage.md](usage.md#form-fields). Print the pages one at a
time, each with its own call, or flatten the PDF first and print that file.

### A PDF marked "printing not allowed" printed anyway

That is by design: owner permissions such as "printing not allowed" are ignored, as server automation
expects. Only an open password stops PDFStream.NET from reading a PDF.
