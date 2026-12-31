using AwesomeAssertions;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

// S2-54: while one of the two watches, the lovers' items are as when they are apart, as the heart says
public sealed partial class MarriageLoveTests
{
    [Fact]
    public async Task WhileOneOfThePairWatches_NeitherGetsTheOthersLoversItemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("ver1", "Ver1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("ver2", "Ver2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Ver1"), (PlayerEntity)server.Player("Ver2"));
        await RowAsync(server, pa, pb, MarriageState.Married, 10, ct);
        await WearAsync(server, a, pa, TestServer.ExperienceRing, ct);
        await WearAsync(server, b, pb, TestServer.HalvingCharm, ct);
        await UntilOnTheTickAsync(server, () => pb.Lovers.Experience > 0 && pa.Lovers.Attack > 0, "each serves the other", ct);

        await server.OnTheTickAsync(() =>
        {
            var (experience, attack) = (pa.Lovers.Experience, pa.Lovers.Attack);
            pb.Groups.Add(PermGroup.OperatorGroup);
            pb.ToggleWatching().Should().NotBeNull();

            // at once, not at the next second: each keeps what his own item gives
            (pa.Lovers.Experience, pa.Lovers.Attack).Should().Be((experience, 0));
            (pb.Lovers.Experience, pb.Lovers.Attack).Should().Be((0, attack));

            pb.ToggleWatching().Should().NotBeNull();
            (pa.Lovers.Experience, pa.Lovers.Attack).Should().Be((experience, attack));
            (pb.Lovers.Experience, pb.Lovers.Attack).Should().Be((experience, attack));
        });
    }
}
