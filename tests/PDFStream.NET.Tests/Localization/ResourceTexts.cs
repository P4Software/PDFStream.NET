using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using Xunit;

namespace PDFStream.NET.Tests.Localization;

/// <summary>Reads all texts of one language from an assembly's resources, and holds the checks every text must pass.</summary>
internal static partial class ResourceTexts
{
    /// <summary>The name of the library's message texts inside its assembly.</summary>
    public const string Library = "PDFStream.NET.Resources.Strings";

    /// <summary>
    /// Every text of exactly the given language. A language without its own file gives an error here, never the
    /// English texts, so a lost satellite assembly cannot pass as "translated".
    /// </summary>
    /// <param name="baseName">The name of the resources, for example <see cref="Library"/>.</param>
    /// <param name="assembly">The assembly they belong to.</param>
    /// <param name="culture">Empty for the English texts, <c>es</c> for the Spanish ones.</param>
    public static SortedDictionary<string, string> Read(string baseName, Assembly assembly, string culture)
    {
        ResourceSet? set = new ResourceManager(baseName, assembly)
            .GetResourceSet(CultureInfo.GetCultureInfo(culture), createIfNotExists: true, tryParents: false);
        Assert.True(set is not null, $"{assembly.GetName().Name} has no texts for the culture '{culture}'.");

        var texts = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in set)
        {
            texts.Add((string)entry.Key, (string)entry.Value!);
        }

        return texts;
    }

    /// <summary>
    /// Checks that both languages have the same texts: the same names, nothing empty, the same placeholders in each
    /// pair, and a Spanish text that is not a copy of the English one.
    /// </summary>
    public static void AssertSameTextsInBothLanguages(string baseName, Assembly assembly)
    {
        SortedDictionary<string, string> english = Read(baseName, assembly, "");
        SortedDictionary<string, string> spanish = Read(baseName, assembly, "es");

        Assert.NotEmpty(english);
        Assert.Equal(english.Keys, spanish.Keys);
        foreach ((string name, string text) in english)
        {
            string translated = spanish[name];
            Assert.False(string.IsNullOrWhiteSpace(text), $"{name} is empty in English.");
            Assert.False(string.IsNullOrWhiteSpace(translated), $"{name} is empty in Spanish.");
            Assert.True(text != translated, $"{name} is not translated: {text}");
            Assert.True(
                Placeholders(text).SetEquals(Placeholders(translated)),
                $"{name} has other placeholders in Spanish ({string.Join(", ", Placeholders(translated))}) than in English ({string.Join(", ", Placeholders(text))}).");
        }
    }

    private static HashSet<string> Placeholders(string text) => Placeholder().Matches(text).Select(m => m.Value).ToHashSet();

    /// <summary>A placeholder such as <c>{0}</c>.</summary>
    [GeneratedRegex(@"\{\d+\}")]
    public static partial Regex Placeholder();
}
