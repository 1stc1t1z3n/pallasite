using System.Buffers.Binary;
using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The ninja's skills that end behind their victim: the server puts him there and sends the place, and the movement check goes on from it</summary>
public sealed class SkillLeapTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Theory]
    [InlineData(EPlayerClassGendered.NINJA_MALE, ESkill.FAST_ATTACK, true)]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, ESkill.THREE_WAY_CUT, false)]
    public async Task ALeapSkill_PutsThePlayerBehindHisVictim_AndASkillWithoutOneDoesNotAsync(EPlayerClassGendered job, ESkill skill, bool leaps)
    {
        var ct = TestContext.Current.CancellationToken;
        var name = "Salto" + (int)job;
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, job);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
        });
        var (x, y) = await server.ReadAsync(() => (player.PositionX, player.PositionY));
        var dog = server.SpawnMonster(TestServer.WildDog, x + 400, y);
        try
        {
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);

            await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = (int)dog.Vid }, ct);
            await bot.SyncAsync(ct);

            if (leaps)
            {
                var told = await bot.WaitForAsync<SyncPositionOut>(p => BinaryPrimitives.ReadUInt32LittleEndian(p.Data) == player.Vid, Timeout, ct);
                BinaryPrimitives.ReadInt32LittleEndian(told.Data.AsSpan(4)).Should().Be(dog.PositionX + 100);
                player.PositionX.Should().Be(dog.PositionX + 100);
            }
            else
            {
                player.PositionX.Should().Be(x, "a skill that is not listed does not move its user");
            }
        }
        finally
        {
            await server.OnTheTickAsync(() => dog.Map?.DespawnEntity(dog));
        }
    }
}
