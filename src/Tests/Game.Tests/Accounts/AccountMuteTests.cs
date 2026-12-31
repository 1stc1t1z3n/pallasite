using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

public sealed class AccountMuteTests
{
    private static readonly Guid Account = Guid.NewGuid();

    /// <summary>
    /// The first line reads the mute (none), the mute is written and announced while that read is still running, then the read ends: the account
    /// must not count as loaded, or the change would wait for the next check of the sessions.
    /// </summary>
    [Fact]
    public async Task AChangeAnnouncedDuringARead_IsNotLost_AndIsReadAtTheNextLine()
    {
        var sanctions = Substitute.For<ISanctionService>();
        var firstRead = new TaskCompletionSource<SanctionData?>();
        var mute = new SanctionData(Guid.NewGuid(), Account, SanctionKind.MUTE, "test", "GM", DateTime.UtcNow, null, null, null, null);
        sanctions.GetMuteAsync(Account, Arg.Any<CancellationToken>()).Returns(firstRead.Task, Task.FromResult<SanctionData?>(mute));
        var account = new AccountMute();
        var now = DateTimeOffset.UtcNow;

        var first = account.LoadAsync(sanctions, Account, now, NullLogger.Instance, TestContext.Current.CancellationToken);
        account.Invalidate(); // "account:mute-changed" arrives while the first read is out
        firstRead.SetResult(null); // the read that began before the change ends with "none"
        await first;

        account.Loaded.Should().BeFalse("the read is older than the announcement");
        await account.LoadAsync(sanctions, Account, now, NullLogger.Instance, TestContext.Current.CancellationToken);
        account.IsMuted(now.UtcDateTime, out _).Should().BeTrue();
        account.Loaded.Should().BeTrue();
    }

    /// <summary>Read A starts, the mute changes, read B starts, B ends first with the mute, A ends later with "none": the older answer does not overwrite</summary>
    [Fact]
    public async Task AnOlderReadThatEndsLast_DoesNotOverwriteANewerOne()
    {
        var sanctions = Substitute.For<ISanctionService>();
        var readA = new TaskCompletionSource<SanctionData?>();
        var readB = new TaskCompletionSource<SanctionData?>();
        var mute = new SanctionData(Guid.NewGuid(), Account, SanctionKind.MUTE, "test", "GM", DateTime.UtcNow, null, null, null, null);
        sanctions.GetMuteAsync(Account, Arg.Any<CancellationToken>()).Returns(readA.Task, readB.Task);
        var account = new AccountMute();
        var now = DateTimeOffset.UtcNow;

        var a = account.LoadAsync(sanctions, Account, now, NullLogger.Instance, TestContext.Current.CancellationToken);
        account.Invalidate();
        var b = account.LoadAsync(sanctions, Account, now, NullLogger.Instance, TestContext.Current.CancellationToken);
        readB.SetResult(mute);
        await b;
        readA.SetResult(null);
        await a;

        account.Loaded.Should().BeTrue();
        account.IsMuted(now.UtcDateTime, out _).Should().BeTrue("the newer read said muted");
    }

    [Fact]
    public async Task ALoadedMute_IsNotReadAgain_UntilInvalidated()
    {
        var sanctions = Substitute.For<ISanctionService>();
        sanctions.GetMuteAsync(Account, Arg.Any<CancellationToken>()).Returns(Task.FromResult<SanctionData?>(null));
        var account = new AccountMute();
        var now = DateTimeOffset.UtcNow;

        await account.LoadAsync(sanctions, Account, now, NullLogger.Instance, TestContext.Current.CancellationToken);
        await account.LoadAsync(sanctions, Account, now, NullLogger.Instance, TestContext.Current.CancellationToken);

        await sanctions.Received(1).GetMuteAsync(Account, Arg.Any<CancellationToken>());
    }
}
