using System.Collections.Immutable;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;

namespace Pallasite.API;

public interface IQuickSlotBar
{
    IPlayerEntity Player { get; }
    ImmutableArray<QuickSlotData?> Slots { get; }
    Task LoadAsync();
    Task PersistAsync();
    void Send();
    void Add(byte position, QuickSlotData slot);
    void Swap(byte position1, byte position2);
    void Remove(byte position);
}