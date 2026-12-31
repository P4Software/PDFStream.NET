using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

namespace PDFStream.NET.Tests.Engine;

/// <summary>
/// Checks where Windows may look for the native DLLs the library imports. A service often runs with a current
/// directory and a PATH that others can write to, so neither may ever be searched.
/// </summary>
public sealed class NativeImportTests
{
    /// <summary>The values that switch off Windows' ordinary search order, which includes the current directory and PATH.</summary>
    private const DllImportSearchPath Restricting =
        DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.UserDirectories | DllImportSearchPath.System32 | DllImportSearchPath.SafeDirectories;

    private const DllImportSearchPath ForPdfium =
        DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.UserDirectories | DllImportSearchPath.System32;

    /// <summary>
    /// Goes through every native import of the library, so a new one is checked as soon as it is added. Every DLL
    /// except PDFium counts as one of Windows' own.
    /// </summary>
    [Fact]
    public void No_native_import_searches_the_current_directory_or_PATH()
    {
        Assembly library = typeof(PdfPrinter).Assembly;
        DllImportSearchPath? forAssembly = library.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>()?.Paths;
        const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        List<string> problems = [];
        HashSet<string> libraries = [];
        foreach (MethodInfo method in library.GetTypes().SelectMany(type => type.GetMethods(All)))
        {
            if (method.GetCustomAttribute<DllImportAttribute>() is not { } import)
            {
                continue;
            }

            libraries.Add(import.Value);

            // As .NET does it: the attribute of the method replaces the one of the assembly, they are not added up.
            DllImportSearchPath? paths = method.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>()?.Paths ?? forAssembly;
            string name = $"{method.DeclaringType}.{method.Name} ({import.Value}, {paths?.ToString() ?? "no search path"})";
            if (paths is not { } value || (value & Restricting) == 0)
            {
                problems.Add($"{name} is searched for in the current directory and in PATH.");
            }
            else if (value.HasFlag(DllImportSearchPath.UseDllDirectoryForDependencies))
            {
                problems.Add($"{name}: Windows refuses UseDllDirectoryForDependencies for a name without a path, and .NET then uses the ordinary search order.");
            }
            else if (value != (import.Value == "pdfium" ? ForPdfium : DllImportSearchPath.System32))
            {
                problems.Add($"{name}: a DLL of Windows may come from System32 only, and pdfium.dll only from {ForPdfium}.");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));

        // Without this, a search that finds no import at all would pass.
        Assert.Superset(new HashSet<string> { "gdi32.dll", "kernel32.dll", "pdfium", "winspool.drv" }, libraries);
    }
}
