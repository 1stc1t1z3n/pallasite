using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.Core.Networking;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Xunit;

namespace E2E;

/// <summary>A second login of an account waits for the save of the older connection: it reads what that save wrote, and the older save never lands after the read</summary>
public sealed class SecondLoginSaveTests
{
    private const int X = TestServer.StartX + 1300, Y = TestServer.StartY - 900;

    [Fact]
    public async Task ASecondLogin_WaitsForTheHeldSaveOfTheFirst_AndReadsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var saving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new TestServer
        {
            ReplaceServices = services => CloseSaveTests.Decorate<IPlayerManager>(services, method =>
            {
                if (method != nameof(IPlayerManager.SetPlayerAsync)) return Task.CompletedTask;
                saving.TrySetResult();
#pragma warning disable VSTHRD003 // the test completes it below
                return release.Task;
#pragma warning restore VSTHRD003
            })
        };
        await server.InitializeAsync();
        var (first, character) = await server.EnterGameAsync("twice", "Twice", ct);
        await using var _ = first;
        await first.MoveToAsync(X, Y, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.Player("Twice").PositionX == X && server.Player("Twice").PositionY == Y), "moved", ct);
        var old = (Connection)server.Player("Twice").Connection;

        // the key is lost, as an expiry did: auth lets the second login in without a take-over, and the game closes the first connection
        var cache = server.Services.GetRequiredService<ICacheManager>().Shared;
        await cache.DelAsync($"account:token:{server.Player("Twice").Connection.AccountId}");
        var second = Pallasite.HeadlessClient.HeadlessClient.ConnectAsync(server.Auth, server.Game, "twice", TestServer.Password, cancellationToken: ct);
        await saving.Task.WaitAsync(TestServer.ConditionTimeout, ct);
        await Task.Delay(1500, ct);

        second.IsCompleted.Should().BeFalse("the second login does not read the character while the older save is held");
        release.SetResult();
        await using var other = await second;

        old.Closing.IsCompleted.Should().BeTrue("the older connection ended before the second read");
        using var scope = server.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<IPlayerManager>().GetPlayerAsync(character.Id);
        await server.OnTheTickAsync(() => (saved!.PositionX, saved.PositionY).Should().Be((X, Y), "what the older session saved is what the character has"));
        var read = other.Characters.CharacterList.First(c => c.Name == "Twice");
        (read.PositionX, read.PositionY).Should().Be((X, Y), "the second login read the older session's save");
    }
}
