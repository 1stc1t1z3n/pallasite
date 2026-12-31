using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Lands;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

public class BuildingRulesTests
{
    [Fact]
    public void ABuilding_IsKnownToNobodyWhoClicksOrTargetsIt()
    {
        var building = new BuildingEntity(Substitute.For<IAnimationManager>(), 7, 14043, 0, 0);

        PlayerEntity.Known(building, Substitute.For<IEntity>()).Should().BeNull();
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void TheMostDecorations_IsCheckedAtTheStart(int most, bool valid) =>
        new GuildLandOptions { MaxDecorations = most }.MaxDecorationsIsValid.Should().Be(valid);
}
