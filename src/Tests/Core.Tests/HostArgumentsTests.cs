using AwesomeAssertions;
using Pallasite;
using Xunit;

namespace Core.Tests;

/// <summary>A misspelt command never starts a real server; every setting that goes in by the command line today goes on</summary>
public sealed class HostArgumentsTests
{
    private static (int? Code, string Said) Check(params string[] args)
    {
        using var output = new StringWriter();
        var code = HostArguments.Check(args, output, "--check-quests", "--play-quest", "create-account");
        return (code, output.ToString());
    }

    [Theory]
    [InlineData("--chek-quests", "data/quests")]
    [InlineData("--check-quest", "C:\\data\\quests")]
    [InlineData("--Check-Quests", "data/quests")]
    [InlineData("--check-quests=data/quests")]
    [InlineData("--check_quests", "data/quests")]
    [InlineData("-check-quests", "data/quests")]
    [InlineData("\u2013check-quests", "data/quests")]
    [InlineData("check-quests", "data/quests")]
    [InlineData("--create-account")]
    [InlineData("--text")]
    [InlineData("--data", "data")]
    [InlineData("--environment=Development", "--chek-quests")]
    [InlineData("--Game:X", "1", "--chek-quests")]
    public void AnUnknownOption_IsRefusedWithTheOnesThereAre(params string[] args)
    {
        var (code, said) = Check(args);

        code.Should().Be(1);
        said.Should().Contain("nothing was started").And.Contain("--check-quests, --play-quest, create-account").And.Contain("--Section:Name=value").And.Contain("--environment");
    }

    [Theory]
    [InlineData]
    [InlineData("--environment=Development", "--Serilog:MinimumLevel:Default=Error")] // the tests and the load test
    [InlineData("--Database:Provider", "mysql", "--Database:ConnectionString", "Server=localhost;Database=game;Uid=metin2;Pwd=metin2;")] // the migrations
    [InlineData("--Cache:Password", "--starts-with-two-signs")]
    [InlineData("--Game:Quests:Off:0=sino_01", "--game:quests:refusebadtexts", "true", "--maps:0=metin2_map_a1")]
    [InlineData("--urls", "http://127.0.0.1:5000")]
    [InlineData("--URLS=http://127.0.0.1:5000", "--contentRoot=/srv", "--applicationName", "Pallasite.Game", "--http_ports=5000")]
    [InlineData("--shutdownTimeoutSeconds", "60", "--HTTPS_PORT=443")] // only a web host reads these
    [InlineData("--otel_service_name=game")]
    [InlineData("--OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317")]
    [InlineData("--", "word", "-x", "/Game:X=1")] // .NET has never said anything of these
    public void ASettingOfTheServer_GoesOn(params string[] args) => Check(args).Should().Be((null, ""));

    [Theory]
    [InlineData("--pasword=secret")]
    [InlineData("--pasword", "secret")]
    public void ARefusal_DoesNotSayTheValue(params string[] args)
    {
        Check(args).Said.Should().Contain("--pasword").And.NotContain("secret");
    }

    [Theory]
    [InlineData("--help", "--check-quests")]
    [InlineData("--version", ".")]
    public void HelpAndVersion_AnswerAndStartNothing(string option, string says)
    {
        var (code, said) = Check(option);

        code.Should().Be(0);
        said.Should().Contain(says);
    }
}
