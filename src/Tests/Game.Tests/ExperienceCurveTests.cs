using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

/// <summary>The launch curve, docs/design/data/exp.csv (BAL-10), through the server's own loader</summary>
public class ExperienceCurveTests
{
    [Fact]
    public async Task TheLaunchCurve_Has99LevelsThatOnlyGrow()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "design", "data"))) dir = dir.Parent;
        using var files = new PhysicalFileProvider(Path.Combine(dir!.FullName, "docs", "design", "data"));
        var experience = new ExperienceManager(NullLogger<ExperienceManager>.Instance, files);

        await experience.LoadAsync(TestContext.Current.CancellationToken);

        experience.MaxLevel.Should().Be(99);
        var needed = Enumerable.Range(1, 99).Select(level => experience.GetNeededExperience((byte)level)).ToList();
        needed[0].Should().Be(300);
        needed.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        needed[^1].Should().BeLessThan(int.MaxValue);
    }
}
