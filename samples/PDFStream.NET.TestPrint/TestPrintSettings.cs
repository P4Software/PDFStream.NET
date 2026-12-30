using System.Globalization;
using System.Text.Json;

namespace PDFStream.NET.TestPrint;

/// <summary>
/// What the person can set in <c>settings.json</c>. Every property has a safe default, so a file that
/// leaves a key out still works, and the default of <see cref="ReallyPrint"/> is the safe one: a dry run.
/// </summary>
public sealed class TestPrintSettings
{
    /// <summary>
    /// The language of the program and of the library's messages it shows, as a culture name: <c>es</c> for Spanish,
    /// <c>en</c> for English. Empty (the default) means the display language of Windows. It exists because Windows is
    /// often installed in English where the person at the keyboard reads Spanish.
    /// </summary>
    public string Language { get; init; } = string.Empty;

    /// <summary>The printer to print to, exactly as Windows lists it. Empty means "show me the list of printers".</summary>
    public string PrinterName { get; init; } = string.Empty;

    /// <summary>The PDF to print. A relative path is resolved next to the program.</summary>
    public string PdfFile { get; init; } = "test.pdf";

    /// <summary>How many copies to print; must be at least 1.</summary>
    public int Copies { get; init; } = 1;

    /// <summary>The pages to print, for example <c>1-3, 5</c>. Empty means every page.</summary>
    public string Pages { get; init; } = string.Empty;

    /// <summary>The file to write instead of printing on paper, for printers such as Microsoft Print to PDF. Empty means none.</summary>
    public string OutputFile { get; init; } = string.Empty;

    /// <summary>
    /// <see langword="true"/> prints in a process of its own, a second start of this program that ends with the job, so
    /// that a damaged PDF cannot end this one. <see langword="false"/> (the default) prints in this process.
    /// </summary>
    public bool SeparateProcess { get; init; }

    /// <summary>The most memory the separate process may use, in megabytes; 0 (the default) means no limit.</summary>
    public int MemoryLimitMB { get; init; }

    /// <summary>The longest the separate process may take, in seconds; 0 (the default) means no limit.</summary>
    public int TimeLimitSeconds { get; init; }

    /// <summary>
    /// <see langword="false"/> (the default) is a dry run that only checks and reports; <see langword="true"/>
    /// really sends the PDF to the printer.
    /// </summary>
    public bool ReallyPrint { get; init; }
}

/// <summary>How reading <c>settings.json</c> ended.</summary>
public enum SettingsOutcome
{
    /// <summary>The file existed and was read.</summary>
    Loaded,

    /// <summary>The file did not exist, so a commented starter file was created. Nothing else should run yet.</summary>
    Created,

    /// <summary>The file could not be read or created; <see cref="SettingsLoadResult.Message"/> says why and what to do.</summary>
    Invalid,
}

/// <summary>The result of <see cref="SettingsFile.Load"/>.</summary>
/// <param name="Outcome">How reading ended.</param>
/// <param name="Settings">The settings; only set when <paramref name="Outcome"/> is <see cref="SettingsOutcome.Loaded"/>.</param>
/// <param name="Message">A plain-language explanation for <see cref="SettingsOutcome.Created"/> and <see cref="SettingsOutcome.Invalid"/>; empty when loaded.</param>
/// <param name="Path">The full path of <c>settings.json</c>.</param>
public sealed record SettingsLoadResult(SettingsOutcome Outcome, TestPrintSettings? Settings, string Message, string Path);

/// <summary>Reads <c>settings.json</c> next to the program and creates a commented starter file when it is missing.</summary>
public static class SettingsFile
{
    /// <summary>The file name, always looked up next to the program.</summary>
    public const string FileName = "settings.json";

    /// <summary>The names of every setting, in the order they appear in the starter file.</summary>
    public static readonly IReadOnlyList<string> Keys =
        new[] { "Language", "PrinterName", "PdfFile", "Copies", "Pages", "OutputFile", "SeparateProcess", "MemoryLimitMB", "TimeLimitSeconds", "ReallyPrint" };

    /// <summary>
    /// The text written on the first run, with its comments in the language of
    /// <see cref="CultureInfo.CurrentUICulture"/>. It is put together from lines (not a serialised object) because
    /// JSON has no comments of its own and the comments are the documentation for the person editing it. The setting
    /// names and their values are the same in every language.
    /// </summary>
    /// <returns>The text of the starter file.</returns>
    public static string CreateStarterContent()
    {
        var lines = new List<string> { "{" };
        AddComment(lines, "StarterIntro");
        AddSetting(lines, "StarterLanguage", """
            "Language": "",
            """);
        AddSetting(lines, "StarterPrinterName", """
            "PrinterName": "",
            """);
        AddSetting(lines, "StarterPdfFile", """
            "PdfFile": "test.pdf",
            """);
        AddSetting(lines, "StarterCopies", """
            "Copies": 1,
            """);
        AddSetting(lines, "StarterPages", """
            "Pages": "",
            """);
        AddSetting(lines, "StarterOutputFile", """
            "OutputFile": "",
            """);
        AddSetting(lines, "StarterSeparateProcess", """
            "SeparateProcess": false,
            """);
        AddSetting(lines, "StarterMemoryLimitMB", """
            "MemoryLimitMB": 0,
            """);
        AddSetting(lines, "StarterTimeLimitSeconds", """
            "TimeLimitSeconds": 0,
            """);
        AddSetting(lines, "StarterReallyPrint", """
            "ReallyPrint": false
            """);
        lines.Add("}");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Adds an empty line, a setting's explanation and the setting itself.</summary>
    /// <param name="lines">The lines of the file so far.</param>
    /// <param name="textName">The name of the explanation in the resource files.</param>
    /// <param name="setting">The setting with its default value, as JSON.</param>
    private static void AddSetting(List<string> lines, string textName, string setting)
    {
        lines.Add(string.Empty);
        AddComment(lines, textName);
        lines.Add("  " + setting);
    }

    /// <summary>Adds a text from the resource files as comment lines.</summary>
    /// <param name="lines">The lines of the file so far.</param>
    /// <param name="textName">The name of the text in the resource files.</param>
    private static void AddComment(List<string> lines, string textName)
    {
        // Every line of the text needs its own //, or the file would no longer be readable settings.
        foreach (string line in Texts.Get(textName).ReplaceLineEndings("\n").Split('\n'))
        {
            lines.Add("  // " + line);
        }
    }

    /// <summary>
    /// Reads the options with the leniency a hand-edited file needs: // comments are skipped, a comma
    /// after the last item is accepted and key names may use any capitalisation.
    /// </summary>
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Reads the text of a settings file. Throws <see cref="JsonException"/> when the text is not valid settings.</summary>
    /// <param name="json">The text of the file.</param>
    /// <returns>The settings, with defaults for anything left out.</returns>
    public static TestPrintSettings Parse(string json)
    {
        TestPrintSettings? read = JsonSerializer.Deserialize<TestPrintSettings>(json, ReadOptions);
        if (read is null)
        {
            // A file that holds only the word null deserialises to nothing at all.
            throw new JsonException("The file does not contain any settings.");
        }

        // A key set to null in the file bypasses the property defaults; fall back to them here so the
        // rest of the program never meets a null text.
        TestPrintSettings defaults = new();
        return new TestPrintSettings
        {
            Language = (read.Language ?? defaults.Language).Trim(),
            PrinterName = Unquote(read.PrinterName ?? defaults.PrinterName),
            PdfFile = Unquote(read.PdfFile ?? defaults.PdfFile),
            Copies = read.Copies,
            Pages = (read.Pages ?? defaults.Pages).Trim(),
            OutputFile = Unquote(read.OutputFile ?? defaults.OutputFile),
            SeparateProcess = read.SeparateProcess,
            MemoryLimitMB = read.MemoryLimitMB,
            TimeLimitSeconds = read.TimeLimitSeconds,
            ReallyPrint = read.ReallyPrint,
        };
    }

    /// <summary>
    /// Trims a text and removes ONE pair of matching surrounding quotes (double or single). Explorer's
    /// "Copy as path" puts double quotes around a path, and people paste them into the file as they are;
    /// a path that really starts with a quote character does not exist, so removing them is always safe.
    /// </summary>
    /// <param name="value">The text from the settings file.</param>
    /// <returns>The text without whitespace around it and without one pair of surrounding quotes.</returns>
    private static string Unquote(string value)
    {
        string text = value.Trim();
        if (text.Length >= 2 && (text[0] == '"' || text[0] == '\'') && text[^1] == text[0])
        {
            text = text[1..^1].Trim();
        }

        return text;
    }

    /// <summary>Loads <c>settings.json</c> from the folder, creating the commented starter file first if it is missing.</summary>
    /// <param name="folder">The folder of the program.</param>
    /// <returns>What happened, with a plain-language message when the program cannot go on.</returns>
    public static SettingsLoadResult Load(string folder)
    {
        string path = System.IO.Path.Combine(folder, FileName);

        if (!File.Exists(path))
        {
            try
            {
                File.WriteAllText(path, CreateStarterContent(), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new SettingsLoadResult(SettingsOutcome.Invalid, null,
                    Texts.Format("SettingsCannotCreate", path), path);
            }

            return new SettingsLoadResult(SettingsOutcome.Created, null,
                Texts.Format("SettingsCreated", path).ReplaceLineEndings(), path);
        }

        try
        {
            return new SettingsLoadResult(SettingsOutcome.Loaded, Parse(File.ReadAllText(path)), string.Empty, path);
        }
        catch (JsonException ex)
        {
            // Only the line number is shown, never the exception text or a stack trace: they mean nothing to the reader.
            string where = ex.LineNumber is long line ? Texts.Format("SettingsLookNearLine", line + 1) : string.Empty;
            return new SettingsLoadResult(SettingsOutcome.Invalid, null,
                Texts.Format("SettingsUnreadable", path, where), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SettingsLoadResult(SettingsOutcome.Invalid, null,
                Texts.Format("SettingsCannotOpen", path), path);
        }
    }
}
