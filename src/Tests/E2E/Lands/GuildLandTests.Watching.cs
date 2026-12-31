using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

// S2-54: the build mode's lines are read by the chat before the commands; who watches builds nothing and pulls nothing down
public sealed partial class GuildLandTests
{
    [Fact]
    public async Task ALeaderWhoWatches_NeitherBuildsNorPullsDownAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Sombra", ct);
        await GiveMaterialsAsync(server, owner);
        await AskAsync(owner, Line(Stone, x: 60_900, y: 60_200), Texts.Lands.Built, ct);
        var stone = (await SeesBuildingAsync(owner, Stone, ct)).Vid;
        await server.OnTheTickAsync(() =>
        {
            owner.Player.Groups.Add(PermGroup.OperatorGroup);
            ((PlayerEntity)owner.Player).ToggleWatching().Should().NotBeNull();
        });

        foreach (var line in new[] { Line(House), $"/build d {stone}" })
        {
            await SayAsync(owner, line, ct);
            await HearsAsync(owner, Pt(Texts.Gm.Watching), ct);
        }

        (await BuiltAsync(server)).Should().Equal((Stone, 0));
    }
}
