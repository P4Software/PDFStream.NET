using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;

namespace PDFStream.NET;

/// <summary>
/// Turns the three ways a caller can hand over a PDF (a file path, a stream or a byte array)
/// into an open <see cref="IPdfDocument"/>, and every way that can go wrong into a
/// <see cref="PrintStatus"/>. Nothing in here throws for bad input: the public print methods
/// promise a result with a message instead of an exception. The one thing that does come out as an
/// exception is a failure of the engine itself (for example pdfium.dll missing for this processor):
/// it is not about the caller's file, and the facade turns it into an unknown-error result that
/// carries the exception in its details, which the person fixing the installation needs to see.
/// </summary>
internal static class PdfSource
{
    /// <summary>Loads a PDF from a file.</summary>
    /// <param name="engine">The engine that opens the PDF.</param>
    /// <param name="path">Path of the PDF file.</param>
    /// <param name="password">Password for a protected PDF; <see langword="null"/> or empty for none.</param>
    /// <param name="maxBytes">The most bytes the caller accepts; 0 means no limit but that of a .NET array.</param>
    /// <param name="doc">The open document when the result is <see cref="PrintStatus.Ok"/>, otherwise
    /// <see langword="null"/>. The caller owns it and must dispose it.</param>
    /// <param name="message">A more specific text than the standard one of the status, when there is one; otherwise
    /// <see langword="null"/>.</param>
    /// <param name="details">The technical cause when reading failed with an exception, or the exact sizes when the PDF
    /// is over the limit, for <see cref="PrintResult.Details"/>; otherwise <see langword="null"/>.</param>
    /// <param name="report">The report of the job, or <see langword="null"/> when nobody listens to its events.</param>
    /// <returns><see cref="PrintStatus.Ok"/>, or the reason the PDF could not be loaded.</returns>
    internal static PrintStatus Load(IPdfEngine engine, string path, string? password, long maxBytes, out IPdfDocument? doc, out string? message, out string? details, JobReport? report = null)
    {
        doc = null;
        PrintStatus read = Read(path, maxBytes, out byte[]? bytes, out message, out details, report);
        return read == PrintStatus.Ok ? Open(engine, bytes, password, out doc, report) : read;
    }

    /// <summary>Reads a PDF file into memory without opening the PDF.</summary>
    /// <param name="path">Path of the PDF file.</param>
    /// <param name="maxBytes">The most bytes the caller accepts; 0 means no limit but that of a .NET array.</param>
    /// <param name="bytes">The file when the result is <see cref="PrintStatus.Ok"/>; it can be empty.</param>
    /// <param name="message">As for <see cref="Load(IPdfEngine, string, string?, long, out IPdfDocument?, out string?, out string?, JobReport?)"/>.</param>
    /// <param name="details">As for the same method.</param>
    /// <param name="report">The report of the job, or <see langword="null"/>.</param>
    /// <returns><see cref="PrintStatus.Ok"/>, or the reason the file could not be read.</returns>
    internal static PrintStatus Read(string path, long maxBytes, out byte[]? bytes, out string? message, out string? details, JobReport? report)
    {
        bytes = null;
        message = null;
        details = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return PrintStatus.FileNotFound;
        }

        try
        {
            // Opened the way File.ReadAllBytes does it, so it fails for the same reasons. The length comes from the open
            // file, not from a look at the folder before, and the reading is bounded as well.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
            bytes = ReadToEnd(file, maxBytes, Array.MaxLength, out message, out details, report);
        }
        catch (Exception ex) when (IsFileAccessProblem(ex))
        {
            // Missing file, missing folder, a folder instead of a file, no permission, a sharing
            // violation, a path that is too long or malformed: for the person using the program
            // these are all "the file cannot be found or read", which is what the message says.
            // Which of them it was goes into the details.
            details = TechnicalDetails.Of(ex);
            report?.FailedWith(ex);
            return PrintStatus.FileNotFound;
        }

        return bytes is null ? PrintStatus.LimitExceeded : PrintStatus.Ok;
    }

    /// <summary>Loads a PDF from a file, for a caller that does not need the technical cause of a failure.</summary>
    internal static PrintStatus Load(IPdfEngine engine, string path, string? password, out IPdfDocument? doc) =>
        Load(engine, path, password, maxBytes: 0, out doc, out _, out _);

    /// <summary>
    /// Loads a PDF from a stream. The stream is read from its current position to its end, or to one byte past the
    /// limit, and is left open: it belongs to the caller.
    /// </summary>
    /// <param name="engine">The engine that opens the PDF.</param>
    /// <param name="input">A readable stream. It does not need to support seeking.</param>
    /// <param name="password">Password for a protected PDF; <see langword="null"/> or empty for none.</param>
    /// <param name="maxBytes">The most bytes the caller accepts; 0 means no limit but that of a .NET array.</param>
    /// <param name="doc">The open document when the result is <see cref="PrintStatus.Ok"/>, otherwise
    /// <see langword="null"/>. The caller owns it and must dispose it.</param>
    /// <param name="message">A more specific text than the standard one of the status, when there is one; otherwise
    /// <see langword="null"/>.</param>
    /// <param name="details">The technical cause when reading failed with an exception, or the exact sizes when the PDF
    /// is over the limit, for <see cref="PrintResult.Details"/>; otherwise <see langword="null"/>.</param>
    /// <param name="report">The report of the job, or <see langword="null"/> when nobody listens to its events.</param>
    /// <returns><see cref="PrintStatus.Ok"/>, or the reason the PDF could not be loaded.</returns>
    internal static PrintStatus Load(IPdfEngine engine, Stream input, string? password, long maxBytes, out IPdfDocument? doc, out string? message, out string? details, JobReport? report = null)
    {
        doc = null;
        PrintStatus read = Read(input, maxBytes, out byte[]? bytes, out message, out details, report);
        return read == PrintStatus.Ok ? Open(engine, bytes, password, out doc, report) : read;
    }

    /// <summary>
    /// Reads a PDF from a stream into memory without opening the PDF; the parameters and the result are those of the
    /// overload for a file.
    /// </summary>
    internal static PrintStatus Read(Stream input, long maxBytes, out byte[]? bytes, out string? message, out string? details, JobReport? report)
    {
        bytes = null;
        message = null;
        details = null;
        if (input is null)
        {
            return PrintStatus.InvalidPdf;
        }

        try
        {
            bytes = ReadToEnd(input, maxBytes, Array.MaxLength, out message, out details, report);
        }
        catch (Exception ex) when (IsStreamProblem(ex))
        {
            // The data never arrived in full (closed, broken or unreadable stream), so what the
            // caller handed over is not a complete PDF. Why it did not arrive goes into the details.
            details = TechnicalDetails.Of(ex);
            report?.FailedWith(ex);
            return PrintStatus.InvalidPdf;
        }

        return bytes is null ? PrintStatus.LimitExceeded : PrintStatus.Ok;
    }

    /// <summary>Loads a PDF from a stream, for a caller that does not need the technical cause of a failure.</summary>
    internal static PrintStatus Load(IPdfEngine engine, Stream input, string? password, out IPdfDocument? doc) =>
        Load(engine, input, password, maxBytes: 0, out doc, out _, out _);

    /// <summary>Loads a PDF from memory.</summary>
    /// <param name="engine">The engine that opens the PDF.</param>
    /// <param name="input">The complete PDF file.</param>
    /// <param name="password">Password for a protected PDF; <see langword="null"/> or empty for none.</param>
    /// <param name="maxBytes">The most bytes the caller accepts; 0 means no limit but that of a .NET array.</param>
    /// <param name="doc">The open document when the result is <see cref="PrintStatus.Ok"/>, otherwise
    /// <see langword="null"/>. The caller owns it and must dispose it.</param>
    /// <param name="message">A more specific text than the standard one of the status, when there is one; otherwise
    /// <see langword="null"/>.</param>
    /// <param name="details">The exact sizes when the PDF is over the limit; otherwise <see langword="null"/>: the engine
    /// says that a PDF cannot be opened, but not with which error of its own, and nothing is read that could fail with
    /// an exception.</param>
    /// <param name="report">The report of the job, or <see langword="null"/> when nobody listens to its events.</param>
    /// <returns><see cref="PrintStatus.Ok"/>, or the reason the PDF could not be loaded.</returns>
    internal static PrintStatus Load(IPdfEngine engine, byte[] input, string? password, long maxBytes, out IPdfDocument? doc, out string? message, out string? details, JobReport? report = null)
    {
        doc = null;
        PrintStatus read = Read(input, maxBytes, out byte[]? bytes, out message, out details, report);
        return read == PrintStatus.Ok ? Open(engine, bytes, password, out doc, report) : read;
    }

    /// <summary>
    /// Checks the size of a PDF that is in memory already; the parameters and the result are those of the overload for a
    /// file. A <see langword="null"/> array stays <see langword="null"/>.
    /// </summary>
    internal static PrintStatus Read(byte[] input, long maxBytes, out byte[]? bytes, out string? message, out string? details, JobReport? report)
    {
        bytes = null;
        message = null;
        details = null;
        if (input is not null && maxBytes > 0 && input.Length > maxBytes)
        {
            if (report is not null)
            {
                report.PdfBytes = input.Length;
            }

            DescribeTooLarge(input.Length, maxBytes, Array.MaxLength, out message, out details);
            return PrintStatus.LimitExceeded;
        }

        bytes = input;
        return PrintStatus.Ok;
    }

    /// <summary>Loads a PDF from memory, for a caller that does not need the technical cause of a failure.</summary>
    internal static PrintStatus Load(IPdfEngine engine, byte[] input, string? password, out IPdfDocument? doc) =>
        Load(engine, input, password, maxBytes: 0, out doc, out _, out _);

    /// <summary>
    /// Reads a stream from its current position to its end, but never more than one byte past the limit: that byte
    /// shows that there is too much.
    /// </summary>
    /// <param name="input">The stream. A file and a caller's stream are read by the same code.</param>
    /// <param name="maxBytes">The most bytes the caller accepts; 0 means no limit of its own.</param>
    /// <param name="largestArray">The most bytes that can be opened at all: <see cref="Array.MaxLength"/>. The tests
    /// pass a small number instead, so that this case needs no 2 GB of memory.</param>
    /// <param name="message">The text for the user when there is too much; otherwise <see langword="null"/>.</param>
    /// <param name="details">The sizes when there is too much; otherwise <see langword="null"/>.</param>
    /// <param name="report">The report of the job, which gets the size of a PDF that is refused unread, or
    /// <see langword="null"/>.</param>
    /// <returns>The bytes, or <see langword="null"/> when there are more than the limit.</returns>
    internal static byte[]? ReadToEnd(Stream input, long maxBytes, int largestArray, out string? message, out string? details, JobReport? report = null)
    {
        message = null;
        details = null;
        int limit = maxBytes > 0 && maxBytes < largestArray ? (int)maxBytes : largestArray;

        // With a known length, too much is refused unread and the rest goes into one buffer of the exact size. The
        // length is never trusted beyond that: network and pipe streams have none, and some streams report a wrong one.
        long? remaining = TryGetRemaining(input);
        if (remaining > limit)
        {
            if (report is not null)
            {
                report.PdfBytes = remaining.Value;
            }

            DescribeTooLarge(remaining, maxBytes, largestArray, out message, out details);
            return null;
        }

        const int FirstBuffer = 81920;
        byte[] buffer = new byte[remaining ?? Math.Min(FirstBuffer, limit)];
        byte[] next = new byte[1];
        int count = 0;
        while (true)
        {
            if (count < buffer.Length)
            {
                int read = Read(input, buffer, count);
                if (read == 0)
                {
                    break;
                }

                count += read;
                continue;
            }

            // The buffer is full. One more byte tells whether that was the end, before anything larger is allocated.
            if (Read(input, next, 0) == 0)
            {
                break;
            }

            if (count == limit)
            {
                DescribeTooLarge(null, maxBytes, largestArray, out message, out details);
                return null;
            }

            Array.Resize(ref buffer, (int)Math.Min(Math.Max(count * 2L, FirstBuffer), limit));
            buffer[count++] = next[0];
        }

        if (count < buffer.Length)
        {
            Array.Resize(ref buffer, count);
        }

        return buffer;
    }

    /// <summary>Reads into the free part of a buffer, at most 1 MB at a time, and returns how many bytes came; 0 at the end.</summary>
    private static int Read(Stream input, byte[] buffer, int offset)
    {
        const int LargestRead = 1024 * 1024;
        int wanted = Math.Min(buffer.Length - offset, LargestRead);
        int read = input.Read(buffer, offset, wanted);

        // A broken stream class could otherwise keep the loop above going for ever. It is a fault in the program, not
        // in the PDF, so it is not one of the exceptions that mean "not a valid PDF".
        return (uint)read <= (uint)wanted
            ? read
            : throw new InvalidOperationException($"The stream returned {read} from a read of {wanted} bytes.");
    }

    /// <summary>
    /// How many bytes a stream says are left, or <see langword="null"/> when it cannot say. Only a hint, so a stream
    /// that fails here is simply read: if it is really broken, reading it fails too and gives the right error.
    /// </summary>
    private static long? TryGetRemaining(Stream input)
    {
        try
        {
            return input.CanSeek ? Math.Max(input.Length - input.Position, 0) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes the message and the details for a PDF that is too large. The caller's limit is named when it is the one
    /// that applies; a limit above what can be opened at all would send the reader to the wrong place.
    /// </summary>
    private static void DescribeTooLarge(long? bytes, long maxBytes, int largestArray, out string message, out string details)
    {
        if (maxBytes > 0 && maxBytes < largestArray)
        {
            message = Messages.PdfTooLarge(maxBytes);
            details = TechnicalDetails.OfSizeLimit(bytes, maxBytes, $"{nameof(PrintOptions)}.{nameof(PrintOptions.MaxPdfBytes)}");
        }
        else
        {
            message = Messages.PdfTooLargeToOpen();
            details = TechnicalDetails.OfSizeLimit(bytes, largestArray, "the largest array .NET can create");
        }
    }

    /// <summary>Opens a PDF that is already in memory; the overloads above end up here.</summary>
    internal static PrintStatus Open(IPdfEngine engine, byte[]? input, string? password, out IPdfDocument? doc, JobReport? report)
    {
        doc = null;
        if (report is not null && input is not null)
        {
            report.PdfBytes = input.Length;
        }

        if (input is null || input.Length == 0)
        {
            return PrintStatus.InvalidPdf;
        }

        IPdfDocument? opened = null;
        try
        {
            PdfLoadStatus loaded = engine.TryLoad(input, password, out opened);
            switch (loaded)
            {
                case PdfLoadStatus.Ok when opened is not null:
                    if (report is not null)
                    {
                        report.PageCount = opened.PageCount;
                    }

                    if (opened.PageCount < 1)
                    {
                        // A valid PDF with no pages has nothing to print. Reporting it here keeps
                        // every later step free to assume a document has at least one page.
                        return PrintStatus.InvalidPdf;
                    }

                    doc = opened;
                    opened = null;
                    return PrintStatus.Ok;

                case PdfLoadStatus.PasswordRequired:
                    return PrintStatus.PasswordRequired;

                case PdfLoadStatus.PasswordInvalid:
                    return PrintStatus.PasswordInvalid;

                default:
                    // Invalid, and an engine that claims success without a document.
                    return PrintStatus.InvalidPdf;
            }
        }
        finally
        {
            // Anything opened but not handed to the caller (zero pages, or an exception after
            // the open) is released here so native memory is never leaked. An engine failure is
            // deliberately not caught here: the facade reports it as an unknown error with the
            // exception in its details, not as a problem with the caller's file.
            opened?.Dispose();
        }
    }

    /// <summary>True for the exceptions reading a file can raise for reasons outside the caller's code.</summary>
    private static bool IsFileAccessProblem(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException;

    /// <summary>True for the exceptions reading a stream can raise when the stream is broken or unusable.</summary>
    private static bool IsStreamProblem(Exception ex) =>
        ex is IOException or NotSupportedException or ObjectDisposedException or UnauthorizedAccessException;
}
