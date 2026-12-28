using System.Text.Json;
using System.Xml.Linq;
using AwesomeAssertions;
using Xunit;

namespace E2E;

/// <summary>
/// The auth program, and these tests, are built with no quick JIT for methods with loops. With it, the hash starts unoptimized and stays so
/// while the process compiles new code, so just after a start a check takes many times longer and logins go unanswered. Single, which
/// checks passwords too, is not built so: its world tick would take up to a third more instructions
/// </summary>
public class LoginProgramTests
{
    private const string Setting = "System.Runtime.TieredCompilation.QuickJitForLoops";

    [Fact]
    public void TheseTests_HaveNoQuickJitForLoops() =>
        (AppContext.GetData(Setting)?.ToString()).Should().Be("false", "the tests' servers would leave their first logins unanswered");

    [Fact]
    public void TheSingleServer_KeepsTheQuickJit_ForItsTick()
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pallasite.Single.runtimeconfig.json")));
        var options = config.RootElement.GetProperty("runtimeOptions");
        (options.TryGetProperty("configProperties", out var properties) && properties.TryGetProperty(Setting, out _))
            .Should().BeFalse("with it the game loses the profile-guided code of its loops");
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
