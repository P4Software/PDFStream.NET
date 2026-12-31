using System.Globalization;
using System.Text;
using PDFStream.NET.Diagnostics;

namespace PDFStream.NET.Workers;

/// <summary>The result of a job as it goes over the channel, and the record of the job when the parent wants one.</summary>
/// <remarks>
/// The worker has just read a PDF that may have been made to take it over, so its reply is not trusted. It can only choose
/// among the results a job can have: see <see cref="Read"/>.
/// </remarks>
internal static class WorkerReply
{
    /// <summary>The most characters of a message. The longest honest one holds a path, which Windows limits to 32,767.</summary>
    internal const int LongestMessage = 64 * 1024;

    /// <summary>The most characters of the details, which can be several exceptions with their stack traces.</summary>
    internal const int LongestDetails = 256 * 1024;

    /// <summary>The most characters of the name of an exception's type. The names of the .NET ones have fewer than 100.</summary>
    internal const int LongestType = 512;

    /// <summary>
    /// The longest content of the frame: two numbers and two texts with their lengths, then the record, which is six numbers
    /// and a text.
    /// </summary>
    internal const int LongestContent = (11 * sizeof(int)) + ((LongestMessage + LongestDetails + LongestType) * sizeof(char));

    /// <summary>Writes a result. Texts that are too long are cut, as the other side would do.</summary>
    /// <param name="result">The result.</param>
    /// <param name="record">The record of the job, when the parent asked for it; otherwise <see langword="null"/>.</param>
    internal static ReadOnlyMemory<byte> Write(PrintResult result, JobRecord? record)
    {
        var content = new ContentWriter();
        content.Write((int)result.Status);
        content.Write(result.PagesPrinted);
        content.Write(Cut(result.Message, LongestMessage));
        content.Write(Cut(result.Details, LongestDetails));
        if (record is { } job)
        {
            content.Write(job.PageCount);
            content.Write(job.PagesAsCommands);
            content.Write(job.PagesAsPictures);
            content.Write((int)job.CopiesMadeBy);
            content.Write(job.FailedPage);
            content.Write(job.ErrorCode);
            content.Write(PlainTypeName(job.FailureType));
        }

        return content.Content;
    }

    /// <summary>Reads and checks a result.</summary>
    /// <param name="content">The content of the frame.</param>
    /// <param name="maxPages">The most pages the job was allowed to print; 0 means any number.</param>
    /// <param name="hasRecord">Whether the record of the job was asked for, so that it has to be there.</param>
    /// <param name="record">The record, or <see langword="null"/>.</param>
    /// <exception cref="WorkerProtocolException">It is not a result a job can have.</exception>
    internal static PrintResult Read(byte[] content, int maxPages, bool hasRecord, out JobRecord? record)
    {
        var reader = new ContentReader(content);
        var status = (PrintStatus)reader.ReadInt32();
        int pages = reader.ReadInt32();
        string? message = Clean(reader.ReadText(), LongestMessage, keepLines: false);
        string? details = Clean(reader.ReadText(), LongestDetails, keepLines: true);
        record = hasRecord ? ReadRecord(ref reader) : null;
        reader.ExpectEnd();

        if (!Enum.IsDefined(status) || status is PrintStatus.WorkerUnavailable or PrintStatus.WorkerFailed or PrintStatus.TimedOut)
        {
            throw new WorkerProtocolException($"{(int)status} is not a status a job in a worker can end with.");
        }

        // PrintResult promises 0 pages after a failure, and a job without a page is never a success.
        bool canHavePages = status is PrintStatus.Ok or PrintStatus.Cancelled;
        if (pages < 0 || (maxPages > 0 && pages > maxPages) || (pages > 0 && !canHavePages) || (pages == 0 && status == PrintStatus.Ok))
        {
            throw new WorkerProtocolException($"A job with the status {status} and a limit of {maxPages} pages cannot have printed {pages}.");
        }

        if (record is { } job)
        {
            Check(job, status, pages);
        }

        return status == PrintStatus.Ok ? PrintResult.Success(pages) : PrintResult.Failure(status, message, pages, details);
    }

    /// <summary>Reads the record and checks each of its values. The error code can be any number, a negative HRESULT too.</summary>
    private static JobRecord ReadRecord(ref ContentReader reader)
    {
        var record = new JobRecord(
            PageCount: reader.ReadInt32(),
            PagesAsCommands: reader.ReadInt32(),
            PagesAsPictures: reader.ReadInt32(),
            CopiesMadeBy: (CopyMaker)reader.ReadInt32(),
            FailedPage: reader.ReadInt32(),
            ErrorCode: reader.ReadInt32(),
            FailureType: reader.ReadText() ?? string.Empty);

        if (record.PageCount < JobReport.Unknown || record.PagesAsCommands < 0 || record.PagesAsPictures < 0 || record.FailedPage < 0 || !Enum.IsDefined(record.CopiesMadeBy))
        {
            throw new WorkerProtocolException("The record of the job has a number that is not possible.");
        }

        // The only text a worker can bring into an event, so it is not repeated here either.
        if (record.FailureType.Length > LongestType || !record.FailureType.All(IsInTypeName))
        {
            throw new WorkerProtocolException("The record of the job names a type that cannot be one.");
        }

        return record;
    }

    /// <summary>Checks that the record belongs to the result. It asks for nothing that an honest worker could miss.</summary>
    private static void Check(JobRecord job, PrintStatus status, int pages)
    {
        // Pages that count as printed were put on a sheet, and those of a success are all there are.
        long painted = (long)job.PagesAsCommands + job.PagesAsPictures;
        bool rightNumber = status == PrintStatus.Ok ? painted == pages : painted >= pages;
        bool rightPages = painted == 0 || job.PageCount > 0;
        bool rightFailure = job.FailedPage == 0 || (job.FailedPage <= job.PageCount && status is not (PrintStatus.Ok or PrintStatus.Cancelled));
        if (!rightNumber || !rightPages || !rightFailure)
        {
            throw new WorkerProtocolException("The record of the job contradicts its result.");
        }
    }

    /// <summary>
    /// The name of a type as the other side takes it. The full name of a generic type goes on with its type arguments in
    /// brackets, which are left out.
    /// </summary>
    private static string PlainTypeName(string name) => Cut(string.Concat(name.TakeWhile(IsInTypeName)), LongestType)!;

    /// <summary>Whether the full name of a type can have this character: letters, digits, and what joins them.</summary>
    private static bool IsInTypeName(char character) => char.IsLetterOrDigit(character) || character is '.' or '_' or '+' or '`';

    private static string? Cut(string? text, int longest) => text?.Length > longest ? text[..longest] : text;

    /// <summary>
    /// Cuts a text and takes the control characters out of it, so that it cannot forge lines in a log or move the cursor
    /// of a console.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="longest">The most characters to keep.</param>
    /// <param name="keepLines">Whether line breaks and tabs stay.</param>
    private static string? Clean(string? text, int longest, bool keepLines)
    {
        text = Cut(text, longest);
        if (text is null || !text.Any(Unwanted))
        {
            return text;
        }

        var clean = new StringBuilder(text.Length);
        foreach (char character in text)
        {
            if (!Unwanted(character))
            {
                clean.Append(character);
            }
        }

        return clean.ToString();

        // Unicode has a line and a paragraph separator that are not control characters.
        bool Unwanted(char character) =>
            !(keepLines && character is '\r' or '\n' or '\t')
            && (char.IsControl(character) || char.GetUnicodeCategory(character) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);
    }
}
