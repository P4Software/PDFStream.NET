using Xunit;

namespace PDFStream.NET.Tests.Localization;

/// <summary>Finds files of the repository for the tests that compare them with the code.</summary>
internal static class RepositoryFiles
{
    /// <summary>
    /// The full path of a file or folder in the repository, found by going up from the test program to the folder
    /// with the solution. Skips the calling test, with the reason, when the tests were copied out of a repository.
    /// </summary>
    /// <param name="relativePath">The path from the repository root.</param>
    public static string Locate(string relativePath)
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "PDFStream.NET.sln")))
        {
            folder = folder.Parent;
        }

        Assert.SkipWhen(folder is null, $"The tests do not run from inside the repository ({AppContext.BaseDirectory}), so {relativePath} cannot be read.");
        return Path.Combine(folder.FullName, relativePath);
    }
}
