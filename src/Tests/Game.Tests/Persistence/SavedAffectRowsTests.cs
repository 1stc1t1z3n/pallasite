using System.Reflection;
using AwesomeAssertions;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

public sealed class SavedAffectRowsTests
{
    [Fact]
    public void NoTwoReservedNumbersAreEqual_AndTheCommandsRangeHoldsNoneOfTheOthers()
    {
        var all = typeof(SavedAffectRows).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (f.Name, Value: (uint)f.GetRawConstantValue()!)).ToArray();

        all.Select(x => x.Value).Should().OnlyHaveUniqueItems();
        all.Where(x => x.Value >= SavedAffectRows.Command && x.Value <= SavedAffectRows.Command + byte.MaxValue).Select(x => x.Name)
            .Should().Equal(nameof(SavedAffectRows.Command));
    }
}
