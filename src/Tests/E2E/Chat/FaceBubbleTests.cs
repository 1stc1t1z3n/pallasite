using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A face over the head: a normal chat line that holds only its code, told to those in view as it is</summary>
public sealed class FaceBubbleTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task AFaceCode_ReachesThoseInView_AsItIs_EvenFromAnotherKingdomAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("cara", "Cara", ct);
        await using var _1 = bot;
        var (watcher, _) = await server.EnterGameAsync("carave", "CaraVe", ct);
        await using var _2 = watcher;
        var (speaker, other) = ((PlayerEntity)server.Player("Cara"), server.Player("CaraVe"));
        await server.OnTheTickAsync(() => speaker.Empire = other.Empire == EEmpire.SHINSOO ? EEmpire.CHUNJO : EEmpire.SHINSOO);
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => speaker.NearbyEntities.Contains(other)), "the two see each other", ct);
        Task SayAsync(string line) => bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = line }, ct);

        await SayAsync("(face:3)");

        foreach (var sees in new[] { bot, watcher })
        {
            var line = await sees.WaitForAsync<ChatOutcoming>(c => c.Vid == speaker.Vid, Timeout, ct);
            line.Message.TrimEnd('\0').Should().Be("(face:3)");
            line.MessageType.Should().Be(ChatMessageType.NORMAL);
        }

        // a number that is no face is words like any other, with the name
        await SayAsync("(face:0)");
        var words = await bot.WaitForAsync<ChatOutcoming>(c => c.Vid == speaker.Vid && c.Message.StartsWith("Cara : ", StringComparison.Ordinal), Timeout, ct);
        words.Message.TrimEnd('\0').Should().Be("Cara : (face:0)");
    }
}
