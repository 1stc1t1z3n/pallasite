using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.Auth.Persistence;
using Pallasite.Game;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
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
            line.Empire.Should().Be(sees == bot ? speaker.Empire : other.Empire, "each reads it as of his own kingdom, so no client rewrites it");
        }

        // a number that is no face is words like any other, with the name
        await SayAsync("(face:0)");
        var words = await bot.WaitForAsync<ChatOutcoming>(c => c.Vid == speaker.Vid && c.Message.StartsWith("Cara : ", StringComparison.Ordinal), Timeout, ct);
        words.Message.TrimEnd('\0').Should().Be("Cara : (face:0)");
    }

    [Fact]
    public async Task AHiddenOrSilencedSpeaker_ShowsNoFaceToOthersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("mudo", "Mudo", ct);
        await using var _1 = bot;
        var (watcher, _) = await server.EnterGameAsync("mudove", "MudoVe", ct);
        await using var _2 = watcher;
        var (speaker, other) = ((PlayerEntity)server.Player("Mudo"), server.Player("MudoVe"));
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => speaker.NearbyEntities.Contains(other)), "the two see each other", ct);
        Task SayAsync(string line) => bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = line }, ct);
        static int Faces(HeadlessClient client) =>
            client.PacketLog.Count(e => !e.Sent && e.Packet is ChatOutcoming c && c.Message.StartsWith("(face:", StringComparison.Ordinal));
        // a silenced speaker cannot sync by a line of his own: the refusal he is told stands for it
        int Refusals() => bot.PacketLog.Count(e => !e.Sent && e.Packet is ChatOutcoming c && c.MessageType == ChatMessageType.INFO);
        Task RefusedAsync(int more) => TestServer.WaitUntilAsync(() => Task.FromResult(Refusals() > more), "he is told no", ct);
        async Task OnlyHeSawAsync(int his, string why)
        {
            await watcher.SyncAsync(ct);
            (Faces(bot), Faces(watcher)).Should().Be((his, 0), why);
        }

        await server.OnTheTickAsync(() =>
            speaker.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true));
        await SayAsync("(face:1)");
        await bot.SyncAsync(ct);
        await OnlyHeSawAsync(1, "hidden: only he sees it");

        await server.OnTheTickAsync(() =>
        {
            speaker.RemoveAffects((uint)ESkill.STEALTH);
            speaker.AddAffect(PlayerEntity.ChatBlockAffect, EApplyType.NONE, 0, 0, 60, 0, evenIfZero: true);
        });
        var refused = Refusals();
        await SayAsync("(face:2)");
        await RefusedAsync(refused);
        await OnlyHeSawAsync(1, "a chat block refuses it as any line");

        await server.OnTheTickAsync(() => speaker.RemoveAffects(PlayerEntity.ChatBlockAffect));
        using var scope = server.Services.CreateScope();
        var accountId = (await scope.ServiceProvider.GetRequiredService<IAccountManager>().FindByNameAsync("mudo"))!.Id;
        await scope.ServiceProvider.GetRequiredService<ISanctionService>().ApplyAsync(accountId, SanctionKind.MUTE, "teste", "GM", token: ct);
        refused = Refusals();
        // the mute reaches the entity by a message: words are said until one is refused
        await TestServer.WaitUntilAsync(async () =>
        {
            await SayAsync("ola");
            await Task.Delay(100, ct);
            return Refusals() > refused;
        }, "the mute holds", ct);

        refused = Refusals();
        await SayAsync("(face:3)");
        await RefusedAsync(refused);
        await OnlyHeSawAsync(1, "a mute refuses it as any line");
    }
}
