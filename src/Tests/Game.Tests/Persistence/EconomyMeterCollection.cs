using Xunit;

namespace Game.Tests;

/// <summary>
/// The economy counters are of the whole process, so a test that reads them before and after a flow (a purchase, a quest, a kill) must
/// not run beside another test that makes the same flow. The classes that compare them are in this collection, which runs alone
/// once the parallel ones have ended; nothing in the server changes for it.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EconomyMeterCollection
{
    public const string Name = "EconomyMeter";
}
