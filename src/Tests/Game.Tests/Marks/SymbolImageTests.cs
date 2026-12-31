using AwesomeAssertions;
using Pallasite.Game.Marks;
using Xunit;

namespace Game.Tests;

/// <summary>The reader of an emblem's structure, on pictures of a common encoder</summary>
public class SymbolImageTests
{
    internal const string Baseline =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDACgcHiMeGSgjISMtKygwPGRBPDc3PHtYXUlkkYCZlo+AjIqgtObDoKrarYqMyP/L2u71////m8H////6/+b9//j/2wBDASstLTw1PHZBQXb4pYyl+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj/wAARCACAAEADASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDHApwFAFOAoHFgBTwKQCngUjaLACnAUAU4CkbRYAU4CgCnAUG0WUgKcBQBTgKZ5cWKBTgKAKcBQaxYAU4CgCnAUjaLACnAUAU4CkbRZSAp4FAFOAqjy4sAKcBQBTgKRtFgBTgKAKcBQaxYAU4CgCnAUjaLKYFOAoApwFM8uLACnAUAU4Cg2iwApwFAFOApG0WAFOAoApwFBrFlMCnAUAU4CmeXFgBTgKAKcBSNosAKcBQBTgKDaLACnAUAU4CkbRZTApwFAFOApnlxYAU4CgCnAUGsWAFOAoApwFI2iwAp4FIBTwKDaLKQFOAoApwFM8uLACnAUAU4CkbRYAU4CgCnAUGsWKBTgKAKcBSNospAU4CgCnAUzy4sAKcBQBTgKDaLACngUAU4CkbRYAU4CgCnAUGsWf/Z";

    internal const string Progressive =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDACgcHiMeGSgjISMtKygwPGRBPDc3PHtYXUlkkYCZlo+AjIqgtObDoKrarYqMyP/L2u71////m8H////6/+b9//j/2wBDASstLTw1PHZBQXb4pYyl+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj/wgARCACAAEADASIAAhEBAxEB/8QAGAABAQEBAQAAAAAAAAAAAAAAAQADAgT/xAAXAQEBAQEAAAAAAAAAAAAAAAACAAEE/9oADAMBAAIQAxAAAAHxs1M45mczPFm5ZmczOZx4s7yzM5mUzjxZ3lmZzOOZnizvLM45mczPFm5ZmUzO6Op4M3LMzmZrOPBneWZndTjmZf/EABQQAQAAAAAAAAAAAAAAAAAAAHD/2gAIAQEAAQUCAP/EABURAQEAAAAAAAAAAAAAAAAAAAAB/9oACAEDAQE/AYiIiIiIiIiIiIiIiIiIiIj/xAAUEQEAAAAAAAAAAAAAAAAAAABQ/9oACAECAQE/AQP/xAAUEAEAAAAAAAAAAAAAAAAAAABw/9oACAEBAAY/AgD/xAAUEAEAAAAAAAAAAAAAAAAAAABw/9oACAEBAAE/IQD/2gAMAwEAAgADAAAAEAV/fQ/vPnvPf/ff/vPvvPv/AGn/AN8C88iD/8QAFREBAQAAAAAAAAAAAAAAAAAAAAH/2gAIAQMBAT8QpSlKUpSlKUpSlKUpSlKUpSlKUpT/xAAUEQEAAAAAAAAAAAAAAAAAAABQ/9oACAECAQE/EAP/xAAVEAEBAAAAAAAAAAAAAAAAAAABAP/aAAgBAQABPxAIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIL/2Q==";

    internal const string Grey =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDACgcHiMeGSgjISMtKygwPGRBPDc3PHtYXUlkkYCZlo+AjIqgtObDoKrarYqMyP/L2u71////m8H////6/+b9//j/wAALCACAAEABAREA/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/9oACAEBAAA/AMlBUyCp0FTIKnQVMgqZBUkj+VBJJjOxS2PXArlkFToKmQVOgqZBU6CpkFVdYfZp5XGd7Bfp3/pWIgqZBU6CpkFToKmQVOgrI118zwx4+6pbP1P/ANaqKCpkFTIKnQVMgqdBUyCucv383UJmxjDbfy4/pTUFToKmQVOgqZBUyCpJH8qCSTGdilseuBXKoKsIKmQVOgqZBU6CpkFVdYfZp5XGd7Bfp3/pWEgqwgqdBUyCp0FTIKnQVka6+Z4Y8fdUtn6n/wCtWegqwgqZBU6CpkFToKmQVzl+/m6hM2MYbb+XH9KYgqwgqZBU6CpkFTIKkkfyoJJMZ2KWx64FcqgqZBVhBU6CpkFToKmQVV1h9mnlcZ3sF+nf+lYSCp0FWEFTIKnQVMgqdBWRrr5nhjx91S2fqf8A61Z6CpkFWEFToKmQVOgqZBXOX7+bqEzYxhtv5cf0piCpkFWEFToKmQVMgqSR/KgkkxnYpbHrgVyqCpkFToKsIKmQVOgqZBVXWH2aeVxnewX6d/6VhIKnQVMgqwgqdBUyCp0FZGuvmeGPH3VLZ+p/+tWegqZBU6CrCCpkFToKmQVzl+/m6hM2MYbb+XH9KYgqZBUyCv/Z";

    internal const string Restarts =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDACgcHiMeGSgjISMtKygwPGRBPDc3PHtYXUlkkYCZlo+AjIqgtObDoKrarYqMyP/L2u71////m8H////6/+b9//j/2wBDASstLTw1PHZBQXb4pYyl+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj/wAARCACAAEADASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/90ABAAC/9oADAMBAAIRAxEAPwDHApwFAFOAoHFgBTwKQCngUjaLP//QoAU4CgCnAVJ2xYAU4CgCnAUG0Wf/0csCnAUAU4CkKLFApwFAFOAoNYs//9KoBTgKAKcBUnVFgBTgKAKcBSNos//TzwKeBQBTgKRnFgBTgKAKcBSNos//1IAKcBQBTgKk3iwApwFAFOApG0Wf/9WoBTgKAKcBUmEWAFOAoApwFBtFn//WYBTgKAKcBUGsWAFOAoApwFBrFn//14AKcBQBTgKk5YsAKcBQBTgKRtFn/9BQKcBQBTgKgqLACnAUAU4CkbRZ/9FgFOAoApwFQccWAFOAoApwFBrFn//SlApwFAFOArMUWAFPApAKeBQbRZ//01ApwFAFOAqDgiwApwFAFOApG0Wf/9SyBTgKAKcBWZnFigU4CgCnAUjaLP/VlApwFAFOArM82LACnAUAU4Cg2iz/1roFPAoApwFZGMWAFOAoApwFBrFn/9k=";

    internal const string Sideways =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDACgcHiMeGSgjISMtKygwPGRBPDc3PHtYXUlkkYCZlo+AjIqgtObDoKrarYqMyP/L2u71////m8H////6/+b9//j/2wBDASstLTw1PHZBQXb4pYyl+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj/wAARCABAAIADASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDHApwFAFOAoHFgBTwKQCngUjaLACnAUAU4CkbRYAU4CgCnAUG0WUAKcBQBTgK3PMiwApwFAFOAoNosAKcBQBTgKRtFgBTgKAKcBQbRZRApwFAFOArI8yLFApwFAFOAoNYsAKcBQBTgKRtFgBTgKAKcBSNosoAU4CgCnAV0HmxYAU4CgCnAUjWLACnAUAU4Cg2iwApwFAFPApG0WUAKeBQBTgKzPMiwApwFAFOApG0WAFOAoApwFBrFgBTgKAKcBSNosoAU4CgCnAV0HmxYAU4CgCnAUjaLACnAUAU4CkaxYAU8CgCnAUG0WUQKcBQBTgKyPMiwApwFAFOAoNosAKcBQBTgKRtFgBTgKAKcBQaxZQApwFAFOArc82LACnAUAU4Cg2iwAp4FIBTwKRtFgBTgKAKcBSNYs//Z";

    private static byte[]? Clean(ReadOnlySpan<byte> picture) => SymbolImage.Clean(picture);

    [Theory]
    [InlineData(Baseline)]
    [InlineData(Progressive)]
    [InlineData(Grey)]
    [InlineData(Restarts)]
    public void APictureOfTheRightSize_IsKeptAsItIs(string picture) => Clean(Convert.FromBase64String(picture)).Should().Equal(Convert.FromBase64String(picture));

    [Fact]
    public void AnythingElse_IsRefused()
    {
        var good = Convert.FromBase64String(Baseline);
        Clean(Convert.FromBase64String(Sideways)).Should().BeNull("128 wide and 64 high");
        Clean([.. good, 0]).Should().BeNull("something after the end");
        Clean([.. good, .. good]).Should().BeNull("two pictures");
        Clean([0xFF, 0xD8, 0xFF, 0xD9]).Should().BeNull("no frame and no scan");
        Clean([0x89, 0x50, 0x4E, 0x47]).Should().BeNull("not a JPEG");
        Clean(Padded(good, 32 * 1024)).Should().NotBeNull("fill bytes before a marker");
        Clean(Padded(good, 32 * 1024 + 1)).Should().BeNull("larger than 32 KB");

        for (var length = 0; length < good.Length; length++) Clean(good.AsSpan(0, length)).Should().BeNull($"cut at {length}");
        var lying = (byte[])good.Clone();
        lying[4] = 0xFF; // the first segment's length
        Clean(lying).Should().BeNull("a segment longer than the file");
    }

    [Theory]
    [InlineData(0xC0, 7, 0x51, "a sampling factor of 5")]
    [InlineData(0xC0, 7, 0x10, "a sampling factor of 0")]
    [InlineData(0xC0, 8, 4, "a fifth quantisation table")]
    [InlineData(0xC0, 9, 1, "two components with one id")]
    [InlineData(0xDA, 0, 4, "a scan of more components than the frame")]
    [InlineData(0xDA, 1, 9, "a component the frame has not")]
    [InlineData(0xDA, 2, 0x40, "a fifth Huffman table")]
    [InlineData(0xDA, 7, 1, "baseline from the second coefficient")]
    [InlineData(0xDA, 8, 62, "baseline that stops early")]
    [InlineData(0xDA, 9, 0x01, "baseline sent in bits")]
    [InlineData(0xC4, 0, 0x04, "a Huffman table with the id 4")]
    [InlineData(0xC4, 0, 0x20, "a Huffman table of a third kind")]
    [InlineData(0xC4, 1, 3, "more codes of one bit than there are")]
    [InlineData(0xC4, 16, 200, "more symbols than the segment holds")]
    [InlineData(0xDB, 0, 0x04, "a quantisation table with the id 4")]
    [InlineData(0xDB, 0, 0x10, "a two byte table in a segment of one byte values")]
    public void AWrongBody_IsRefused(int marker, int at, int value, string what)
    {
        var picture = Convert.FromBase64String(Baseline);
        var body = picture.AsSpan().IndexOf([(byte)0xFF, (byte)marker]) + 4;
        picture[body + at] = (byte)value;

        Clean(picture).Should().BeNull(what);
    }

    [Fact]
    public void ApplicationDataAndComments_AreLeftOut()
    {
        var good = Convert.FromBase64String(Baseline); // its plain JFIF header is good[2..20]
        byte[] comment = [0xFF, 0xFE, 0, 3, 1], exif = [0xFF, 0xE1, 0, 3, 1], profile = [0xFF, 0xE2, 0, 3, 1];
        var scan = good.AsSpan().IndexOf([(byte)0xFF, (byte)0xDA]);
        Clean([.. good[..2], .. comment, .. good[2..]]).Should().Equal(good);
        Clean([.. good[..2], .. exif, .. good[2..]]).Should().Equal(good, "the JFIF header behind it is then the first");
        Clean([.. good[..20], .. profile, .. good[20..scan], .. comment, .. good[scan..^2], .. exif, 0xFF, 0xD9]).Should().Equal(good);
        Clean([.. good[..20], .. good[2..]]).Should().Equal(good, "a second JFIF header");
        var thumbnail = (byte[])good.Clone();
        thumbnail[18] = 1;
        Clean(thumbnail).Should().Equal([.. good[..2], .. good[20..]], "a JFIF header with a thumbnail");

        Clean([.. good[..2], 0xFF, 0xE1, 0xFF, 0, .. good[2..]]).Should().BeNull("application data longer than the file");
        Clean([.. good[..2], .. exif, 0xFF, 0xD9]).Should().BeNull("nothing but application data");
        byte[] Commented(int size) => [.. good[..2], 0xFF, 0xFE, (byte)((size - good.Length - 2) >> 8), (byte)(size - good.Length - 2),
            .. new byte[size - good.Length - 4], .. good[2..]];
        Clean(Commented(32 * 1024)).Should().Equal(good);
        Clean(Commented(32 * 1024 + 1)).Should().BeNull("the limit is for what is sent");
    }

    [Fact]
    public void WrongSegmentsAndTooManyScans_AreRefused()
    {
        var good = Convert.FromBase64String(Baseline);
        Clean([.. good[..2], 0xFF, 0xDD, 0, 5, 0, 1, 0, .. good[2..]]).Should().BeNull("a restart interval of 5 bytes");

        var scan = good.AsSpan().IndexOf([(byte)0xFF, (byte)0xDA]);
        byte[] one = good[scan..^2];
        byte[] Scans(int n) => [.. good[..scan], .. Enumerable.Repeat(one, n).SelectMany(x => x), 0xFF, 0xD9];
        Clean(Scans(16)).Should().NotBeNull();
        Clean(Scans(17)).Should().BeNull("too many scans");
    }

    /// <summary>The picture made <paramref name="size"/> bytes long with fill bytes before its first marker</summary>
    private static byte[] Padded(byte[] picture, int size) =>
        [.. picture[..20], .. Enumerable.Repeat((byte)0xFF, size - picture.Length), .. picture[20..]];

    [Fact]
    public void Noise_NeverThrows()
    {
        var good = Convert.FromBase64String(Progressive);
        var state = 7u;
        int Next(int below) => (int)((state = state * 1103515245 + 12345) >> 16) % below;
        for (var round = 0; round < 20_000; round++)
        {
            var data = (byte[])good.Clone();
            for (var i = Next(8); i >= 0; i--) data[Next(data.Length)] = (byte)Next(256);
            _ = SymbolImage.Clean(data.AsSpan(0, 1 + Next(data.Length)));
            _ = SymbolImage.Clean(data);
            data.AsSpan(2).Fill((byte)Next(256));
            _ = SymbolImage.Clean(data);
        }
    }
}
