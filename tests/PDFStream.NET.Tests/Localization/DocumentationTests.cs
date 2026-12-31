using System.Text.RegularExpressions;
using Xunit;

namespace PDFStream.NET.Tests.Localization;

/// <summary>
/// Keeps the documentation and the messages together: a changed or new message text fails here until the pages
/// that quote it are changed as well.
/// </summary>
public sealed class DocumentationTests
{
    /// <summary>Each message is one quote line of the page, the Spanish one marked "In Spanish:".</summary>
    [Theory]
    [InlineData("", "> ")]
    [InlineData("es", "> In Spanish: ")]
    public void Troubleshooting_page_quotes_every_message(string culture, string start) =>
        AssertQuoted("docs/troubleshooting.md", culture, "^" + Regex.Escape(start), "$");

    /// <summary>The usage guide lists the English messages, each in the last cell of a table row.</summary>
    [Fact]
    public void Usage_guide_lists_every_English_message() =>
        AssertQuoted("docs/usage.md", "", @"^\|.* \| ", @" \|$");

    /// <summary>
    /// Checks that every message fills a whole line (or cell) of a page. The variable parts are written on the page
    /// as a name in angle brackets, so only the fixed parts between them are compared, in order.
    /// </summary>
    private static void AssertQuoted(string page, string culture, string before, string after)
    {
        string[] lines = File.ReadAllLines(RepositoryFiles.Locate(page))
            .Select(l => l.Replace("&lt;", "<").Replace("&gt;", ">"))
            .ToArray();

        foreach ((string name, string text) in ResourceTexts.Read(ResourceTexts.Library, typeof(Messages).Assembly, culture))
        {
            string pattern = before + string.Join("<[^<>]+>", ResourceTexts.Placeholder().Split(text).Select(Regex.Escape)) + after;
            Assert.True(
                lines.Any(l => Regex.IsMatch(l, pattern)),
                $"{page} does not quote the message {name} as it is now: {text}");
        }
    }
}
