using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace PDFStream.NET.Workers;

/// <summary>
/// Writes the content of a frame: numbers with the low byte first, and texts as their length in characters (-1 for
/// <see langword="null"/>) followed by the characters as they are in memory, so that every text arrives unchanged.
/// </summary>
internal sealed class ContentWriter
{
    private readonly MemoryStream _content = new();

    internal ReadOnlyMemory<byte> Content => _content.GetBuffer().AsMemory(0, (int)_content.Length);

    internal void Write(int value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        _content.Write(bytes);
    }

    internal void Write(long value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        _content.Write(bytes);
    }

    internal void Write(string? text)
    {
        Write(text?.Length ?? -1);
        _content.Write(MemoryMarshal.AsBytes(text.AsSpan()));
    }
}

/// <summary>
/// Reads what <see cref="ContentWriter"/> wrote. The content is not trusted: whatever it holds, reading it ends in a value
/// or in a <see cref="WorkerProtocolException"/>, and nothing is allocated for a text before its length is checked.
/// </summary>
internal ref struct ContentReader(byte[] content)
{
    private ReadOnlySpan<byte> _rest = content;

    internal int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(Take(sizeof(int)));

    internal long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian(Take(sizeof(long)));

    internal string? ReadText()
    {
        int length = ReadInt32();
        if (length == -1)
        {
            return null;
        }

        // Compared by dividing, because the number of bytes could be too large for an int.
        if (length < 0 || length > _rest.Length / sizeof(char))
        {
            throw new WorkerProtocolException($"A text claims to have {(uint)length} characters, and {_rest.Length} bytes are left.");
        }

        return new string(MemoryMarshal.Cast<byte, char>(Take(length * sizeof(char))));
    }

    /// <summary>Checks that nothing is left.</summary>
    internal readonly void ExpectEnd()
    {
        if (_rest.Length > 0)
        {
            throw new WorkerProtocolException($"{_rest.Length} bytes are left over at the end.");
        }
    }

    private ReadOnlySpan<byte> Take(int length)
    {
        if (length > _rest.Length)
        {
            throw new WorkerProtocolException($"{length} bytes were expected, and {_rest.Length} are left.");
        }

        ReadOnlySpan<byte> taken = _rest[..length];
        _rest = _rest[length..];
        return taken;
    }
}
