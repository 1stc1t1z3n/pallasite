using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Pallasite.Game.Content;
using Xunit;

namespace Game.Tests;

/// <summary>The shared part of the content checks: the fault, the report, the safe reading of a file and the names a file may use</summary>
public sealed class ContentCheckTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("content").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private static readonly JsonSerializerOptions Strict = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    internal sealed record Inner(int Count, string? Note = null);

    internal sealed record Outer(string Id, IReadOnlyList<Inner>? Steps = null, Inner? One = null, bool Enabled = true, uint Vnum = 0);

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Utf8(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    [Fact]
    public void TheReport_IsAJsonArray_WithTheShapeOfAFault_AndExitsOneOnAnError()
    {
        var report = new ContentReport();
        report.Warn("a.json", "/x", "bad_value", "a warning");
        report.ExitCode.Should().Be(0);
        report.Error("a.json", "/y", ContentCodes.OverLimit, "an error");
        report.ExitCode.Should().Be(1);

        var json = JsonNode.Parse(report.ToJson())!.AsArray();
        json.Should().HaveCount(2);
        json[0]!["file"]!.GetValue<string>().Should().Be("a.json");
        json[0]!["pointer"]!.GetValue<string>().Should().Be("/x");
        json[0]!["code"]!.GetValue<string>().Should().Be("bad_value");
        json[0]!["severity"]!.GetValue<string>().Should().Be("warning");
        json[0]!["message"]!.GetValue<string>().Should().Be("a warning");
    }

    [Fact]
    public void TheReport_KeepsAHundredFaults_AndSaysSo_AndCutsALongMessage()
    {
        var report = new ContentReport();
        for (var i = 0; i < 300; i++) report.Error("a.json", "", "bad_value", new string('x', 500));
        report.Faults.Should().HaveCount(ContentReport.MaxFaults + 1);
        report.Faults[^1].Code.Should().Be(ContentCodes.TooManyFaults);
        report.Faults[0].Message.Length.Should().Be(ContentReport.MaxMessage);
    }

    [Fact]
    public void Warnings_AreNeverAnError_AndNeverCrowdOneOut()
    {
        var report = new ContentReport();
        for (var i = 0; i < 300; i++) report.Warn("a.json", "", "bad_value", "a warning");
        report.ExitCode.Should().Be(0);
        report.Faults.Should().HaveCount(ContentReport.MaxFaults + 1).And.OnlyContain(f => f.Severity == ContentFault.Warning);
        report.Faults[^1].Code.Should().Be(ContentCodes.TooManyFaults);

        report.Error("a.json", "", ContentCodes.OverLimit, "an error");
        report.ExitCode.Should().Be(1);
        report.Faults.Should().ContainSingle(f => f.Severity == ContentFault.Error).Which.Code.Should().Be(ContentCodes.OverLimit);
    }

    /// <summary>A file read after the list is full is still refused: the errors are counted, listed or not</summary>
    [Fact]
    public void ABadFile_IsRefused_WhenTheErrorsAreNoLongerListed()
    {
        var report = new ContentReport();
        for (var i = 0; i < 300; i++) report.Error("a.json", "", "bad_value", "an error");

        ContentFiles.Parse("b.json", """{ "a": 1, "a": 2 }""", report).Should().BeNull();

        report.ErrorCount.Should().Be(301);
    }

    [Fact]
    public void AFile_IsReadOnlyFromInsideItsFolder_AndNotWhenTooBig()
    {
        var report = new ContentReport();
        var ok = Write("a.json", Utf8("{}"));
        ContentFiles.Read(_root, ok, 100, report).Should().NotBeNull();
        ContentFiles.Read(_root, Path.Combine(_root, "..", "elsewhere.json"), 100, report).Should().BeNull();
        report.Faults.Should().ContainSingle(f => f.Code == ContentCodes.PathOutsideFolder);

        var big = Write("big.json", new byte[200]);
        ContentFiles.Read(_root, big, 100, report).Should().BeNull();
        report.Faults.Should().Contain(f => f.Code == ContentCodes.TooBig && f.Message.Contains("200"));
        ContentFiles.Read(_root, Path.Combine(_root, "missing.json"), 100, report).Should().BeNull();
        report.Faults.Should().Contain(f => f.Code == ContentCodes.FileUnreadable);
    }

    [Fact]
    public void TheText_IsStrictUtf8_WithNoControlCharacter()
    {
        var report = new ContentReport();
        ContentFiles.Decode("a.json", Utf8("{ \"a\": \"caf\u00e9\" }\r\n"), report).Should().NotBeNull();
        ContentFiles.Decode("b.json", [0x7B, 0xFF, 0x7D], report).Should().BeNull();
        ContentFiles.Decode("c.json", Utf8("{\n\"a\": \"x\u0001\" }"), report).Should().BeNull();
        report.Faults.Select(f => f.Code).Should().Equal(ContentCodes.InvalidUtf8, ContentCodes.ControlCharacter);
        report.Faults[1].Message.Should().Contain("line 2");
    }

    [Fact]
    public void TheParse_RefusesADuplicateName_AndTooDeepAndBrokenJson_AndSaysWhere()
    {
        var report = new ContentReport();
        ContentFiles.Parse("a.json", "{ \"steps\": [ { \"a\": 1, \"a\": 2 } ] }", report).Should().BeNull();
        report.Faults.Should().ContainSingle(f => f.Code == ContentCodes.DuplicateName && f.Pointer == "/steps/0/a");

        var deep = new ContentReport();
        ContentFiles.Parse("d.json", string.Concat(Enumerable.Repeat("[", 60)) + string.Concat(Enumerable.Repeat("]", 60)), deep).Should().BeNull();
        deep.Faults.Should().ContainSingle(f => f.Code == ContentCodes.TooDeep);

        var broken = new ContentReport();
        ContentFiles.Parse("b.json", "{ \"a\": ", broken).Should().BeNull();
        broken.Faults.Should().ContainSingle(f => f.Code == ContentCodes.InvalidJson);

        var fine = new ContentReport();
        ContentFiles.Parse("f.json", "{ \"$schema\": \"./x.json\", \"$ref\": \"http://nowhere\" } // c", fine).Should().NotBeNull("$ref and $schema are plain text");
        fine.Faults.Should().BeEmpty();
    }

    [Fact]
    public void TheFolder_IsListedByName_AtMostTwoHundredFiles()
    {
        for (var i = 0; i < 205; i++) File.WriteAllText(Path.Combine(_root, $"f{i:000}.json"), "{}");
        var report = new ContentReport();
        var list = ContentFiles.List(_root, ".json", report);
        list.Should().HaveCount(ContentFiles.MaxFiles);
        report.Faults.Should().ContainSingle(f => f.Code == ContentCodes.TooManyFiles);
        list[0].Should().EndWith("f000.json");
    }

    [Fact]
    public void TheNamesAFileMayUse_AreTheMembersOfTheRecords_OthersAnErrorWithTheirPointer()
    {
        var node = JsonNode.Parse("""
            { "id": "a", "steps": [ { "count": 2 }, { "count": 3, "cuont": 4 } ],
              "one": { "count": 1, "extra": true }, "other": 1 }
            """)!;
        var report = new ContentReport();
        ContentShape.Strip(node, typeof(Outer), "q.json", report);

        report.Faults.Select(f => (f.Pointer, f.Code)).Should().BeEquivalentTo(new[]
        {
            ("/steps/1/cuont", ContentCodes.UnknownField), ("/one/extra", ContentCodes.UnknownField), ("/other", ContentCodes.UnknownField),
        });
        JsonSerializer.Deserialize<Outer>(node.ToJsonString(), Strict)!.Id.Should().Be("a");
    }

    internal sealed record WithDictionary(IReadOnlyDictionary<string, Inner>? Set = null);

    internal sealed class NotARecord
    {
        public int A { get; set; }
    }

    internal interface IThing;

    internal readonly record struct Pair(int A);

    internal sealed record WithInterface(IThing? Thing = null);

    internal sealed record WithStruct(Pair Thing = default);

    internal sealed record WithClass(NotARecord? Thing = null);

    /// <summary>A folder that is a link to somewhere else: a symbolic link, or on Windows a junction (which needs no elevation)</summary>
    private static bool TryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!OperatingSystem.IsWindows()) return false;
        }

        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false });
        process!.WaitForExit();
        return process.ExitCode == 0;
    }

    [Fact]
    public void AFolderThatIsALink_InsideTheRoot_LeadsOutAndIsRefused()
    {
        var outside = Directory.CreateTempSubdirectory("outside").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "secret.json"), "{}");
            if (!TryLink(Path.Combine(_root, "link"), outside)) return; // the system refuses links here: nothing to test
            var report = new ContentReport();
            ContentFiles.Read(_root, Path.Combine(_root, "link", "secret.json"), 100, report).Should().BeNull();
            report.Faults.Should().ContainSingle(f => f.Code == ContentCodes.PathOutsideFolder);
        }
        finally
        {
            if (Directory.Exists(Path.Combine(_root, "link"))) Directory.Delete(Path.Combine(_root, "link"));
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public void ADirectoryIsNotAFile_AndAMissingFolderIsAFault()
    {
        Directory.CreateDirectory(Path.Combine(_root, "d.json"));
        var report = new ContentReport();
        ContentFiles.Read(_root, Path.Combine(_root, "d.json"), 100, report).Should().BeNull();
        ContentFiles.List(Path.Combine(_root, "nothing"), ".json", report).Should().BeEmpty();
        report.Faults.Should().HaveCount(2).And.OnlyContain(f => f.Code == ContentCodes.FileUnreadable);
    }

    [Fact]
    public void TheReport_CutsAndCleansTheFileAndThePointerAsWellAsTheMessage_SoNoLogLineIsForged()
    {
        var report = new ContentReport();
        report.Error("evil\r\n[fatal] ok" + new string('f', 300), "/a\n/b\u202e" + new string('p', 300), "bad_value", "msg\u0001\r\nnew line");
        var fault = report.Faults[0];
        fault.File.Length.Should().BeLessThanOrEqualTo(ContentReport.MaxFile);
        fault.Pointer.Length.Should().BeLessThanOrEqualTo(ContentReport.MaxPointer);
        new[] { fault.File, fault.Pointer, fault.Message }.Should().OnlyContain(t => !ContentText.HasBad(t));
        fault.Message.Should().Be("msg???new line");
    }

    [Theory]
    [InlineData("{ \"a\": \"x\\u0001\" }")]
    [InlineData("{ \"a\": \"x\\u202e\" }")]
    [InlineData("{ \"a\": \"x\\ud800\" }")]
    [InlineData("{ \"a\\u0007\": 1 }")]
    public void ABadCharacterThatComesInAnEscape_IsRefusedLikeTheRawOne(string json)
    {
        var report = new ContentReport();
        ContentFiles.Parse("a.json", json, report).Should().BeNull();
        report.Faults.Should().NotBeEmpty();
    }

    [Fact]
    public void ACutNeverSplitsASurrogatePair()
    {
        var text = "ab" + char.ConvertFromUtf32(0x1F600) + "cd"; // the pair is the 3rd and 4th units
        ContentText.Clean(text, 3).Should().Be("ab");
        ContentText.Clean(text, 4).Should().Be("ab" + char.ConvertFromUtf32(0x1F600));
        ContentText.HasBad(ContentText.Clean(text, 3)).Should().BeFalse();
    }

    [Fact]
    public void ADictionaryHasItsValuesWalked_AndAClassItCannotReadFailsClosed()
    {
        var node = JsonNode.Parse("""{ "set": { "anything": { "count": 1, "extra": 2 } } }""")!;
        var report = new ContentReport();
        ContentShape.Strip(node, typeof(WithDictionary), "q.json", report);
        report.Faults.Should().ContainSingle(f => f.Pointer == "/set/anything/extra" && f.Code == ContentCodes.UnknownField);

        var thing = () => ContentShape.Strip(JsonNode.Parse("""{ "thing": { "a": 1 } }""")!, typeof(WithClass), "q.json", new ContentReport());
        thing.Should().Throw<InvalidOperationException>();
        var asInterface = () => ContentShape.Strip(JsonNode.Parse("""{ "thing": { "a": 1 } }""")!, typeof(WithInterface), "q.json", new ContentReport());
        asInterface.Should().Throw<InvalidOperationException>();
        var asStruct = () => ContentShape.Strip(JsonNode.Parse("""{ "thing": { "a": 1 } }""")!, typeof(WithStruct), "q.json", new ContentReport());
        asStruct.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void TheCommand_ListsAFolderOrTakesAFile_PrintsTheReport_AndExitsOneOnAnError()
    {
        File.WriteAllText(Path.Combine(_root, "a.json"), "{}");
        var seen = new List<string>();
        using var output = new StringWriter();
        ContentCommand.Run(["--check-x", _root], "--check-x", ".json", 100, (files, report) => { seen.AddRange(files.Select(f => f.Name)); report.Warn("a.json", "", "bad_value", "w"); }, output).Should().Be(0);
        seen.Should().Equal("a.json");
        output.ToString().Should().Contain("\"code\": \"bad_value\"");

        ContentCommand.Run(["--check-x", Path.Combine(_root, "nothing.json")], "--check-x", ".json", 100, (_, _) => { }, output).Should().Be(1);
        ContentCommand.Run(["--check-x"], "--check-x", ".json", 100, (_, _) => { }, output).Should().Be(1);
        ContentCommand.Run(["--other"], "--check-x", ".json", 100, (_, _) => { }, output).Should().BeNull();
    }

}
