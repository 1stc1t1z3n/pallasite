using Pallasite.API.Core.Models;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

/// <summary>The keys of a dungeon in the bag (docs/design/dungeon-pieces.md, P2): cells in memory, never rows. All on the tick</summary>
public partial class PlayerEntity
{
    /// <summary>The keys in the bag and the copy each is of, by reference: a mark on the item alone could be lost by a copy of it. Null until the first</summary>
    internal Dictionary<ItemInstance, DungeonRun>? Keys { get; private set; }

    /// <summary>A key by the set, or by its mark: nothing but the roads of the dungeon moves, uses or gives it</summary>
    internal bool IsKey(ItemInstance item) => item.IsKey || Keys?.ContainsKey(item) == true;

    internal DungeonRun? KeyRunOf(ItemInstance item) => Keys?.GetValueOrDefault(item);

    internal int KeysOf(uint itemId)
    {
        if (Keys is null) return 0;
        var count = 0;
        foreach (var key in Keys.Keys)
        {
            if (key.ItemId == itemId) count++;
        }

        return count;
    }

    /// <summary>Puts a key in the first free cell. False: none is free</summary>
    internal bool TakeKey(ItemInstance key, DungeonRun run)
    {
        if (!Bag.TryPlaceFirstFree(key)) return false;
        Keys ??= new Dictionary<ItemInstance, DungeonRun>(ReferenceEqualityComparer.Instance);
        if (Keys.Count == 0) ((World)_world).KeyHolders.Add(this);
        Keys[key] = run;
        this.SendItem(key);
        return true;
    }

    internal void TellPickedUp(ItemInstance key) =>
        this.SendText(Texts.Items.PickedUp, 1, _itemManager.GetItem(key.ItemId)?.TranslatedName ?? Texts.Items.UnknownItem.Format(this.Language));

    internal void RemoveKey(ItemInstance key)
    {
        if (Keys?.Remove(key) != true) return;
        RemoveItem(key);
        ClearShortcutsOf((ushort)key.Position); // a shortcut to it would point at whatever comes into the cell next
        this.SendRemoveItem(key.Window, (ushort)key.Position);
        if (Keys.Count == 0) ((World)_world).KeyHolders.Remove(this);
    }

    /// <summary>The keys of <paramref name="run"/> end</summary>
    internal void EndKeys(DungeonRun run)
    {
        foreach (var (key, of) in Keys!) // Remove does not end the walk of a Dictionary
        {
            if (of == run) RemoveKey(key);
        }
    }

    /// <summary>The keys whose holder is out, or whose copy is over, end: the sweep of the world</summary>
    internal void SweepKeys()
    {
        foreach (var (key, run) in Keys!)
        {
            if (!run.Holds(this)) RemoveKey(key);
        }
    }

    /// <summary>He begins a way out: the keys fall where he stands, before anything is saved. In a copy that is closing they only end</summary>
    internal void LetKeysFall()
    {
        if (Keys is not { Count: > 0 }) return;
        foreach (var (key, run) in Keys)
        {
            RemoveKey(key);
            if (!run.Copy.Closing && SpawnedOn == run.Copy) run.Lay(key, PositionX, PositionY);
        }
    }
}
