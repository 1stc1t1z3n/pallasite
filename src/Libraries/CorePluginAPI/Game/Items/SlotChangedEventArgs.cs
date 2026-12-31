using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;

namespace Pallasite.API;

public record struct SlotChangedEventArgs(ItemInstance? ItemInstance, EquipmentSlot Slot);
