using Pallasite.API.Game.Types.Items;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>One item position of <see cref="DragonSoulRefineRequest"/>: window (1), cell (2)</summary>
public class DragonSoulSlot
{
    [Field(0)] public WindowType Window { get; set; }
    [Field(1)] public ushort Position { get; set; }
}
