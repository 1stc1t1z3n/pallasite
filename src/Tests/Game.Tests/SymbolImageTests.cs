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

    [Theory]
    [InlineData(Baseline)]
    [InlineData(Progressive)]
    [InlineData(Grey)]
    [InlineData(Restarts)]
    public void APictureOfTheRightSize_Passes(string picture) => SymbolImage.IsValid(Convert.FromBase64String(picture)).Should().BeTrue();

    [Fact]
    public void AnythingElse_IsRefused()
    {
        var good = Convert.FromBase64String(Baseline);
        SymbolImage.IsValid(Convert.FromBase64String(Sideways)).Should().BeFalse("128 wide and 64 high");
        SymbolImage.IsValid([.. good, 0]).Should().BeFalse("something after the end");
        SymbolImage.IsValid([.. good, .. good]).Should().BeFalse("two pictures");
        SymbolImage.IsValid([0xFF, 0xD8, 0xFF, 0xD9]).Should().BeFalse("no frame and no scan");
        SymbolImage.IsValid([0x89, 0x50, 0x4E, 0x47]).Should().BeFalse("not a JPEG");
        // a comment that makes it one byte too large
        var padding = 32 * 1024 + 1 - good.Length - 4;
        SymbolImage.IsValid([0xFF, 0xD8, 0xFF, 0xFE, (byte)((padding + 2) >> 8), (byte)(padding + 2), .. new byte[padding], .. good[2..]])
            .Should().BeFalse("larger than 32 KB");

        for (var length = 0; length < good.Length; length++) SymbolImage.IsValid(good.AsSpan(0, length)).Should().BeFalse($"cut at {length}");
        var lying = (byte[])good.Clone();
        lying[4] = 0xFF; // the first segment's length
        SymbolImage.IsValid(lying).Should().BeFalse("a segment longer than the file");
    }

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
            _ = SymbolImage.IsValid(data.AsSpan(0, 1 + Next(data.Length)));
            _ = SymbolImage.IsValid(data);
            data.AsSpan(2).Fill((byte)Next(256));
            _ = SymbolImage.IsValid(data);
        }
    }
}
