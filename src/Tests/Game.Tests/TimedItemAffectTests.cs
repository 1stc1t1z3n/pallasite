using AwesomeAssertions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

public class TimedItemAffectTests
{
    [Fact]
    public void NoFoodOrDrinkWithARule_FallsOnTheNumberOfATimedItem()
    {
        // foods, drinks and grilled fish keep their affect under 300 plus the apply
        var food = Enum.GetValues<EApplyType>()
            .Where(a => ItemEffects.DrinkIsBuilt(a) || ItemEffects.GrilledBuff(27880)!.Value.Apply == a || ItemEffects.GrilledBuff(27881)!.Value.Apply == a)
            .Select(a => ItemEffects.AbilityUpAffectBase + (uint)a);

        food.Should().NotIntersectWith([TimedItems.Unseen, TimedItems.Goodies, TimedItems.WarmWine, TimedItems.Firecracker]);
    }
}
