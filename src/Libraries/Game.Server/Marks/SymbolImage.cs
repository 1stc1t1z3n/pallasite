using System.Buffers.Binary;

namespace Pallasite.Game.Marks;

/// <summary>
/// Looks at the structure of an emblem before it is kept and handed to other players' clients: a JPEG, baseline or progressive, 8 bits, grey or
/// three colours, 64 wide and 128 high. It walks the segments and the scans and decodes no pixel
/// </summary>
internal static class SymbolImage
{
    private const int Width = 64, Height = 128;

    public static bool IsValid(ReadOnlySpan<byte> image)
    {
        if (image.Length > API.Packets.Guild.GuildSymbolUpload.MaxImage || image is not [0xFF, 0xD8, ..]) return false;
        var at = 2;
        var (frame, scans) = (false, 0);
        while (at + 1 < image.Length)
        {
            if (image[at++] != 0xFF) return false;
            while (at < image.Length && image[at] == 0xFF) at++; // fill bytes
            if (at == image.Length) return false;
            var marker = image[at++];
            if (marker == 0xD9) return frame && scans > 0 && at == image.Length; // the end, with nothing after it

            // tables, application data and comments; the frame; the scans
            if (marker is not (0xC0 or 0xC2 or 0xC4 or 0xDA or 0xDB or 0xDD or 0xFE or (>= 0xE0 and <= 0xEF))) return false;
            if (at + 2 > image.Length) return false;
            var length = BinaryPrimitives.ReadUInt16BigEndian(image[at..]);
            if (length < 2 || at + length > image.Length) return false;
            var body = image.Slice(at + 2, length - 2);
            at += length;

            if (marker is 0xC0 or 0xC2)
            {
                if (frame || body is not [8, _, _, _, _, 1 or 3, ..] || body.Length != 6 + body[5] * 3 ||
                    BinaryPrimitives.ReadUInt16BigEndian(body[1..]) != Height || BinaryPrimitives.ReadUInt16BigEndian(body[3..]) != Width)
                    return false;
                frame = true;
            }
            else if (marker == 0xDA)
            {
                if (!frame) return false;
                scans++;
                // the coded data runs to the next marker: FF 00 is a data byte FF, FF D0 to D7 restart inside the scan
                while (at + 1 < image.Length && !(image[at] == 0xFF && image[at + 1] is not (0 or 0xFF or (>= 0xD0 and <= 0xD7)))) at++;
            }
        }

        return false;
    }
}
