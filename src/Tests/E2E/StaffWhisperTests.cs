using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game.Persistence.Entities;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>S2-137: a staff member's whisper arrives with type 5, everybody else's with type 0</summary>
public class StaffWhisperTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task OnlyAStaffMembersWhisper_CarriesTheStaffTypeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (staff, _) = await server.EnterGameAsync("fala1", "Mestre", ct);
        await using var _ = staff;
        var (player, _) = await server.EnterGameAsync("fala2", "Jogador", ct);
        await using var __ = player;
        // a group without the moderation commands is not staff
        await server.OnTheTickAsync(() => server.Player("Jogador").Groups.Add(Guid.NewGuid()));
        await server.OnTheTickAsync(() => server.Player("Mestre").Groups.Add(PermGroup.OperatorGroup));

        await staff.SendAsync(new WhisperIncoming { NameTo = "Jogador", Message = "ola" }, ct);
        var fromStaff = await player.WaitForAsync<WhisperOutcoming>(w => w.NameFrom == "Mestre", HeadlessClient.DefaultTimeout, ct);
        fromStaff.Type.Should().Be(WhisperType.STAFF);

        await player.SendAsync(new WhisperIncoming { NameTo = "Mestre", Message = "ola" }, ct);
        var answer = await staff.WaitForAsync<WhisperOutcoming>(w => w.NameFrom == "Jogador", HeadlessClient.DefaultTimeout, ct);
        answer.Type.Should().Be(WhisperType.CHAT);
    }
}
