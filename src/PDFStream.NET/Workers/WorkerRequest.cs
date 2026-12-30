using System.Globalization;

namespace PDFStream.NET.Workers;

/// <summary>What the parent asks of a worker, apart from the bytes of the PDF.</summary>
/// <param name="Options">The options, without <see cref="PrintOptions.Worker"/>.</param>
/// <param name="UICulture">The name of the culture that chooses the language of the messages.</param>
/// <param name="Culture">The name of the culture for numbers and dates.</param>
/// <param name="Wanted">What the parent wants to hear besides the result.</param>
internal sealed record WorkerRequest(PrintOptions Options, string UICulture, string Culture, WantedEvents Wanted)
{
    /// <summary>The request for a job of the calling thread.</summary>
    internal static WorkerRequest Of(PrintOptions options, WantedEvents wanted) =>
        new(options, CultureInfo.CurrentUICulture.Name, CultureInfo.CurrentCulture.Name, wanted);

    internal ReadOnlyMemory<byte> Write()
    {
        var content = new ContentWriter();
        content.Write(UICulture);
        content.Write(Culture);
        content.Write((int)Wanted);
        content.Write(Options.PrinterName);
        content.Write(Options.DocumentName);
        content.Write(Options.Password);
        content.Write(Options.Pages);
        content.Write(Options.Copies);
        content.Write((int)Options.Duplex);
        content.Write(Options.Color switch { null => -1, false => 0, true => 1 });
        content.Write((int)Options.Scale);
        content.Write(Options.PaperSource);
        content.Write(Options.OutputFile);
        content.Write(FullPathOf(Options.OutputFile));
        content.Write(Options.MaxPdfBytes);
        content.Write(Options.MaxPagesPerJob);
        return content.Content;
    }

    internal static WorkerRequest Read(byte[] content)
    {
        var reader = new ContentReader(content);
        string uiCulture = reader.ReadText() ?? string.Empty;
        string culture = reader.ReadText() ?? string.Empty;
        var wanted = (WantedEvents)reader.ReadInt32();

        // The initialisers run in the order they are written, which is the order of the values.
        var options = new PrintOptions
        {
            PrinterName = reader.ReadText() ?? string.Empty,
            DocumentName = reader.ReadText(),
            Password = reader.ReadText(),
            Pages = reader.ReadText(),
            Copies = reader.ReadInt32(),
            Duplex = (DuplexMode)reader.ReadInt32(),
            Color = reader.ReadInt32() switch { 0 => false, 1 => true, _ => null },
            Scale = (ScaleMode)reader.ReadInt32(),
            PaperSource = reader.ReadText(),
            OutputFile = reader.ReadText(),
            OutputFileFullPath = reader.ReadText(),
            MaxPdfBytes = reader.ReadInt64(),
            MaxPagesPerJob = reader.ReadInt32(),
        };
        reader.ExpectEnd();
        return new WorkerRequest(options, uiCulture, culture, wanted);
    }

    /// <summary>
    /// The output file as a full path, because the current folder of the worker is another one. A path that has none stays
    /// as it is: the worker then finds the same mistake in it that a job in this process would.
    /// </summary>
    private static string? FullPathOf(string? outputFile)
    {
        try
        {
            return string.IsNullOrWhiteSpace(outputFile) ? null : Path.GetFullPath(outputFile.Trim());
        }
        catch (Exception)
        {
            return null;
        }
    }
}
