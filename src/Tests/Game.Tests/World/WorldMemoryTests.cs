using System.Runtime.CompilerServices;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>A world that was disposed is collected: every one that stayed cost the run of these tests about 9 MB, until the runner had none left</summary>
[Collection(EconomyMeterCollection.Name)] // alone: it forces collections, and a world made beside it would take the place of "the latest"
public class WorldMemoryTests
{
    [Fact]
    public void ADisposedWorld_IsNotHeldByTheProcess()
    {
        // what a static may hold is bounded: the first of the process (a proxy of NSubstitute) and the latest (what the gauges read)
        Make();
        var victim = Make();
        Make();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(victim.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Make()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        world.Tick();
        return new WeakReference(world);
    }
}
