using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;

namespace Game.Tests;

public class JobManagerTests
{
    private static JobManager FromDefaults() =>
        new(NullLogger<JobManager>.Instance, new ConfigurationBuilder().AddPallasiteDefaults().Build());

    // Start HP per job in the defaults: warrior 600, ninja 650, sura 650, shaman 700
    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, EPlayerClassGendered.WARRIOR_FEMALE, 600u)]
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, EPlayerClassGendered.NINJA_MALE, 650u)]
    [InlineData(EPlayerClassGendered.SURA_MALE, EPlayerClassGendered.SURA_FEMALE, 650u)]
    [InlineData(EPlayerClassGendered.SHAMAN_FEMALE, EPlayerClassGendered.SHAMAN_MALE, 700u)]
    public void BothGendersOfAJobGetTheSameJob(EPlayerClassGendered first, EPlayerClassGendered second, uint startHp)
    {
        var jobs = FromDefaults();

        jobs.Get(first).Should().BeSameAs(jobs.Get(second));
        jobs.Get(second).StartHp.Should().Be(startHp);
    }

    // S1-39: the stat of the attack grade with ST, as the original
    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, EPoint.ST)]
    [InlineData(EPlayerClassGendered.NINJA_MALE, EPoint.DX)]
    [InlineData(EPlayerClassGendered.SURA_FEMALE, EPoint.ST)]
    [InlineData(EPlayerClassGendered.SHAMAN_FEMALE, EPoint.IQ)]
    public void AttackStatusInTheDefaults(EPlayerClassGendered job, EPoint stat) =>
        FromDefaults().Get(job).AttackStatus.Should().Be(stat);

    [Fact]
    public void TheLycanHasItsOwn_AndARealmsListOfFourStillStarts()
    {
        var lycan = FromDefaults().Get(EPlayerClassGendered.LYCAN_MALE);
        (lycan.St, lycan.Ht, lycan.Dx, lycan.Iq, lycan.StartHp, lycan.HpPerHt).Should().Be(((byte)2, (byte)6, (byte)6, (byte)2, 600u, 40u));

        var four = new ConfigurationBuilder().AddInMemoryCollection(Enumerable.Range(0, 4)
            .Select(i => new KeyValuePair<string, string?>($"job:{i}:StartHp", "600"))).Build();
        // the fifth is filled in from the defaults
        new JobManager(NullLogger<JobManager>.Instance, four).Get(EPlayerClassGendered.LYCAN_MALE).Should().BeEquivalentTo(lycan);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    public void AJobListThatDoesNotMatchTheJobsFailsAtStartup(int count)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(Enumerable.Range(0, count)
            .Select(i => new KeyValuePair<string, string?>($"job:{i}:StartHp", "600"))).Build();

        var create = () => new JobManager(NullLogger<JobManager>.Instance, config);

        create.Should().Throw<InvalidOperationException>().WithMessage("*expected 4*");
    }

    [Fact]
    public void AnUnknownClassIsRejected()
    {
        var get = () => FromDefaults().Get((EPlayerClassGendered)9);

        // the old bound (> instead of >=) let it through to the list indexer
        get.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("playerClass");
    }
}
