using System.Buffers.Binary;

namespace Pallasite.Game.Marks;

/// <summary>
/// Looks at the structure of an emblem before it is kept and handed to other players' clients: a JPEG, baseline or progressive, 8 bits, grey or
/// three colours, 64 wide and 128 high. It checks the segments, their contents and the scans, and decodes no pixel. What is kept is the picture
/// alone: comments and application data are left out (editors write them by default), all but a plain JFIF header without a thumbnail at the start
/// </summary>
internal static class SymbolImage
{
    private const int Width = 64, Height = 128;

    /// <summary>A common progressive encoder writes 10 scans for colour</summary>
    private const int MostScans = 16;

    /// <summary>The picture to keep, or null when the file sent is too large or is no such picture</summary>
    public static byte[]? Clean(ReadOnlySpan<byte> image)
    {
        if (image.Length > API.Packets.Guild.GuildSymbolUpload.MaxImage || image is not [0xFF, 0xD8, ..]) return null;
        var kept = new byte[image.Length];
        image[..2].CopyTo(kept);
        var size = 2;
        var at = 2;
        var scans = 0;
        var frame = ReadOnlySpan<byte>.Empty;
        var progressive = false;
        while (at + 1 < image.Length)
        {
            var start = at;
            if (image[at++] != 0xFF) return null;
            while (at < image.Length && image[at] == 0xFF) at++; // fill bytes
            if (at == image.Length) return null;
            var marker = image[at++];
            if (marker == 0xD9)
            {
                if (scans == 0 || at != image.Length) return null; // the end, with nothing after it
                image[start..].CopyTo(kept.AsSpan(size));
                return kept[..(size + at - start)];
            }

            if (at + 2 > image.Length) return null;
            var length = BinaryPrimitives.ReadUInt16BigEndian(image[at..]);
            if (length < 2 || at + length > image.Length) return null;
            var body = image.Slice(at + 2, length - 2);
            at += length;

            var jfif = marker == 0xE0 && size == 2 && body is [(byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, _, _, _, _, _, _, _, 0, 0];
            if (marker is 0xFE or (>= 0xE0 and <= 0xEF) && !jfif) continue; // left out

            var fits = marker switch
            {
                0xE0 => true,
                0xC0 or 0xC2 => frame.IsEmpty && IsFrame(body),
                0xC4 => AreHuffmanTables(body),
                0xDB => AreQuantisationTables(body),
                0xDD => body.Length == 2, // a restart interval
                0xDA => !frame.IsEmpty && ++scans <= MostScans && IsScanHeader(body, frame, progressive),
                _ => false,
            };
            if (!fits) return null;

            if (marker is 0xC0 or 0xC2)
            {
                frame = body;
                progressive = marker == 0xC2;
            }
            else if (marker == 0xDA)
            {
                // the coded data runs to the next marker: FF 00 is a data byte FF, FF D0 to D7 restart inside the scan
                while (at + 1 < image.Length && !(image[at] == 0xFF && image[at + 1] is not (0 or 0xFF or (>= 0xD0 and <= 0xD7)))) at++;
            }

            image[start..at].CopyTo(kept.AsSpan(size));
            size += at - start;
        }

        return null;
    }

    /// <summary>Precision, height, width, the number of components, then each one's id, sampling factors and quantisation table</summary>
    private static bool IsFrame(ReadOnlySpan<byte> body)
    {
        if (body is not [8, _, _, _, _, 1 or 3, ..] || body.Length != 6 + body[5] * 3 ||
            BinaryPrimitives.ReadUInt16BigEndian(body[1..]) != Height || BinaryPrimitives.ReadUInt16BigEndian(body[3..]) != Width) return false;
        for (var i = 6; i < body.Length; i += 3)
        {
            var (across, down) = (body[i + 1] >> 4, body[i + 1] & 15);
            if (across is < 1 or > 4 || down is < 1 or > 4 || body[i + 2] > 3) return false;
            for (var other = 6; other < i; other += 3)
            {
                if (body[other] == body[i]) return false;
            }
        }

        return true;
    }

    /// <summary>The number of components, each one's id and tables, then the first and last coefficient and the bits sent</summary>
    private static bool IsScanHeader(ReadOnlySpan<byte> body, ReadOnlySpan<byte> frame, bool progressive)
    {
        if (body.IsEmpty || body[0] < 1 || body[0] > frame[5] || body.Length != 4 + body[0] * 2) return false;
        var next = 6; // the scan's components are the frame's, in its order
        for (var i = 1; i < 1 + body[0] * 2; i += 2)
        {
            while (next < frame.Length && frame[next] != body[i]) next += 3;
            if (next >= frame.Length || body[i + 1] >> 4 > 3 || (body[i + 1] & 15) > 3) return false;
            next += 3;
        }

        var (first, last, high, low) = (body[^3], body[^2], body[^1] >> 4, body[^1] & 15);
        if (!progressive) return first == 0 && last == 63 && body[^1] == 0;
        return last <= 63 && first <= last && (first == 0 ? last == 0 : body[0] == 1) && low <= 13 && (high == 0 || high == low + 1);
    }

    /// <summary>One or more: the kind and id, how many codes of each length from 1 to 16 bits, then that many symbols</summary>
    private static bool AreHuffmanTables(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty) return false;
        while (!body.IsEmpty)
        {
            if (body.Length < 17 || body[0] >> 4 > 1 || (body[0] & 15) > 3) return false;
            var (codes, symbols) = (0, 0);
            for (var bits = 1; bits <= 16; bits++)
            {
                codes = (codes << 1) + body[bits]; // the codes taken, counted in this length
                symbols += body[bits];
                if (codes > 1 << bits) return false;
            }

            if (symbols > 256 || body.Length < 17 + symbols) return false;
            body = body[(17 + symbols)..];
        }

        return true;
    }

    /// <summary>One or more: the precision and id, then 64 values of one or two bytes</summary>
    private static bool AreQuantisationTables(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty) return false;
        while (!body.IsEmpty)
        {
            var size = 1 + 64 * (1 + (body[0] >> 4));
            if (body[0] >> 4 > 1 || (body[0] & 15) > 3 || body.Length < size) return false;
            body = body[size..];
        }

        return true;
    }
}
