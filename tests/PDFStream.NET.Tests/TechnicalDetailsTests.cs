using System.ComponentModel;
using System.Runtime.InteropServices;
using Xunit;

namespace PDFStream.NET.Tests;

/// <summary>Tests <see cref="TechnicalDetails"/>, which writes the text of <see cref="PrintResult.Details"/>.</summary>
public sealed class TechnicalDetailsTests
{
    /// <summary>An exception from outside the library whose own text cannot be read.</summary>
    private sealed class UnreadableException : Exception
    {
        public override string Message => throw new InvalidOperationException("No message for you.");
    }

    /// <summary>An exception whose text is blank.</summary>
    private sealed class BlankException : Exception
    {
        public override string ToString() => "  ";
    }

    /// <summary>A caught exception is described with its type, message, inner exception and stack trace.</summary>
    [Fact]
    public void Exception_is_described_with_type_message_inner_exception_and_stack_trace()
    {
        Exception caught;
        try
        {
            throw new InvalidOperationException("The outer failure.", new IOException("The inner failure."));
        }
        catch (InvalidOperationException ex)
        {
            caught = ex;
        }

        string details = TechnicalDetails.Of(caught);

        Assert.Contains("System.InvalidOperationException", details);
        Assert.Contains("The outer failure.", details);
        Assert.Contains("System.IO.IOException", details);
        Assert.Contains("The inner failure.", details);
        Assert.Contains(nameof(Exception_is_described_with_type_message_inner_exception_and_stack_trace), details);
    }

    /// <summary>The error code of a Windows exception is in its description, so the helper does not have to add it.</summary>
    [Fact]
    public void Windows_exception_is_described_with_its_error_code()
    {
        Assert.Contains("1801", TechnicalDetails.Of(new Win32Exception(1801)));
        Assert.Contains("0x80070005", TechnicalDetails.Of(new ExternalException("Refused.", unchecked((int)0x80070005))), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>An exception that cannot describe itself, or describes itself with nothing, is named by its type and never throws.</summary>
    [Fact]
    public void Exception_without_a_readable_text_is_named_by_its_type()
    {
        Assert.Contains(nameof(UnreadableException), TechnicalDetails.Of(new UnreadableException()));
        Assert.Contains(nameof(BlankException), TechnicalDetails.Of(new BlankException()));
    }

    /// <summary>A Win32 error code becomes one line with the call, the code and the text Windows has for it (in its own language).</summary>
    [Fact]
    public void Win32_error_is_one_line_with_the_call_the_code_and_the_text_of_Windows()
    {
        string? details = TechnicalDetails.OfWin32Error("OpenPrinter", 5);

        Assert.Equal($"OpenPrinter failed with Win32 error 5 ({new Win32Exception(5).Message})", details);
        Assert.DoesNotContain('\n', details!);
    }

    /// <summary>Error code 0 means that no error is known, so there is nothing to describe.</summary>
    [Fact]
    public void Win32_error_zero_gives_no_details()
    {
        Assert.Null(TechnicalDetails.OfWin32Error("OpenPrinter", 0));
    }
}
