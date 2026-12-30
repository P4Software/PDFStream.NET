// Every Print call here takes an optional CancellationToken that cancels the print job, not the test run, so
// the analyzer's advice to pass the test's own token does not apply.
#pragma warning disable xUnit1051

using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using PDFStream.NET.Printing;
using PDFStream.NET.Tests.Fixtures;
using PDFStream.NET.Tests.Localization;
using PDFStream.NET.Tests.Printing;
using Xunit;

namespace PDFStream.NET.Tests;

/// <summary>
/// Tests the two limits a program can set, <see cref="PrintOptions.MaxPdfBytes"/> and
/// <see cref="PrintOptions.MaxPagesPerJob"/>, and the size no PDF can exceed. No test needs a printer, except the one
/// that says so: the printer list is a fake without the wanted printer, so a job that passes the limits ends with
/// <see cref="PrintStatus.PrinterNotFound"/> after one look at the list, and a refused one never looks at it.
/// </summary>
public sealed class LimitTests : IDisposable
{
    private readonly List<string> _tempFiles = [];
    private readonly CountingCatalog _catalog = new();
    private int _jobs;

    /// <summary>Deletes the temporary files this test created.</summary>
    public void Dispose()
    {
        foreach (string path in _tempFiles)
        {
            File.Delete(path);
        }
    }

    // ---- The status and the options ----

    /// <summary>
    /// Compiled programs contain these numbers, so an existing value must never change and a new one goes at the end.
    /// </summary>
    [Fact]
    public void Status_values_never_change()
    {
        (PrintStatus Status, int Value)[] pinned =
        [
            (PrintStatus.Ok, 0),
            (PrintStatus.FileNotFound, 1),
            (PrintStatus.InvalidPdf, 2),
            (PrintStatus.PasswordRequired, 3),
            (PrintStatus.PasswordInvalid, 4),
            (PrintStatus.PrinterNotFound, 5),
            (PrintStatus.PrinterUnavailable, 6),
            (PrintStatus.InvalidPageRange, 7),
            (PrintStatus.PageNotFound, 8),
            (PrintStatus.InvalidOptions, 9),
            (PrintStatus.Cancelled, 10),
            (PrintStatus.UnknownError, 11),
            (PrintStatus.LimitExceeded, 12),
            (PrintStatus.WorkerUnavailable, 13),
            (PrintStatus.WorkerFailed, 14),
            (PrintStatus.TimedOut, 15),
        ];

        Assert.All(pinned, p => Assert.Equal(p.Value, (int)p.Status));
        Assert.Equal(pinned.Length, Enum.GetValues<PrintStatus>().Length);
    }

    [Fact]
    public void Limits_are_off_by_default()
    {
        var options = new PrintOptions();

        Assert.Equal(0, options.MaxPdfBytes);
        Assert.Equal(0, options.MaxPagesPerJob);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(long.MinValue, 0)]
    [InlineData(0, -1)]
    [InlineData(0, int.MinValue)]
    public void Negative_limit_is_InvalidOptions(long maxPdfBytes, int maxPagesPerJob)
    {
        PrintResult result = PdfPrinter.Print(
            FixtureFactory.CreatePdf(1),
            new PrintOptions { PrinterName = "P", MaxPdfBytes = maxPdfBytes, MaxPagesPerJob = maxPagesPerJob });

        Assert.Equal(PrintStatus.InvalidOptions, result.Status);
        Assert.Equal(Messages.InvalidOptions(), result.Message);
    }

    // ---- The size limit ----

    /// <summary>Exactly the limit is accepted and one byte more is refused, however the PDF is handed over; 0 is no limit.</summary>
    [Theory]
    [InlineData("path")]
    [InlineData("bytes")]
    [InlineData("seekable stream")]
    [InlineData("stream that cannot seek")]
    [InlineData("stream not at its start")]
    [InlineData("stream not at its start that cannot seek")]
    public void Pdf_of_exactly_the_size_limit_passes_and_one_byte_more_is_refused(string source)
    {
        byte[] pdf = FixtureFactory.CreatePdf(2);

        AssertAccepted(PrintFrom(source, pdf, maxPdfBytes: pdf.Length));
        AssertAccepted(PrintFrom(source, pdf, maxPdfBytes: long.MaxValue));
        AssertAccepted(PrintFrom(source, pdf, maxPdfBytes: 0));

        PrintResult refused = PrintFrom(source, pdf, maxPdfBytes: pdf.Length - 1);
        AssertRefused(refused, Messages.PdfTooLarge(pdf.Length - 1));
        Assert.EndsWith($" bytes; the limit is {pdf.Length - 1} bytes (PrintOptions.MaxPdfBytes).", refused.Details);

        // Only a stream that cannot seek leaves the real size unknown.
        Assert.StartsWith(source.EndsWith("cannot seek") ? $"The PDF has more than {pdf.Length - 1} bytes" : $"The PDF has {pdf.Length} bytes", refused.Details);
    }

    private PrintResult PrintFrom(string source, byte[] pdf, long maxPdfBytes)
    {
        PrintOptions options = Options(maxPdfBytes: maxPdfBytes);
        var engine = new PdfiumEngine();
        byte[] withLead = [.. new byte[50], .. pdf];
        return source switch
        {
            "path" => PdfPrinter.Print(TempFile(pdf), options, engine, _catalog, Job),
            "bytes" => PdfPrinter.Print(pdf, options, engine, _catalog, Job),
            "seekable stream" => PdfPrinter.Print(new CountingStream(pdf), options, engine, _catalog, Job),
            "stream that cannot seek" => PdfPrinter.Print(new CountingStream(pdf) { Seekable = false }, options, engine, _catalog, Job),
            "stream not at its start" => PdfPrinter.Print(new CountingStream(withLead, start: 50), options, engine, _catalog, Job),
            "stream not at its start that cannot seek" => PdfPrinter.Print(new CountingStream(withLead, start: 50) { Seekable = false }, options, engine, _catalog, Job),
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };
    }

    /// <summary>
    /// A file over the limit is not read: another handle locks all its bytes, so any read would fail. The second
    /// call, with a limit the file is within, does read and shows that the lock works.
    /// </summary>
    [Fact]
    public void File_over_the_limit_is_not_read()
    {
        byte[] pdf = FixtureFactory.CreatePdf(1);
        string path = TempFile(pdf);
        using var other = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        other.Lock(0, pdf.Length);

        PrintResult refused = PdfPrinter.Print(path, Options(maxPdfBytes: pdf.Length - 1), new PdfiumEngine(), _catalog, Job);
        AssertRefused(refused, Messages.PdfTooLarge(pdf.Length - 1));

        PrintResult read = PdfPrinter.Print(path, Options(maxPdfBytes: pdf.Length), new PdfiumEngine(), _catalog, Job);
        Assert.Equal(PrintStatus.FileNotFound, read.Status);
        Assert.StartsWith("System.IO.IOException", read.Details);
    }

    [Fact]
    public void Stream_with_a_known_length_over_the_limit_is_not_read()
    {
        var stream = new CountingStream(new byte[1000]);

        AssertRefused(Print(stream, Options(maxPdfBytes: 999)), Messages.PdfTooLarge(999));

        Assert.Equal(0, stream.BytesRead);
    }

    /// <summary>
    /// A stream that cannot say how long it is, or that says less than it holds (a file that grows meanwhile), is read
    /// up to one byte past the limit and no further. The stream here never ends.
    /// </summary>
    [Theory]
    [InlineData(null, 1)]
    [InlineData(null, 1000)]
    [InlineData(null, 81920)]
    [InlineData(null, 200_000)]
    [InlineData(600L, 1000)]
    [InlineData(1000L, 1000)]
    public void Endless_stream_is_read_one_byte_past_the_limit(long? reportedLength, int limit)
    {
        var stream = new EndlessStream(reportedLength);

        AssertRefused(Print(stream, Options(maxPdfBytes: limit)), Messages.PdfTooLarge(limit));

        Assert.Equal(limit + 1, stream.BytesRead);
    }

    /// <summary>The length a stream reports is only a hint: wrong or failing, the PDF still arrives whole.</summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(100L)]
    [InlineData(10_000_000L)]
    [InlineData(-1L)]
    [InlineData(null)]
    public void Wrong_or_failing_stream_length_does_not_change_what_is_read(long? reportedLength)
    {
        byte[] data = new byte[250_000];
        new Random(1).NextBytes(data);
        var stream = new CountingStream(data) { LengthToReport = () => reportedLength ?? throw new NotSupportedException() };

        byte[]? read = PdfSource.ReadToEnd(stream, 0, Array.MaxLength, out string? message, out string? details);

        Assert.Equal(data, read);
        Assert.Null(message);
        Assert.Null(details);
    }

    /// <summary>A read that returns an impossible number ends the call as before, and not in an endless loop.</summary>
    [Fact]
    public void Stream_that_returns_a_negative_count_is_UnknownError() =>
        Assert.Equal(PrintStatus.UnknownError, Print(new EndlessStream(null) { Returns = -1 }, Options()).Status);

    /// <summary>An empty PDF is still "not a valid PDF" when there is a limit.</summary>
    [Fact]
    public void Empty_and_null_input_with_a_limit_is_InvalidPdf()
    {
        PrintOptions options = Options(maxPdfBytes: 1);

        Assert.Equal(PrintStatus.InvalidPdf, PdfPrinter.Print(Array.Empty<byte>(), options).Status);
        Assert.Equal(PrintStatus.InvalidPdf, PdfPrinter.Print((byte[])null!, options).Status);
        Assert.Equal(PrintStatus.InvalidPdf, PdfPrinter.Print(new MemoryStream(), options).Status);
        Assert.Equal(PrintStatus.InvalidPdf, PdfPrinter.Print((Stream)null!, options).Status);
    }

    // ---- The size no PDF can exceed ----

    /// <summary>
    /// A stream that says it holds more than a .NET array can is refused at once, with a message of its own, with no
    /// limit set and with one that is higher still.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(long.MaxValue)]
    public void Stream_over_2_GB_is_LimitExceeded_with_its_own_message(long maxPdfBytes)
    {
        var stream = new EndlessStream(Array.MaxLength + 1L);

        PrintResult result = Print(stream, Options(maxPdfBytes: maxPdfBytes));

        AssertRefused(result, Messages.PdfTooLargeToOpen());
        Assert.Equal("The PDF has 2147483592 bytes; the limit is 2147483591 bytes (the largest array .NET can create).", result.Details);
        Assert.Equal(0, stream.BytesRead);
    }

    /// <summary>
    /// The same for a stream of unknown length. A small number stands in for the largest array, because the real one
    /// would need 2 GB of memory.
    /// </summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1000, true)]
    [InlineData(1001, true)]
    [InlineData(999, false)]
    public void Stream_of_unknown_length_that_does_not_fit_in_an_array_is_refused(long maxPdfBytes, bool isTheArrayLimit)
    {
        var stream = new EndlessStream(null);

        byte[]? read = PdfSource.ReadToEnd(stream, maxPdfBytes, largestArray: 1000, out string? message, out string? details);

        Assert.Null(read);
        Assert.Equal(isTheArrayLimit ? Messages.PdfTooLargeToOpen() : Messages.PdfTooLarge(999), message);
        Assert.Contains(isTheArrayLimit ? "more than 1000 bytes" : "more than 999 bytes", details);
        Assert.Equal(isTheArrayLimit ? 1001 : 1000, stream.BytesRead);
    }

    [Fact]
    public void Stream_that_exactly_fits_in_an_array_is_read()
    {
        var stream = new CountingStream(new byte[1000]) { Seekable = false };

        Assert.Equal(1000, PdfSource.ReadToEnd(stream, 0, largestArray: 1000, out _, out _)?.Length);
    }

    // ---- The page limit ----

    /// <summary>
    /// Exactly the limit is accepted and one page less is refused: the pages of the range, repeats included, times the
    /// copies.
    /// </summary>
    [Theory]
    [InlineData(null, 1, 5)]
    [InlineData("", 1, 5)]
    [InlineData(null, 3, 15)]
    [InlineData("2", 1, 1)]
    [InlineData("1,1,1", 1, 3)]
    [InlineData("1-5, 2, 4-5", 1, 8)]
    [InlineData("2", 7, 7)]
    [InlineData("1,1,3-4", 4, 16)]
    [InlineData("1", 32767, 32767)]
    public void Job_of_exactly_the_page_limit_passes_and_one_page_less_is_refused(string? pages, int copies, int total)
    {
        AssertAccepted(PrintPages(5, pages, copies, maxPages: total));
        AssertAccepted(PrintPages(5, pages, copies, maxPages: int.MaxValue));
        AssertAccepted(PrintPages(5, pages, copies, maxPages: 0));

        // One page less than a single page would be 0, which means no limit.
        if (total > 1)
        {
            PrintResult refused = PrintPages(5, pages, copies, maxPages: total - 1);
            AssertRefused(refused, Messages.TooManyPages(total, total - 1));
            Assert.Equal($"{total / copies} pages x {copies} copies = {total} pages; the limit is {total - 1} pages (PrintOptions.MaxPagesPerJob).", refused.Details);
        }
    }

    /// <summary>
    /// Totals that do not fit in an int, or even in a long, are refused with the right number. The pages are counted
    /// before their list is built, which for the last case would not fit in memory.
    /// </summary>
    [Theory]
    [InlineData(70_000, 1, 32767, "2293690000")]
    [InlineData(70_000, 31_000, 1, "2170000000")]
    [InlineData(int.MaxValue, 200_000, 32767, "14073319332249800000")]
    public void Page_total_that_overflows_is_refused(int pageCount, int repeats, int copies, string total)
    {
        string pages = string.Join(',', Enumerable.Repeat($"1-{pageCount}", repeats));

        PrintResult result = PrintPages(pageCount, pages, copies, maxPages: int.MaxValue);

        AssertRefused(result, Messages.TooManyPages(Int128.Parse(total, CultureInfo.InvariantCulture), int.MaxValue));
        Assert.Contains($" = {total} pages; the limit is 2147483647 pages", result.Details);
    }

    /// <summary>A wrong page range is reported as such, not as too many pages: it is the cheaper thing to fix.</summary>
    [Fact]
    public void Wrong_page_range_is_reported_before_the_page_limit()
    {
        Assert.Equal(PrintStatus.PageNotFound, PrintPages(5, "1-5, 6", 1, maxPages: 1).Status);
        Assert.Equal(PrintStatus.InvalidPageRange, PrintPages(5, "1-5, 5-1", 1, maxPages: 1).Status);
    }

    /// <summary>The document is opened to count its pages, so it must be released when the job is refused.</summary>
    [Fact]
    public void Document_is_released_when_the_page_limit_refuses_the_job()
    {
        var document = new PagesOnly(3);

        PdfPrinter.Print([1], Options(maxPages: 2), new FakeEngine(document), _catalog, Job);

        Assert.True(document.Disposed);
    }

    /// <summary>A job at both limits really reaches the print job. Needs "Microsoft Print to PDF", which is not printed to.</summary>
    [Fact]
    public void Job_within_both_limits_is_started()
    {
        TestPrinters.RequireMicrosoftPrintToPdf();
        byte[] pdf = FixtureFactory.CreatePdf(2);
        var options = new PrintOptions { PrinterName = TestPrinters.MicrosoftPrintToPdf, Copies = 2, MaxPdfBytes = pdf.Length, MaxPagesPerJob = 4 };

        PrintResult result = PdfPrinter.Print(pdf, options, new PdfiumEngine(), SystemPrinterCatalog.Instance, Job);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(1, _jobs);
    }

    /// <summary>The public methods refuse too: a result, never an exception, and before any printer is needed.</summary>
    [Fact]
    public void Public_overloads_return_LimitExceeded()
    {
        byte[] pdf = FixtureFactory.CreatePdf(2);
        string path = TempFile(pdf);
        PrintOptions size = Options(maxPdfBytes: 10);
        PrintOptions pages = Options(maxPages: 3, copies: 2);

        PrintResult[] tooLarge = [PdfPrinter.Print(path, size), PdfPrinter.Print(new MemoryStream(pdf), size), PdfPrinter.Print(pdf, size)];
        PrintResult[] tooMany = [PdfPrinter.Print(path, pages), PdfPrinter.Print(new MemoryStream(pdf), pages), PdfPrinter.Print(pdf, pages)];

        Assert.All(tooLarge, result => AssertRefused(result, Messages.PdfTooLarge(10)));
        Assert.All(tooMany, result => AssertRefused(result, Messages.TooManyPages(4, 3)));
    }

    // ---- The messages ----

    /// <summary>
    /// The size in the message is a whole number in a unit that reads well, the same in both languages, and never more
    /// than the limit, so "larger than" is always true.
    /// </summary>
    [Theory]
    [InlineData(20 * 1024 * 1024, "20 MB")]
    [InlineData(1024 * 1024, "1 MB")]
    [InlineData(1024L * 1024 * 1024, "1024 MB")]
    [InlineData(20_000_000, "19 MB")]
    [InlineData(5_000_000, "4882 KB")]
    [InlineData(500 * 1024, "500 KB")]
    [InlineData(1024, "1 KB")]
    [InlineData(1500, "1500 bytes")]
    [InlineData(900, "900 bytes")]
    public void Size_limit_reads_well_in_both_languages(long maxBytes, string expected)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");
        try
        {
            Assert.StartsWith($"The PDF is larger than {expected}, the largest size", UiCulture.Run("en", () => Messages.PdfTooLarge(maxBytes)));
            Assert.StartsWith($"El PDF ocupa más de {expected}, el tamaño máximo", UiCulture.Run("es", () => Messages.PdfTooLarge(maxBytes)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>The refusals of a real call are in the UI language, with plain digits, and their details are not translated.</summary>
    [Fact]
    public void Refused_jobs_are_explained_in_both_languages_with_the_same_details()
    {
        PrintResult Pages() => PrintPages(5, null, 400, maxPages: 1500);
        PrintResult Size() => Print(new EndlessStream(3L << 30), Options(maxPdfBytes: 20 << 20));

        PrintResult english = UiCulture.Run("en", Pages);
        PrintResult spanish = UiCulture.Run("es-PA", Pages);
        Assert.StartsWith("This job has 2000 pages, counting every copy, and this program allows at most 1500 in one job", english.Message);
        Assert.StartsWith("Este trabajo tiene 2000 páginas, contando todas las copias, y este programa permite como máximo 1500 por trabajo", spanish.Message);
        Assert.Equal(english.Details, spanish.Details);

        english = UiCulture.Run("en", Size);
        spanish = UiCulture.Run("es-PA", Size);
        Assert.StartsWith("The PDF is larger than 20 MB, ", english.Message);
        Assert.StartsWith("El PDF ocupa más de 20 MB, ", spanish.Message);
        Assert.Equal("The PDF has 3221225472 bytes; the limit is 20971520 bytes (PrintOptions.MaxPdfBytes).", english.Details);
        Assert.Equal(english.Details, spanish.Details);
    }

    // ---- Helpers ----

    private static PrintOptions Options(long maxPdfBytes = 0, int maxPages = 0, string? pages = null, int copies = 1) =>
        new() { PrinterName = "Not in the list", MaxPdfBytes = maxPdfBytes, MaxPagesPerJob = maxPages, Pages = pages, Copies = copies };

    private PrintResult Print(Stream stream, PrintOptions options) =>
        PdfPrinter.Print(stream, options, new PdfiumEngine(), _catalog, Job);

    private PrintResult PrintPages(int pageCount, string? pages, int copies, int maxPages) =>
        PdfPrinter.Print([1], Options(maxPages: maxPages, pages: pages, copies: copies), new FakeEngine(new PagesOnly(pageCount)), _catalog, Job);

    private PrintResult Job(IPdfDocument doc, IReadOnlyList<int> pages, PrinterSettings settings, string name, ScaleMode scale, CancellationToken token, JobReport? report)
    {
        _jobs++;
        return PrintResult.Success(pages.Count);
    }

    /// <summary>The job got past every limit: the next step looked for the printer, once.</summary>
    private void AssertAccepted(PrintResult result)
    {
        Assert.True(result.Status == PrintStatus.PrinterNotFound, $"{result.Status}: {result.Message} {result.Details}");
        Assert.Equal(1, _catalog.Calls);
        _catalog.Calls = 0;
    }

    /// <summary>The job was refused with this message and nothing looked at a printer or started a job.</summary>
    private void AssertRefused(PrintResult result, string message)
    {
        Assert.Equal(PrintStatus.LimitExceeded, result.Status);
        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Equal(0, result.PagesPrinted);
        Assert.Equal(0, _catalog.Calls);
        Assert.Equal(0, _jobs);
    }

    private string TempFile(byte[] content)
    {
        string path = Path.Combine(Path.GetTempPath(), "pdfstream.net-limit-" + Guid.NewGuid().ToString("N") + ".pdf");
        _tempFiles.Add(path);
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>A printer list that does not have the wanted printer and counts how often it was asked.</summary>
    private sealed class CountingCatalog : IPrinterCatalog
    {
        public int Calls { get; set; }

        public IReadOnlyList<string> GetInstalledPrinterNames()
        {
            Calls++;
            return ["Another printer"];
        }
    }

    private sealed class FakeEngine(IPdfDocument opened) : IPdfEngine
    {
        public PdfLoadStatus TryLoad(byte[] pdf, string? password, out IPdfDocument? document)
        {
            document = opened;
            return PdfLoadStatus.Ok;
        }
    }

    /// <summary>A document that has only a number of pages, so that it can claim any number.</summary>
    private sealed class PagesOnly(int count) : IPdfDocument
    {
        public bool Disposed { get; private set; }

        public int PageCount => count;

        public SizeF GetPageSizePoints(int pageIndex) => throw new NotSupportedException();

        public void RenderToDeviceContext(int pageIndex, IntPtr hdc, Rectangle destinationPixels, bool forPrinting, int quarterTurns) => throw new NotSupportedException();

        public Bitmap RenderToBitmap(int pageIndex, int dpi, int quarterTurns) => throw new NotSupportedException();

        public Bitmap RenderRegion(int pageIndex, Size pagePixels, Rectangle region, int quarterTurns) => throw new NotSupportedException();

        public void Dispose() => Disposed = true;
    }

    /// <summary>A read-only stream that counts the bytes it hands out.</summary>
    private abstract class ReadOnlyStream : Stream
    {
        public long BytesRead { get; protected set; }

        public override bool CanRead => true;

        public override bool CanWrite => false;

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A stream over an array, optionally not at its start, without seeking or with a wrong length.</summary>
    private sealed class CountingStream(byte[] data, int start = 0) : ReadOnlyStream
    {
        public bool Seekable { get; init; } = true;

        public Func<long>? LengthToReport { get; init; }

        public override bool CanSeek => Seekable;

        public override long Length => !Seekable ? throw new NotSupportedException() : LengthToReport?.Invoke() ?? data.Length;

        public override long Position { get => Seekable ? start + BytesRead : throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int position = start + (int)BytesRead;
            int read = Math.Min(count, data.Length - position);
            Array.Copy(data, position, buffer, offset, read);
            BytesRead += read;
            return read;
        }
    }

    /// <summary>A stream of zeros that never ends, whatever length it reports (<see langword="null"/>: it cannot seek).</summary>
    private sealed class EndlessStream(long? reportedLength) : ReadOnlyStream
    {
        /// <summary>When set, every read returns this number instead of what it read.</summary>
        public int? Returns { get; init; }

        public override bool CanSeek => reportedLength is not null;

        public override long Length => reportedLength ?? throw new NotSupportedException();

        public override long Position { get => reportedLength is null ? throw new NotSupportedException() : BytesRead; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            BytesRead += count;
            return Returns ?? count;
        }
    }
}
