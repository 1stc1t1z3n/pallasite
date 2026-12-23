using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>S2-68: healing, blessing and cleansing a party member is taking part in its fight; what helps nobody is not</summary>
public sealed class PartyTakingPartSkillTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private async Task<(HeadlessClient Bot, PlayerEntity Player)> ShamanAsync(string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, EPlayerClassGendered.SHAMAN_MALE);
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
            player.Skills.SetLevel(ESkill.CURE, ESkillLevel.NORMAL17);
            player.Skills.SetLevel(ESkill.SWIFTNESS, ESkillLevel.NORMAL17);
            player.Health = player.GetPoint(EPoint.MAX_HP);
            player.Mana = player.GetPoint(EPoint.MAX_SP);
            player.ForgetTakingPart();
        });
        return (bot, player);
    }

    private static async Task PartyAsync(HeadlessClient leader, PlayerEntity lead, HeadlessClient guest, PlayerEntity member, CancellationToken ct)
    {
        await leader.SendAsync(new PartyInviteRequest { Vid = member.Vid }, ct);
        await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await leader.WaitForAsync<PartyLink>(p => p.Pid == member.Player.Id, Timeout, ct);
    }

    private async Task<(HeadlessClient Healer, PlayerEntity HealerPlayer, HeadlessClient Friend, PlayerEntity FriendPlayer)> PairAsync(string name, CancellationToken ct)
    {
        var (healer, healerPlayer) = await ShamanAsync(name + "H", ct);
        var (friend, friendPlayer) = await ShamanAsync(name + "F", ct);
        await PartyAsync(healer, healerPlayer, friend, friendPlayer, ct);
        await server.OnTheTickAsync(() => { healerPlayer.ForgetTakingPart(); friendPlayer.ForgetTakingPart(); }); // joining counts as taking part: start idle
        return (healer, healerPlayer, friend, friendPlayer);
    }

    private static async Task CastAsync(HeadlessClient healer, ESkill skill, PlayerEntity target, CancellationToken ct)
    {
        await healer.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = (int)target.Vid }, ct);
        await healer.SyncAsync(ct);
    }

    [Fact]
    public async Task AHeal_OnAMemberWhoNeededIt_TakesPart_OnAFullOne_DoesNot()
    {
        var ct = TestContext.Current.CancellationToken;
        var (healer, healerPlayer, friend, friendPlayer) = await PairAsync("Cura1", ct);
        await using var _ = healer;
        await using var __ = friend;

        await CastAsync(healer, ESkill.CURE, friendPlayer, ct);
        healerPlayer.IsTakingPart.Should().BeFalse("nothing to heal and nothing to take off");

        await server.OnTheTickAsync(() => friendPlayer.Health -= 50);
        await CastAsync(healer, ESkill.CURE, friendPlayer, ct);
        healerPlayer.IsTakingPart.Should().BeTrue();
        friendPlayer.IsTakingPart.Should().BeFalse("the one healed took no part");
    }

    [Fact]
    public async Task TakingAnEffectOff_OfAMemberWhoHadOne_TakesPart()
    {
        var ct = TestContext.Current.CancellationToken;
        var (healer, healerPlayer, friend, friendPlayer) = await PairAsync("Cura2", ct);
        await using var _ = healer;
        await using var __ = friend;
        await server.OnTheTickAsync(() => friendPlayer.StartDamageOverTime(EDamageType.POISON, healerPlayer, 1, 30, TimeSpan.FromSeconds(30)));

        await CastAsync(healer, ESkill.CURE, friendPlayer, ct);

        friendPlayer.IsPoisoned.Should().BeFalse();
        healerPlayer.IsTakingPart.Should().BeTrue("full life, but it took the poison off");
    }

    [Fact]
    public async Task ABlessing_OnAMember_TakesPart_OnOneself_DoesNot()
    {
        var ct = TestContext.Current.CancellationToken;
        var (healer, healerPlayer, friend, friendPlayer) = await PairAsync("Bencao", ct);
        await using var _ = healer;
        await using var __ = friend;

        await CastAsync(healer, ESkill.SWIFTNESS, healerPlayer, ct);
        healerPlayer.IsTakingPart.Should().BeFalse("a blessing on oneself");

        await CastAsync(healer, ESkill.SWIFTNESS, friendPlayer, ct);
        friendPlayer.HasAffect((uint)ESkill.SWIFTNESS).Should().BeTrue();
        healerPlayer.IsTakingPart.Should().BeTrue();
    }

    [Fact]
    public async Task AHealerWhoNeverHits_SharesTheExperienceOfThePartysKill()
    {
        var ct = TestContext.Current.CancellationToken;
        var (healer, healerPlayer, fighter, fighterPlayer) = await PairAsync("Cuidador", ct);
        await using var _ = healer;
        await using var __ = fighter;
        await server.OnTheTickAsync(() =>
        {
            healerPlayer.SetPoint(EPoint.LEVEL, 3);
            fighterPlayer.SetPoint(EPoint.LEVEL, 3);
        });
        await server.OnTheTickAsync(() => fighterPlayer.Health = fighterPlayer.GetPoint(EPoint.MAX_HP) - 20);
        await CastAsync(healer, ESkill.CURE, fighterPlayer, ct);
        healerPlayer.IsTakingPart.Should().BeTrue("the heal counted");
        var dog = server.SpawnMonster(TestServer.WildDog, fighterPlayer.PositionX + 100, fighterPlayer.PositionY);
        await fighter.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);

        await TestServer.KillAsync(fighter, fighterPlayer, dog, ct, 0);
        fighterPlayer.GetPoint(EPoint.EXPERIENCE).Should().BeGreaterThan(0);

        await fighter.SyncAsync(ct);
        await healer.SyncAsync(ct);
        healerPlayer.GetPoint(EPoint.EXPERIENCE).Should().BeGreaterThan(0, "it healed, and that is taking part");
    }
}
