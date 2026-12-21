using System.Globalization;
using System.Text;

namespace Deventry.Core.Processes;

/// <summary>
/// Messages framed by a <c>Content-Length</c> header instead of lines (<see cref="ProcessStartSpec.ContentLengthFraming"/>),
/// as the Language Server Protocol frames them: UTF-8 JSON, each after <c>Content-Length: n</c> and a blank line.
/// </summary>
public static class ContentLengthMessages
{
    /// <summary>The largest message read; a header saying more ends the stream as broken.</summary>
    private const int MaxLength = 16 * 1024 * 1024;

    public static async ValueTask WriteAsync(Stream stream, string message, CancellationToken cancellationToken = default)
    {
        var body = Encoding.UTF8.GetBytes(message);
        var header = Encoding.ASCII.GetBytes(FormattableString.Invariant($"Content-Length: {body.Length}\r\n\r\n"));
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The next message, or null at the stream's end between messages. Blocks: the launcher reads on a thread of its own.</summary>
    /// <exception cref="InvalidDataException">The header has no length, or one out of range.</exception>
    /// <exception cref="EndOfStreamException">The stream ended inside a message.</exception>
    public static string? Read(Stream stream)
    {
        var header = new byte[4096];
        var used = 0;
        do
        {
            if (used == header.Length)
            {
                throw new InvalidDataException("A message's header is too long.");
            }
            var next = stream.ReadByte();
            if (next < 0)
            {
                return used == 0 ? null : throw new EndOfStreamException("The stream ended inside a message's header.");
            }
            header[used++] = (byte)next;
        }
        while (!header.AsSpan(0, used).EndsWith("\r\n\r\n"u8));

        var length = Encoding.ASCII.GetString(header, 0, used).Split("\r\n")
            .FirstOrDefault(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        if (length is null || !int.TryParse(length.AsSpan("Content-Length:".Length).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            || size is < 1 or > MaxLength)
        {
            throw new InvalidDataException("A message's header has no Content-Length, or one out of range.");
        }
        var body = new byte[size];
        stream.ReadExactly(body);
        return Encoding.UTF8.GetString(body);
    }
}
