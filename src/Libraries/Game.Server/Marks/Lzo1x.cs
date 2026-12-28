namespace Pallasite.Game.Marks;

/// <summary>
/// A compressor to the LZO1X format, written from the format's public description. Two instructions only: a run of literal bytes and a copy of
/// what is four bytes back (a run of one colour, or of nothing, in a picture of four bytes a pixel)
/// </summary>
internal static class Lzo1x
{
    private const int Back = 4, ShortestCopy = 8;

    public static byte[] Compress(ReadOnlySpan<byte> data)
    {
        var output = new List<byte>(64);
        var literals = 0; // where the bytes not yet written begin
        var state = -1; // the byte of the last copy that takes up to 3 literals; -1 before the first copy
        for (var i = Back; i < data.Length;)
        {
            var length = 0;
            while (i + length < data.Length && data[i + length] == data[i + length - Back]) length++;
            if (length < ShortestCopy)
            {
                i += length + 1;
                continue;
            }

            Literals(output, data[literals..i], state);
            if (length <= 33) output.Add((byte)(0x20 | (length - 2)));
            else
            {
                output.Add(0x20);
                Extend(output, length - 33);
            }

            state = output.Count;
            output.Add((Back - 1) << 2);
            output.Add(0);
            i += length;
            literals = i;
        }

        Literals(output, data[literals..], state);
        output.AddRange([0x11, 0, 0]); // the end
        return [.. output];
    }

    private static void Literals(List<byte> output, ReadOnlySpan<byte> run, int state)
    {
        if (run.Length == 0) return;
        if (run.Length <= 3 && state >= 0) output[state] |= (byte)run.Length; // they ride on the copy before them
        else if (state < 0 && run.Length <= 3) output.Add((byte)(17 + run.Length)); // only as the first byte of a stream
        else if (run.Length <= 18) output.Add((byte)(run.Length - 3));
        else
        {
            output.Add(0);
            Extend(output, run.Length - 18);
        }

        output.AddRange(run);
    }

    /// <summary>A length that did not fit: a zero byte for each 255 and the rest, never zero</summary>
    private static void Extend(List<byte> output, int rest)
    {
        for (; rest > 255; rest -= 255) output.Add(0);
        output.Add((byte)rest);
    }
}
