using System.ComponentModel;
using System.Globalization;

namespace PDFStream.NET;

/// <summary>
/// Writes the text of <see cref="PrintResult.Details"/>, so that it has the same form wherever a failure comes
/// from. It is for logs and support and is never translated, which is why it is kept apart from
/// <see cref="Messages"/>.
/// </summary>
internal static class TechnicalDetails
{
    /// <summary>
    /// Describes a caught exception: its type, message, inner exceptions and stack trace, as
    /// <see cref="Exception.ToString"/> gives them. For a <see cref="Win32Exception"/> that includes the Windows
    /// error code. Never throws.
    /// </summary>
    /// <param name="exception">The exception that caused the failure.</param>
    internal static string Of(Exception exception)
    {
        try
        {
            string text = exception.ToString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }
        catch (Exception)
        {
            // An exception from outside the library (a caller's own stream, for example) can have a Message or
            // ToString that throws. The print methods promise a result, so the type name has to do.
        }

        return exception.GetType().FullName ?? exception.GetType().Name;
    }

    /// <summary>
    /// Describes a failed Windows call in one line, for example
    /// <c>OpenPrinter failed with Win32 error 5 (Access is denied.)</c>. Windows supplies the text in brackets,
    /// in its own display language; the code is the same everywhere.
    /// </summary>
    /// <param name="call">The name of the Windows function that failed.</param>
    /// <param name="errorCode">The Win32 error code it left; 0 means that none is known.</param>
    /// <returns>The line, or <see langword="null"/> when no error code is known.</returns>
    internal static string? OfWin32Error(string call, int errorCode) =>
        errorCode == 0
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{call} failed with Win32 error {errorCode} ({new Win32Exception(errorCode).Message})");

    /// <summary>
    /// Describes a PDF that is too large in one line, for example
    /// <c>The PDF has 20971521 bytes; the limit is 20971520 bytes (PrintOptions.MaxPdfBytes).</c>
    /// </summary>
    /// <param name="bytes">The size of the PDF, or <see langword="null"/> when it is only known to be over the limit.</param>
    /// <param name="maxBytes">The limit, in bytes.</param>
    /// <param name="origin">Where the limit comes from.</param>
    internal static string OfSizeLimit(long? bytes, long maxBytes, string origin) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"The PDF has {(bytes is null ? "more than " : string.Empty)}{bytes ?? maxBytes} bytes; the limit is {maxBytes} bytes ({origin}).");

    /// <summary>
    /// Describes a job with too many pages in one line, for example
    /// <c>3 pages x 40 copies = 120 pages; the limit is 100 pages (PrintOptions.MaxPagesPerJob).</c>
    /// </summary>
    /// <param name="pages">The pages of one copy.</param>
    /// <param name="copies">The copies asked for.</param>
    /// <param name="maxPages">The limit, in pages.</param>
    internal static string OfPageLimit(long pages, int copies, int maxPages) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{pages} pages x {copies} copies = {(Int128)pages * copies} pages; the limit is {maxPages} pages ({nameof(PrintOptions)}.{nameof(PrintOptions.MaxPagesPerJob)}).");
}
