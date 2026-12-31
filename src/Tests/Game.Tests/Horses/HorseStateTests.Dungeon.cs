using AwesomeAssertions;
using Pallasite.Game;

namespace Game.Tests;

/// <summary>Horses in a copy of a map (horse.md): a dungeon's takes them, any other does not</summary>
public sealed partial class HorseStateTests
{
    [Fact]
    public void InACopyThatTakesHorses_TheRiderStaysInTheSaddle_AndMayMountAndCallInside()
    {
        var rider = Rider(5);
        rider.GetOnHorse(anywhere: true).Should().BeNull();
        var copy = _tick.World.MakeCopy("test_map", 10)!;
        copy.Horses = true;

        _tick.World.Enter(rider.Player.Id, copy, (rider.PositionX, rider.PositionY), (40_000, 40_000)).Should().NotBeNull();
        rider.MountVnum.Should().NotBe(0u, "he rides in");

        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));
        rider.GetOffHorse();
        ((Microsoft.Extensions.Time.Testing.FakeTimeProvider)_tick.Get<TimeProvider>()).Advance(TimeSpan.FromSeconds(3));
        rider.Map = copy;
        rider.GetOnHorse(anywhere: true).Should().BeNull("inside the copy");
    }
}
