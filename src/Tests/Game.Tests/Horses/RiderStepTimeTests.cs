using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The time of a step is what it takes at the pace of whoever walks it: on foot, in the saddle (the horse's percent of the
/// pace, no bonus of speed) and in a form (the monster's own run). It is what the others are told and what the server moves
/// him by between steps
/// </summary>
public sealed class RiderStepTimeTests : IDisposable
{
    private const uint FormVnum = 42;
    private const int Distance = 5000;
    private readonly TickWorld _tick = new(0, 1, configure: c => c.AddSingleton<IAnimationManager>(new Runs()));

    public void Dispose() => _tick.Dispose();

    /// <summary>Everyone runs 500 units a second, a form (monster 42) 1,000</summary>
    private sealed class Runs : IAnimationManager
    {
        public Animation? GetAnimation(uint id, AnimationType type, AnimationSubType subType) =>
            type == AnimationType.ATTACK ? null : new Animation(1, 0, id == FormVnum ? -1000 : -500, 0);
    }

    private PlayerEntity Walker() => _tick.Players[0];

    private uint StepTime(PlayerEntity player)
    {
        player.Goto(player.PositionX + Distance, player.PositionY, _tick.Now);
        return player.MovementDuration;
    }

    [Fact]
    public void OnFoot_TheStepTakesThePaceOfTheRace() => StepTime(Walker()).Should().Be(10_000);

    [Fact]
    public void InTheSaddle_TheStepTakesTheHorsesTime_NotTheWalksAndNotTheBonus()
    {
        var player = Walker();
        player.GiveHorse(25);
        player.GetOnHorse(anywhere: true).Should().BeNull();
        player.MovementSpeed = 150; // the bonus of boots or a potion is not the horse's

        StepTime(player).Should().Be(10_000 * 100 / 260);
    }

    [Fact]
    public void InAForm_TheStepTakesTheMonstersRun()
    {
        var player = Walker();
        player.StaffForm(FormVnum).Should().BeNull();

        StepTime(player).Should().Be(5_000);
    }

    [Fact]
    public void InTheSaddle_TheServerIsHalfWayWhenHalfTheTimeHasPassed()
    {
        var player = Walker();
        player.GiveHorse(25);
        player.GetOnHorse(anywhere: true);
        var x = player.PositionX;
        StepTime(player);

        _tick.Tick(10_000 * 100 / 260 / 2.0); // half of the horse's time, not of the walk's

        player.PositionX.Should().BeCloseTo(x + Distance / 2, 5);
    }

    [Fact]
    public void GettingOnInTheMiddleOfAStep_DoesNotMoveHim_AndTheStepEndsWhenItWasToEnd()
    {
        var player = Walker();
        var x = player.PositionX;
        StepTime(player).Should().Be(10_000);
        _tick.Tick(5_000);
        var half = player.PositionX;
        half.Should().BeCloseTo(x + Distance / 2, 5);

        player.GiveHorse(25);
        player.GetOnHorse(anywhere: true);
        _tick.Tick(0.2);
        player.PositionX.Should().BeCloseTo(half, 5, "mounting is not a jump");

        _tick.Tick(5_000);
        player.PositionX.Should().Be(x + Distance);
    }

    [Fact]
    public void GettingOffInTheMiddleOfAStep_DoesNotMoveHim()
    {
        var player = Walker();
        player.GiveHorse(25);
        player.GetOnHorse(anywhere: true);
        var x = player.PositionX;
        var time = StepTime(player);
        _tick.Tick(time / 2.0);
        var half = player.PositionX;

        player.GetOffHorse();
        _tick.Tick(0.2);
        player.PositionX.Should().BeCloseTo(half, 5);

        _tick.Tick(time / 2.0);
        player.PositionX.Should().Be(x + Distance);
        StepTime(player).Should().Be(10_000, "the next step is on foot");
    }
}
