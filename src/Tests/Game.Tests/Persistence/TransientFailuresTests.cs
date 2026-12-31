using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Pallasite.Game.Persistence;

namespace Game.Tests;

public class TransientFailuresTests
{
    [Theory]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(19, false)] // a constraint is not transient
    public void ABusyOrLockedDatabase_IsTransient_AndAConstraintIsNot(int code, bool transient) =>
        TransientFailures.IsTransient(new InvalidOperationException("x", new SqliteException("x", code))).Should().Be(transient);

    [Fact]
    public async Task RetryAsync_TriesAgainAfterATransientFailure_ButNotAfterAnotherAsync()
    {
        var calls = 0;
        (await TransientFailures.RetryAsync(() => ++calls < 3 ? throw new SqliteException("busy", 5) : Task.FromResult(calls), TestContext.Current.CancellationToken)).Should().Be(3);

        calls = 0;
        var other = async () => await TransientFailures.RetryAsync(() => { calls++; throw new InvalidOperationException(); }, TestContext.Current.CancellationToken);
        await other.Should().ThrowAsync<InvalidOperationException>();
        calls.Should().Be(1);

        calls = 0;
        var always = async () => await TransientFailures.RetryAsync(() => { calls++; throw new SqliteException("busy", 5); }, TestContext.Current.CancellationToken);
        await always.Should().ThrowAsync<SqliteException>();
        calls.Should().Be(4, "the first try and three more");
    }
}
