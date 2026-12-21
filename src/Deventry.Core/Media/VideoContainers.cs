namespace Deventry.Core.Media;

/// <summary>
/// Whether a file's first bytes are a video container's (DESIGN.md §18, "Videos as frames"): MP4 and QuickTime, Matroska
/// and WebM, AVI, ASF (WMV), MPEG program and transport streams, and Ogg. ffmpeg reads whatever's in a file, so a file
/// named <c>.mp4</c> that's a playlist, which could have it read other files, is never handed to it.
/// </summary>
public static class VideoContainers
{
    /// <summary>How much of the file to read to tell: an MPEG transport stream's second packet starts at 188.</summary>
    public const int HeadBytes = 192;

    private static readonly byte[] Matroska = [0x1A, 0x45, 0xDF, 0xA3];

    private static readonly byte[] Asf = [0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, 0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C];

    /// <summary>The boxes a QuickTime file can start with besides <c>ftyp</c>, which older ones don't have.</summary>
    private static readonly string[] QuickTimeBoxes = ["moov", "mdat", "wide", "free", "skip", "pnot"];

    /// <summary>Whether <paramref name="head"/>, a file's first bytes, is the start of a video container.</summary>
    public static bool IsVideo(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 8 && (Ascii(head[4..8]) == "ftyp" || QuickTimeBoxes.Contains(Ascii(head[4..8]))))
        {
            return true;
        }
        if (head.StartsWith(Matroska) || head.StartsWith(Asf) || head.StartsWith("OggS"u8))
        {
            return true;
        }
        if (head.Length >= 12 && head.StartsWith("RIFF"u8) && head[8..12].SequenceEqual("AVI "u8))
        {
            return true;
        }
        // An MPEG program stream's pack header, or a bare MPEG video stream's sequence header.
        if (head.Length >= 4 && head[0] == 0 && head[1] == 0 && head[2] == 1 && head[3] is 0xBA or 0xB3)
        {
            return true;
        }
        // An MPEG transport stream: a sync byte at the start of each 188-byte packet.
        return head.Length > 188 && head[0] == 0x47 && head[188] == 0x47;
    }

    private static string Ascii(ReadOnlySpan<byte> bytes)
    {
        Span<char> chars = stackalloc char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            chars[i] = bytes[i] is >= 0x20 and < 0x7F ? (char)bytes[i] : '?';
        }
        return new string(chars);
    }
}
