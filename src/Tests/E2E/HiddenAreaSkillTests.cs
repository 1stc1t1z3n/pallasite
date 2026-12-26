using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// A hidden player in the area of a melee skill whose victims the client names. The skill row is as the data has it (skill 2: melee, 12 hits, range 200,
/// attack flags only: no splash flag, not self only), so the server cannot rely on a flag to spread it
/// </summary>
public sealed class HiddenAreaSkillTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    internal const string SpinAsInTheData = "2\tSwordSpin\t1\t1\t40\t0\tNONE\t-300\t0\t0\t0\t60\t-300\t0\tATTACK,USE_MELEE_DAMAGE\t\tNONE\t0\t0\t\t0\t0\tMELEE\t12\t1\t0\t200";

    private static async Task<(TestServer Server, HeadlessClient A, HeadlessClient B, PlayerEntity PlayerA, PlayerEntity PlayerB)> SceneAsync(CancellationToken ct)
    {
#pragma warning disable CA2000 // the caller disposes the server
        var server = new TestServer { SkillRows = [SpinAsInTheData] };
#pragma warning restore CA2000
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("hareaa", "HAreaA", ct);
        var (b, _) = await server.EnterGameAsync("hareab", "HAreaB", ct, EPlayerClassGendered.WARRIOR_MALE);
        var pa = (PlayerEntity)server.Player("HAreaA");
        var pb = (PlayerEntity)server.Player("HAreaB");
        await b.WaitForAsync<SpawnCharacter>(c => c.Vid == pa.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            pb.SetPoint(EPoint.LEVEL, 30);
            pb.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            pb.Skills.SetLevel(ESkill.SWORD_SPIN, ESkillLevel.NORMAL17);
            pb.Mana = pb.GetPoint(EPoint.MAX_SP);
        });
        await a.ChatAsync("/pvp " + pb.Name, ct);
        await b.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);
        await b.ChatAsync("/pvp " + pa.Name, ct);
        await a.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);
        await server.OnTheTickAsync(() => pa.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true));
        await b.WaitForAsync<RemoveCharacter>(r => r.Vid == pa.Vid, Timeout, ct);
        return (server, a, b, pa, pb);
    }

    [Fact]
    public async Task TheSwordSpin_AsInTheData_FindsAHiddenPlayerRoundItsUserAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, a, b, pa, _) = await SceneAsync(ct);
        await using var _s = server;
        await using var _a = a;
        await using var _b = b;
        var health = pa.Health;

        await b.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.SWORD_SPIN, TargetVid = 0 }, ct); // nobody named: his client does not know him
        await b.WaitForAsync<SpawnCharacter>(c => c.Vid == pa.Vid, Timeout, ct);

        pa.Hidden.Should().BeFalse("an area that covers him shows him");
        pa.Health.Should().BeLessThan(health, "and hurts him");
    }

    [Fact]
    public async Task TheSwordSpin_LeavesAHiddenPlayerOutsideItsRangeAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, a, b, pa, pb) = await SceneAsync(ct);
        await using var _s = server;
        await using var _a = a;
        await using var _b = b;
        await server.OnTheTickAsync(() => pa.Move(pb.PositionX + 1000, pb.PositionY));
        var health = pa.Health;
        var mark = b.PacketLog.Count;

        await b.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.SWORD_SPIN, TargetVid = 0 }, ct);
        await b.SyncAsync(ct);

        pa.Hidden.Should().BeTrue();
        pa.Health.Should().Be(health);
        b.PacketLog.Skip(mark).Select(e => e.Packet).OfType<SpawnCharacter>().Should().NotContain(c => c.Vid == pa.Vid, "the user learns nothing");
    }
}
