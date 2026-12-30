using System.Buffers.Binary;

namespace PDFStream.NET.Workers;

/// <summary>What a frame on the channel is. The numbers are part of the protocol.</summary>
internal enum FrameType : byte
{
    /// <summary>Worker to parent, first: the version of the protocol. This frame must keep its form in every version.</summary>
    Hello = 1,

    /// <summary>Parent to worker: the options of the job.</summary>
    Request = 2,

    /// <summary>Parent to worker, after the request: the bytes of the PDF.</summary>
    Pdf = 3,

    /// <summary>Parent to worker, at any time after the PDF: stop between two pages. It is empty.</summary>
    Cancel = 4,

    /// <summary>Worker to parent, last: the result of the job, and its record when that is wanted.</summary>
    Reply = 5,

    /// <summary>Worker to parent, any number of them before the reply: something happened that is wanted as an event.</summary>
    Event = 6,

    /// <summary>
    /// Worker to parent, once at most and before the reply: the number of its job in the print queue, for the case that the
    /// worker ends before the job does.
    /// </summary>
    Claim = 7,
}

/// <summary>The other side of the channel sent something that is not allowed.</summary>
internal sealed class WorkerProtocolException(string message) : Exception(message);

/// <summary>
/// One message on the channel between a program and its worker: a byte with the type, the length of the content as a
/// 32-bit number (the low byte first), and the content.
/// </summary>
/// <param name="Type">What it is.</param>
/// <param name="Content">The content.</param>
internal readonly record struct WorkerFrame(FrameType Type, byte[] Content)
{
    private const int HeaderLength = 1 + sizeof(int);

    /// <summary>The largest piece of a frame written in one go, so that no huge write has to be locked in memory at once.</summary>
    private const int LargestWrite = 1024 * 1024;

    /// <summary>
    /// The longest content each type may have. A longer one is refused before anything is allocated for it.
    /// </summary>
    internal static int LongestContent(FrameType type) => type switch
    {
        // The version, and room for what a later version may want to add to it.
        FrameType.Hello => 256,

        // The texts of the options have no limit of their own; no honest job comes near this one.
        FrameType.Request => 64 * 1024 * 1024,
        FrameType.Pdf => Array.MaxLength,
        FrameType.Cancel => 0,
        FrameType.Reply => WorkerReply.LongestContent,
        FrameType.Event => WorkerEvents.LongestContent,
        FrameType.Claim => sizeof(uint),
        _ => throw new WorkerProtocolException($"There is no frame of type {(byte)type}."),
    };

    /// <summary>Writes one frame.</summary>
    internal static async Task WriteAsync(Stream channel, FrameType type, ReadOnlyMemory<byte> content, CancellationToken stop)
    {
        byte[] header = new byte[HeaderLength];
        WriteHeader(header, type, content.Length);
        await channel.WriteAsync(header, stop).ConfigureAwait(false);
        while (content.Length > 0)
        {
            ReadOnlyMemory<byte> piece = content[..Math.Min(content.Length, LargestWrite)];
            await channel.WriteAsync(piece, stop).ConfigureAwait(false);
            content = content[piece.Length..];
        }
    }

    /// <summary>Writes one small frame, and returns when the channel has all of it.</summary>
    internal static void Write(Stream channel, FrameType type, ReadOnlySpan<byte> content)
    {
        byte[] frame = new byte[HeaderLength + content.Length];
        WriteHeader(frame, type, content.Length);
        content.CopyTo(frame.AsSpan(HeaderLength));
        channel.Write(frame);
    }

    /// <summary>
    /// Reads one frame, which must be of the given type, or of one of the others where several may come.
    /// </summary>
    /// <exception cref="WorkerProtocolException">It is another type, or too long.</exception>
    /// <exception cref="EndOfStreamException">The other side closed the channel first.</exception>
    internal static async Task<WorkerFrame> ReadAsync(Stream channel, FrameType expected, CancellationToken stop, params FrameType[] orElse)
    {
        byte[] header = new byte[HeaderLength];
        await channel.ReadExactlyAsync(header, stop).ConfigureAwait(false);
        if (Array.IndexOf(orElse, (FrameType)header[0]) >= 0)
        {
            expected = (FrameType)header[0];
        }

        if (header[0] != (byte)expected)
        {
            throw new WorkerProtocolException($"A {expected} frame was expected, not one of type {header[0]}.");
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
        if (length < 0 || length > LongestContent(expected))
        {
            throw new WorkerProtocolException($"A {expected} frame can have {LongestContent(expected)} bytes at most, not {(uint)length}.");
        }

        byte[] content = new byte[length];
        await channel.ReadExactlyAsync(content, stop).ConfigureAwait(false);
        return new WorkerFrame(expected, content);
    }

    private static void WriteHeader(Span<byte> header, FrameType type, int length)
    {
        // The other side would refuse it; here it is still clear why.
        if (length > LongestContent(type))
        {
            throw new WorkerProtocolException($"A {type} frame can have {LongestContent(type)} bytes at most, not {length}.");
        }

        header[0] = (byte)type;
        BinaryPrimitives.WriteInt32LittleEndian(header[1..], length);
    }
}
