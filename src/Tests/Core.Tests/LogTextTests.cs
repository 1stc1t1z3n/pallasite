using AwesomeAssertions;
using Pallasite.Management;
using Xunit;

namespace Core.Tests;

/// <summary>Who of the staff asks and why, on the way to the log</summary>
public sealed class LogTextTests
{
    [Theory]
    [InlineData("Ana", 64, "Ana")]
    [InlineData("two\r\nlines \u202Ebackwards", 64, "twolines backwards")]
    [InlineData("\u3164\u1160 \u200B", 64, null)]
    [InlineData("...", 64, null)]
    [InlineData(null, 64, null)]
    [InlineData("abcdef", 4, "abcd")]
    [InlineData("abc\U0001F600", 4, "abc")] // the face is two units of the string: whole or not at all
    [InlineData("abce\u0301f", 4, "abc")]
    [InlineData("... Ana", 3, null)] // what is left after the cut says nothing
    public void Clean_LeavesOneLineThatSaysSomething(string? text, int max, string? expected) => LogText.Clean(text, max).Should().Be(expected);
}
