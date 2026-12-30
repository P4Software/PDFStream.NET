using System.Globalization;
using System.Resources;

namespace PDFStream.NET.TestPrint;

/// <summary>
/// Every text the program shows, read by name from the resource files <c>Resources/Strings.resx</c> (English) and
/// <c>Resources/Strings.es.resx</c> (Spanish), in the language of <see cref="CultureInfo.CurrentUICulture"/> at
/// that moment. A text that a person can read is never written in the code itself, so it always exists in both.
/// </summary>
internal static class Texts
{
    /// <summary>Finds the texts. English is inside the program itself, Spanish in its <c>es</c> satellite assembly.</summary>
    private static readonly ResourceManager Resources = new("PDFStream.NET.TestPrint.Resources.Strings", typeof(Texts).Assembly);

    /// <summary>Returns a text as it is.</summary>
    /// <param name="name">Its name in the resource files. The tests check that every name used in the code exists.</param>
    internal static string Get(string name) =>
        Resources.GetString(name, CultureInfo.CurrentUICulture)
        ?? throw new MissingManifestResourceException($"The text '{name}' is missing.");

    /// <summary>Returns a text with its placeholders filled in. Numbers are plain digits in every language.</summary>
    /// <param name="name">Its name in the resource files.</param>
    /// <param name="values">What goes into <c>{0}</c>, <c>{1}</c> and so on.</param>
    internal static string Format(string name, params object[] values) =>
        string.Format(CultureInfo.InvariantCulture, Get(name), values);
}
