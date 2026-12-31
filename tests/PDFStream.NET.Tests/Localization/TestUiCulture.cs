using System.Globalization;
using PDFStream.NET.Tests.Localization;
using Xunit.Sdk;
using Xunit.v3;

[assembly: TestPipelineStartup(typeof(TestUiCulture))]

namespace PDFStream.NET.Tests.Localization;

/// <summary>
/// Pins the UI language of the whole test run to English, in this one place.
/// </summary>
/// <remarks>
/// <para>
/// The library and the sample write their messages in the language of <see cref="CultureInfo.CurrentUICulture"/>,
/// which is the display language of Windows unless a program sets it. Many tests assert exact English texts, so
/// without this they would fail on a PC with Spanish Windows.
/// </para>
/// <para>
/// <see cref="CultureInfo.DefaultThreadCurrentUICulture"/> covers every thread that has no UI culture of its own,
/// whenever it was created. It is set in xUnit's pipeline startup, before tests are discovered or run, and not in
/// a module initializer: Microsoft Testing Platform starts after a module initializer and sets the same property
/// when DOTNET_CLI_UI_LANGUAGE or TESTINGPLATFORM_UI_LANGUAGE names a language, which undoes the pin. The culture for
/// numbers and dates (<see cref="CultureInfo.CurrentCulture"/>) is not touched. A test that wants another language
/// uses <see cref="UiCulture"/>.
/// </para>
/// </remarks>
public sealed class TestUiCulture : ITestPipelineStartup
{
    /// <summary>The UI language every test starts with.</summary>
    private const string Pinned = "en";

    /// <inheritdoc />
    public ValueTask StartAsync(IMessageSink diagnosticMessageSink)
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(Pinned);
        return default;
    }

    /// <inheritdoc />
    public ValueTask StopAsync() => default;
}

/// <summary>Runs code under another UI language and always puts the previous one back.</summary>
internal static class UiCulture
{
    /// <summary>Runs the code with the given UI culture on the current thread and returns its result.</summary>
    /// <param name="name">The culture name, for example <c>es-PA</c>; empty is the invariant culture.</param>
    /// <param name="code">The code to run. It must not be asynchronous.</param>
    public static T Run<T>(string name, Func<T> code)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
        try
        {
            return code();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
