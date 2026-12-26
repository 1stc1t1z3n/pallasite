using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>What the items of the two special places do (docs/design/special-slots.md): worn through the client's own packet, the effect of their kind counts</summary>
public sealed class SpecialEffectsTests
{
    /// <summary>A ring of 50 % and a medal of 20 %, two kinds, both worn: the experience of a kill is x1.5 and then x1.2 on that (x1.8), not x1.7</summary>
    [Fact]
    public async Task AWornExperienceRing_AndMedal_AreEachOnTheResultOfTheLastAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            GameSettings = o => o.Special.Kinds =
            [
                new SpecialKind { Name = "ring", Items = [TestServer.ExperienceRing], Effect = "Experience", Percent = 50 },
                new SpecialKind { Name = "medal", Items = [TestServer.ExperienceMedal], Effect = "Experience", Percent = 20 },
            ],
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("anelista", "Anelista", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Anelista");
        int plain = 0;
        await server.OnTheTickAsync(() => plain = player.ScaleExperience(1000));

        foreach (var item in new[] { TestServer.ExperienceRing, TestServer.ExperienceMedal })
        {
            await server.GiveItemAsync(player, item);
            var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == item, HeadlessClient.DefaultTimeout, ct);
            await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
            await bot.WaitForAsync<SetItem>(i => i.ItemId == item && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
            if (item == TestServer.ExperienceRing) await server.OnTheTickAsync(() => player.ScaleExperience(1000).Should().Be(plain * 3 / 2, "the ring: 50 % more"));
        }

        await server.OnTheTickAsync(() => player.ScaleExperience(1000).Should().Be(plain * 18 / 10, "then the medal on that: x1.5 x1.2"));
    }
}
