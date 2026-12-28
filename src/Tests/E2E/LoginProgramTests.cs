using System.Text.Json;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace E2E;

/// <summary>
/// The programs that check passwords are built with no quick JIT for methods with loops. With it, the hash starts unoptimized and stays so
/// while the process compiles new code, so just after a start a check takes many times longer and logins go unanswered
/// </summary>
public class LoginProgramTests
{
    private const string Setting = "System.Runtime.TieredCompilation.QuickJitForLoops";

    [Fact]
    public void TheSingleServer_AndTheseTests_HaveNoQuickJitForLoops()
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pallasite.Single.runtimeconfig.json")));
        config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties").TryGetProperty(Setting, out var value).Should().BeTrue();
        value.GetBoolean().Should().BeFalse();
        AppContext.GetData(Setting)?.ToString().Should().Be("false", "the tests' servers are as the programs");
    }

    [Fact]
    public void TheAuthServer_HasNoQuickJitForLoops()
    {
        // the auth program is not built into this folder: its project is read
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Pallasite.slnx"))) folder = folder.Parent;
        folder.Should().NotBeNull();

        XDocument.Load(Path.Combine(folder.FullName, "Executables", "Auth", "Auth.csproj"))
            .Descendants("TieredCompilationQuickJitForLoops").Should().ContainSingle().Which.Value.Should().Be("false");
    }
}
