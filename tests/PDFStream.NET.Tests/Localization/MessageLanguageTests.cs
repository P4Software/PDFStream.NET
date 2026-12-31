using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace PDFStream.NET.Tests.Localization;

/// <summary>Tests that every message exists in English and Spanish and that the UI culture chooses between them.</summary>
public sealed class MessageLanguageTests
{
    private const string EnglishOk = "The document was printed. All requested pages were sent to the printer.";
    private const string SpanishOk = "El documento se imprimió. Todas las páginas solicitadas se enviaron a la impresora.";

    [Fact]
    public void Both_languages_have_the_same_messages_with_the_same_placeholders() =>
        ResourceTexts.AssertSameTextsInBothLanguages(ResourceTexts.Library, typeof(Messages).Assembly);

    [Fact]
    public void Every_status_has_a_standard_message_in_both_languages()
    {
        foreach (PrintStatus status in Enum.GetValues<PrintStatus>())
        {
            string english = UiCulture.Run("en", () => Messages.For(status));
            string spanish = UiCulture.Run("es", () => Messages.For(status));

            Assert.False(string.IsNullOrWhiteSpace(english), $"{status} has no English message.");
            Assert.False(string.IsNullOrWhiteSpace(spanish), $"{status} has no Spanish message.");
            Assert.True(english != spanish, $"{status} has the same message in both languages: {english}");
        }
    }

    /// <summary>
    /// Calls every message method there is, so a new one that writes its text in the code, or reads a name that
    /// does not exist, fails here. It also finds a text in the resource files that no method uses any more.
    /// </summary>
    [Fact]
    public void Every_message_method_gives_the_Spanish_text_under_es()
    {
        SortedDictionary<string, string> texts = ResourceTexts.Read(ResourceTexts.Library, typeof(Messages).Assembly, "es");
        var used = new HashSet<string>();

        MethodInfo[] methods = typeof(Messages)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(m => m.IsAssembly && m.ReturnType == typeof(string) && m.Name != nameof(Messages.For))
            .ToArray();
        Assert.NotEmpty(methods);

        foreach (MethodInfo method in methods)
        {
            // A list is tried empty and filled, because an empty one can have a text of its own.
            foreach (bool filled in new[] { false, true })
            {
                object[] arguments = method.GetParameters().Select(p => Sample(p.ParameterType, filled)).ToArray();
                string message = UiCulture.Run("es", () => (string)method.Invoke(null, arguments)!);

                string? name = texts.Keys.FirstOrDefault(k => IsFilledIn(texts[k], message));
                Assert.True(name is not null, $"{method.Name} does not give a Spanish text: {message}");
                used.Add(name);
            }
        }

        Assert.Equal(texts.Keys, used.Order(StringComparer.Ordinal));
    }

    private static object Sample(Type type, bool filled) =>
        type == typeof(string) ? "Value"
        : type == typeof(int) ? 7
        : type == typeof(long) ? 7L
        : type == typeof(Int128) ? (object)(Int128)7
        : type == typeof(IReadOnlyList<string>) ? (filled ? new[] { "Tray 1" } : Array.Empty<string>())
        : throw new NotSupportedException($"Add a sample value for {type}.");

    /// <summary>Whether a message is the given text with something in place of each placeholder.</summary>
    private static bool IsFilledIn(string text, string message)
    {
        IEnumerable<string> fixedParts = ResourceTexts.Placeholder().Split(text).Select(Regex.Escape);
        return Regex.IsMatch(message, "^" + string.Join(".+", fixedParts) + "$");
    }

    [Theory]
    [InlineData("es", SpanishOk)]
    [InlineData("es-PA", SpanishOk)]
    [InlineData("es-MX", SpanishOk)]
    [InlineData("es-ES", SpanishOk)]
    [InlineData("en", EnglishOk)]
    [InlineData("en-GB", EnglishOk)]
    [InlineData("fr", EnglishOk)]
    [InlineData("", EnglishOk)]
    public void Any_Spanish_culture_gives_Spanish_and_every_other_one_English(string culture, string expected) =>
        Assert.Equal(expected, UiCulture.Run(culture, () => Messages.Ok()));

    [Fact]
    public void Spanish_messages_contain_the_values_unchanged()
    {
        const string printer = "Impresora \"Almacén\" {0}";
        const string path = @"C:\Informes\año 2026\salida.pdf";
        string[] trays = ["Tray 1", "Bandeja \"B\"", "{1}"];

        string paused = UiCulture.Run("es", () => Messages.PrinterPaused(printer));
        string output = UiCulture.Run("es", () => Messages.InvalidOutputFile(path));
        string source = UiCulture.Run("es", () => Messages.UnknownPaperSource("Tray 9", trays));

        Assert.StartsWith($"La impresora \"{printer}\" está en pausa", paused);
        Assert.StartsWith($"No se puede usar el archivo de salida \"{path}\".", output);
        Assert.StartsWith("El origen del papel \"Tray 9\" no está disponible en esta impresora.", source);
        Assert.Contains("son: Tray 1, Bandeja \"B\", {1}. Use", source);
    }

    /// <summary>A page number is plain digits in both languages, whatever the culture for numbers is.</summary>
    [Fact]
    public void Page_numbers_are_plain_digits_in_both_languages()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");
        try
        {
            Assert.StartsWith("Page 12345 of the PDF", UiCulture.Run("en", () => Messages.PageFailed(12345)));
            Assert.StartsWith("No se pudo dibujar la página 12345 del PDF", UiCulture.Run("es", () => Messages.PageFailed(12345)));
            Assert.StartsWith("No se pudo imprimir la página 12345:", UiCulture.Run("es", () => Messages.PageTooLarge(12345)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
