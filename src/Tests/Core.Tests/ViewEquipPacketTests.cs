using AwesomeAssertions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Xunit;

namespace Core.Tests;

/// <summary>TPacketGCViewEquip (GC 99): header, vid (4), then 32 places of 38 bytes: item (4), count (1), 3 sockets (4 each), 7 bonuses (type 1, value 2)</summary>
public class ViewEquipPacketTests
{
    [Fact]
    public void AWornPlace_IsWrittenByteForByte_AndTheEmptyOnesAreZero()
    {
        var packet = new ViewEquip { Vid = 0x01020304 };
        var weapon = packet.Items[(int)EquipmentSlot.WEAPON];
        (weapon.ItemId, weapon.Count) = (0x0A0B0C0D, 1);
        (weapon.Sockets[0], weapon.Sockets[1], weapon.Sockets[2]) = (1, -1, 0x01020304);
        (weapon.Bonuses[0].BonusId, weapon.Bonuses[0].Value) = (71, -2);
        (weapon.Bonuses[6].BonusId, weapon.Bonuses[6].Value) = (9, 0x0102);

        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);

        var expected = new byte[1221];
        new byte[] { 0x63, 4, 3, 2, 1 }.CopyTo(expected, 0);
        new byte[]
        {
            0x0D, 0x0C, 0x0B, 0x0A, 1,
            1, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 4, 3, 2, 1,
            71, 0xFE, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 9, 2, 1,
        }.CopyTo(expected, 5 + 4 * 38);
        bytes.Should().Equal(expected);
    }
}
