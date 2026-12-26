using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;

namespace Pallasite.Game.Extensions;

/// <summary>What a character is given when it is created, written in the same transaction as the character itself (Game:NewCharacter)</summary>
public class NewCharacterOptions
{
    public const int MaxItems = 20;
    public const uint MaxGold = 2_000_000_000;

    /// <summary>False (the default): a new character starts with nothing. The shipped settings of the game server turn it on with the classic kit</summary>
    public bool Enabled { get; set; }

    /// <summary>Yang the character starts with. Yang can be traded: what is given here is what an alternative account can hand to a main one</summary>
    public uint Gold { get; set; }

    /// <summary>Points to spend on the stats and on the skills at level 1</summary>
    public byte StatusPoints { get; set; }

    public byte SkillPoints { get; set; }

    /// <summary>
    /// The items of a class (Warrior, Assassin, Sura, Shaman). A class that is not here, or has an empty list, gets nothing.
    /// An item with a <c>Slot</c> starts worn, the others start in the bag
    /// </summary>
    public Dictionary<string, List<StartItem>> Items { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<StartItem> ItemsOf(EPlayerClassGendered @class)
    {
        var name = ClassName(@class);
        return Items.TryGetValue(name, out var configured) ? configured : [];
    }

    public static string ClassName(EPlayerClassGendered @class) => @class switch
    {
        EPlayerClassGendered.WARRIOR_MALE or EPlayerClassGendered.WARRIOR_FEMALE => "Warrior",
        EPlayerClassGendered.NINJA_MALE or EPlayerClassGendered.NINJA_FEMALE => "Assassin",
        EPlayerClassGendered.SURA_MALE or EPlayerClassGendered.SURA_FEMALE => "Sura",
        _ => "Shaman",
    };

    public bool IsValid => Gold <= MaxGold &&
                           Items.All(c => c.Key is not null && Enum.GetNames<ClassNames>().Contains(c.Key, StringComparer.OrdinalIgnoreCase) && c.Value is not null &&
                                          c.Value.Count <= MaxItems && c.Value.All(i => i.IsValid) &&
                                          c.Value.Where(i => i.Slot is not null).Select(i => i.Slot).Distinct().Count() == c.Value.Count(i => i.Slot is not null));

    public const string Error = "Game:NewCharacter: Gold is 0 to 2000000000, Items is by Warrior, Assassin, Sura or Shaman with at most 20 items each; an item needs a Vnum above 0, a Count from 1 to 200 (1 when worn) and, when it has a Slot, a slot that no other item of the class takes";

    private enum ClassNames
    {
        Warrior,
        Assassin,
        Sura,
        Shaman,
    }
}

/// <summary>One item a new character starts with: in the bag, or worn when it has a <see cref="Slot"/></summary>
public class StartItem
{
    public StartItem()
    {
    }

    public StartItem(uint vnum, byte count, EquipmentSlot? slot = null)
    {
        Vnum = vnum;
        Count = count;
        Slot = slot;
    }

    public uint Vnum { get; set; }

    public byte Count { get; set; } = 1;

    public EquipmentSlot? Slot { get; set; }

    /// <summary>Bound to the character: it cannot be traded, dropped, sold, stored or put in a shop (the starting potions)</summary>
    public bool Bound { get; set; }

    public bool IsValid => Vnum > 0 && Count >= 1 && Count <= 200 && (Slot is null || (Count == 1 && Enum.IsDefined(Slot.Value)));
}
