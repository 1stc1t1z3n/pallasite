using System.Globalization;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pallasite.Tests;
using Testcontainers.MySql;

namespace Game.Tests;

/// <summary>Which test containers the next test process removes (<see cref="LoopbackContainers.IsOrphan"/>)</summary>
public class LoopbackContainersTests
{
    [Fact]
    public void IsOrphan_OnlyWhenTheProcessOfThisMachineIsGone()
    {
        var host = Environment.MachineName;
        var pid = Environment.ProcessId;

        Assert.False(LoopbackContainers.IsOrphan(LoopbackContainers.Owner)); // this process
        var started = long.Parse(LoopbackContainers.Owner.Split('/')[2], CultureInfo.InvariantCulture);
        // Linux computes the start time again on each read: a few ms off is still this process
        Assert.False(LoopbackContainers.IsOrphan($"{host}/{pid}/{started + TimeSpan.TicksPerMillisecond * 50}"));
        Assert.True(LoopbackContainers.IsOrphan($"{host}/{pid}/1")); // its pid, reused
        Assert.True(LoopbackContainers.IsOrphan($"{host}/{int.MaxValue}/1")); // no such process
        Assert.False(LoopbackContainers.IsOrphan($"other-{host}/{int.MaxValue}/1")); // another machine
        Assert.False(LoopbackContainers.IsOrphan("not an owner"));
    }

    /// <summary>
    /// A container that dies at once (here a MySQL with an option it does not know; out of kernel AIO it was
    /// "io_setup() failed with EAGAIN") says why: its log is in the exception, not lost with the container.
    /// </summary>
    [Fact]
    public async Task StartWithLogAsync_AContainerThatDies_ThrowsWithItsLogAsync()
    {
        MySqlContainer container;
        try
        {
            container = new MySqlBuilder("mysql:9.7.2").WithPassword("metin2").WithCommand("--no-such-option")
                .OnLoopbackOnly().Build();
        }
        catch (DockerUnavailableException e)
        {
            Assert.Skip($"Docker is not available: {e.Message}");
            throw;
        }

        var start = () => container.StartWithLogAsync(TestContext.Current.CancellationToken);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(start);
        Assert.Contains("no-such-option", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>The start fails before the container has written why (it is still ending): the log is read when it has ended</summary>
    [Fact]
    public async Task StartWithLogAsync_ReadsTheLog_WhenTheContainerHasEnded()
    {
        var container = Substitute.For<IContainer>();
        var ended = false;
        container.StartAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("cannot exec in a stopped container"));
        container.GetExitCodeAsync(Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await Task.Yield();
            ended = true;
            return 1L;
        });
        container.GetLogsAsync(ct: Arg.Any<CancellationToken>()).ReturnsForAnyArgs(_ => ended ? ("", "unknown option") : ("", ""));

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => container.StartWithLogAsync(TestContext.Current.CancellationToken));

        Assert.Contains("unknown option", thrown.Message, StringComparison.Ordinal);
        await container.Received(1).StartAsync(Arg.Any<CancellationToken>());
        await container.Received(1).DisposeAsync();
    }

    /// <summary>The registry answers 502 once: there is no container and no log, only another try</summary>
    [Fact]
    public async Task StartWithLogAsync_AnImageThatDidNotCome_IsAskedForAgain()
    {
        var container = Substitute.For<IContainer>();
        container.Id.Throws(new InvalidOperationException("not created"));
        container.StartAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException(new IOException("502 Bad Gateway")), Task.CompletedTask);

        await container.StartWithLogAsync(TestContext.Current.CancellationToken);

        await container.Received(2).StartAsync(Arg.Any<CancellationToken>());
        await container.DidNotReceive().DisposeAsync();
    }

    [Fact]
    public async Task StartWithLogAsync_AnImageThatNeverComes_ThrowsWithTheReason()
    {
        var container = Substitute.For<IContainer>();
        container.Id.Throws(new InvalidOperationException("not created"));
        container.StartAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("502 Bad Gateway"));

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => container.StartWithLogAsync(TestContext.Current.CancellationToken));

        Assert.Contains("502 Bad Gateway", thrown.Message, StringComparison.Ordinal);
        await container.Received(3).StartAsync(Arg.Any<CancellationToken>());
    }
}
