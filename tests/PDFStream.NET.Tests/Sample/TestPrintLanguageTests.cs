using System.Globalization;
using System.Text.RegularExpressions;
using PDFStream.NET.Tests.Localization;
using PDFStream.NET.TestPrint;
using Xunit;

namespace PDFStream.NET.Tests.Sample;

/// <summary>Tests that the test-print sample speaks English and Spanish, and how it chooses.</summary>
public sealed class TestPrintLanguageTests
{
    private const string SampleTexts = "PDFStream.NET.TestPrint.Resources.Strings";

    // One word per line that only the English texts have; none of them is a setting name or a value.
    private static readonly string[] EnglishWords = ["printed", "Printer:", "Checking", "Problem:", "file", "next", "would", "sent"];

    /// <summary>Runs the program on a settings file, with a print step that fails the way the library does.</summary>
    private static (int Exit, string Text) Run(string windowsLanguage, string settings, bool withPdf = true)
    {
        using ProgramFolder folder = new();
        if (withPdf)
        {
            folder.CreateFile("test.pdf");
        }

        folder.WriteSettings(settings);
        FakeConsole io = new();
        TestPrintApp app = new(io, folder.Path, () => ["Office Laser"], (_, _) => PrintResult.Failure(PrintStatus.FileNotFound, details: "Technical (test)"));

        int exit = UiCulture.Run(windowsLanguage, app.RunAndWait);
        return (exit, io.Text.Replace(folder.Path, "FOLDER"));
    }

    private static string Settings(string language, bool really = false) =>
        $$"""{ "Language": "{{language}}", "PrinterName": "Office Laser", "ReallyPrint": {{(really ? "true" : "false")}} }""";

    [Fact]
    public void Both_languages_have_the_same_texts_with_the_same_placeholders() =>
        ResourceTexts.AssertSameTextsInBothLanguages(SampleTexts, typeof(TestPrintApp).Assembly);

    /// <summary>
    /// Compares the names in the sample's code with those in its resource files. A misspelt name would only show when
    /// that line runs, and some lines (such as the last error text in Program.cs) are not reached by a test.
    /// </summary>
    [Fact]
    public void Every_text_the_code_asks_for_exists_and_every_text_is_used()
    {
        string code = string.Concat(Directory.GetFiles(RepositoryFiles.Locate("samples/PDFStream.NET.TestPrint"), "*.cs").Select(File.ReadAllText));
        IEnumerable<string> asked = Regex.Matches(code, """(?:Texts\.(?:Get|Format)\(|AddComment\(lines, |AddSetting\(lines, |Texts\.Format\(\s+)"(\w+)["]""")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .Order(StringComparer.Ordinal);

        Assert.Equal(ResourceTexts.Read(SampleTexts, typeof(TestPrintApp).Assembly, "").Keys, asked);
    }

    [Fact]
    public void Spanish_Windows_gives_a_Spanish_dry_run()
    {
        (int exit, string text) = Run("es-PA", Settings(""));

        Assert.Equal(0, exit);
        Assert.StartsWith("Prueba de impresión de PDFStream.NET", text);
        Assert.Contains("Correcto: la impresora \"Office Laser\" está instalada.", text);
        Assert.Contains("PRUEBA SIN IMPRIMIR", text);
        Assert.Contains("todas las páginas", text);
        Assert.Contains("\"ReallyPrint\": true", text);
        Assert.All(EnglishWords, word => Assert.DoesNotContain(word, text));
    }

    [Fact]
    public void A_dry_run_in_Spanish_describes_the_separate_process_in_Spanish()
    {
        (_, string text) = Run("es-PA", """{ "PrinterName": "Office Laser", "SeparateProcess": true, "MemoryLimitMB": 256 }""");
        (_, string wrong) = Run("es-PA", """{ "PrinterName": "Office Laser", "SeparateProcess": true, "MemoryLimitMB": 1, "TimeLimitSeconds": -1 }""");

        Assert.Contains("Proceso:           un proceso aparte (límite de memoria: hasta 256 MB; límite de tiempo: ninguno)", text);
        Assert.Contains("MemoryLimitMB debe ser 0 (sin límite) o al menos 128", wrong);
        Assert.Contains("TimeLimitSeconds debe ser 0 (sin límite) o más", wrong);
    }

    [Theory]
    [InlineData("en", "es", "NO se imprimió", "Detalles: Technical (test)")]
    [InlineData("en-US", "es-PA", "NO se imprimió", "Detalles: Technical (test)")]
    [InlineData("es", "en", "was NOT printed", "Details: Technical (test)")]
    [InlineData("es", "fr", "was NOT printed", "Details: Technical (test)")]
    public void Language_setting_wins_over_the_language_of_Windows_for_the_program_and_the_library(string windows, string setting, string own, string details)
    {
        string libraryMessage = UiCulture.Run(setting, () => Messages.For(PrintStatus.FileNotFound));

        (int exit, string text) = Run(windows, Settings(setting, really: true));

        Assert.Equal(1, exit);
        Assert.StartsWith(setting.StartsWith("es", StringComparison.Ordinal) ? "Prueba de impresión" : "PDFStream.NET test print", text);
        Assert.Contains(own, text);
        Assert.Contains(libraryMessage, text);
        Assert.Contains(details, text);
    }

    [Fact]
    public void Running_the_program_leaves_the_language_of_the_caller_alone()
    {
        CultureInfo before = CultureInfo.CurrentUICulture;

        using ProgramFolder folder = new();
        folder.WriteSettings(Settings("es"));
        CultureInfo? atKeyPress = null;
        TestPrintApp app = new(new KeyConsole(() => atKeyPress = CultureInfo.CurrentUICulture), folder.Path, () => [], (_, _) => throw new InvalidOperationException());

        app.Run();
        Assert.Equal(before, CultureInfo.CurrentUICulture);

        // The "press any key" line comes last and still has to be in the chosen language.
        app.RunAndWait();
        Assert.Equal("es", atKeyPress?.Name);
        Assert.Equal(before, CultureInfo.CurrentUICulture);
    }

    /// <summary>A console that ignores the text and tells when the program waits for a key.</summary>
    private sealed class KeyConsole(Action keyWait) : IConsoleIo
    {
        public void WriteLine(string text = "")
        {
        }

        public void WaitForKey() => keyWait();
    }

    [Theory]
    [InlineData("en", "Spanish", "Problem: Language is \"Spanish\"")]
    [InlineData("en", "zz", "Problem: Language is \"zz\"")]
    [InlineData("en", "not a language", "Problem: Language is \"not a language\"")]
    [InlineData("es", "Espanol", "Problema: Language es \"Espanol\"")]
    public void Unknown_language_is_reported_together_with_the_other_problems(string windows, string setting, string expected)
    {
        (int exit, string text) = Run(windows, Settings(setting, really: true), withPdf: false);

        Assert.Equal(1, exit);
        Assert.Contains(expected, text);
        Assert.Contains("test.pdf", text);
        Assert.DoesNotContain("Technical (test)", text); // nothing was sent
        Assert.DoesNotContain("Exception", text);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    public void Starter_file_is_valid_settings_with_the_same_defaults_in_both_languages(string language)
    {
        string text = UiCulture.Run(language, SettingsFile.CreateStarterContent);
        string[] lines = text.Split(Environment.NewLine).Select(l => l.Trim()).ToArray();

        // The keys, in order, each explained by a comment above it that starts with its name.
        string[] keys = lines.Where(l => l.StartsWith('"')).Select(l => l.Split('"')[1]).ToArray();
        Assert.Equal(SettingsFile.Keys, keys);
        foreach (string key in keys)
        {
            int comment = Array.FindIndex(lines, l => l.StartsWith($"// {key}:", StringComparison.Ordinal));
            Assert.True(comment >= 0 && comment < Array.FindIndex(lines, l => l.StartsWith($"\"{key}\":", StringComparison.Ordinal)), key);
        }

        TestPrintSettings read = SettingsFile.Parse(text);
        TestPrintSettings defaults = new();
        Assert.Equal(defaults.Language, read.Language);
        Assert.Equal(defaults.PrinterName, read.PrinterName);
        Assert.Equal(defaults.PdfFile, read.PdfFile);
        Assert.Equal(defaults.Copies, read.Copies);
        Assert.Equal(defaults.Pages, read.Pages);
        Assert.Equal(defaults.OutputFile, read.OutputFile);
        Assert.Equal((defaults.SeparateProcess, defaults.MemoryLimitMB, defaults.TimeLimitSeconds), (read.SeparateProcess, read.MemoryLimitMB, read.TimeLimitSeconds));
        Assert.Equal(defaults.ReallyPrint, read.ReallyPrint);
        Assert.Equal(string.Empty, read.Language);
        Assert.False(read.ReallyPrint);
    }

    [Fact]
    public void First_run_on_Spanish_Windows_writes_the_explanations_in_Spanish()
    {
        using ProgramFolder folder = new();

        SettingsLoadResult result = UiCulture.Run("es-MX", () => SettingsFile.Load(folder.Path));

        Assert.Equal(SettingsOutcome.Created, result.Outcome);
        Assert.StartsWith("Esta es la primera vez", result.Message);
        Assert.Contains("// PrinterName: la impresora que se va a usar", File.ReadAllText(folder.SettingsPath));
    }

    [Fact]
    public void Missing_and_null_language_mean_the_language_of_Windows()
    {
        Assert.Equal(string.Empty, SettingsFile.Parse("{ }").Language);
        Assert.Equal(string.Empty, SettingsFile.Parse("""{ "Language": null }""").Language);
        Assert.Equal("es", SettingsFile.Parse("""{ "language": " es " }""").Language);
    }
}
