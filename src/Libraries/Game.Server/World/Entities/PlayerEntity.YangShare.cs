using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

// Yang picked up by a member of a party (docs/design/party-yang.md): equal parts for the members near him, all in one write
public partial class PlayerEntity
{
    /// <summary>
    /// What each gets of <paramref name="amount"/>, this player first: equal parts for him and the members who share a kill's experience with him
    /// (<see cref="NearPartyMembers"/>, near him). What is left of the division, and the part of a member who cannot take it now, are his. The sum is the amount
    /// </summary>
    private List<(PlayerEntity Player, uint Yang)> SharesOfYang(uint amount)
    {
        var near = NearBuffer;
        var count = NearPartyMembers(this, near);
        var each = amount / (uint)count;
        var shares = new List<(PlayerEntity, uint)>(count) { (this, amount) };
        for (var i = 0; i < count; i++)
        {
            var mate = near[i]!;
            near[i] = null; // the buffer keeps no player
            if (i > 0 && each > 0 && mate.CanTakeYang(each) && ReferenceEquals(mate._writeBehind, _writeBehind)) shares.Add((mate, each));
        }

        shares[0] = (this, amount - each * (uint)(shares.Count - 1));
        return shares;
    }

    private bool CanTakeYang(uint yang) => CanReceiveReward && !YangBusy && !_yangUnknown && !InMatch && !Invisible &&
                                           !YangLimit.RefusesAdding((long)GetPoint(EPoint.GOLD) + YangComing, yang);

    /// <summary>
    /// The shares in memory and the row of each in one unit, written before this ends: all of them or none. When it throws a refusal, the caller takes them back
    /// (<see cref="TakeBackYang"/>). No await before the unit is queued, so no other change of a purse comes between
    /// </summary>
    private async Task CommitYangAsync(List<(PlayerEntity Player, uint Yang)> shares)
    {
        foreach (var (player, yang) in shares) player.Player.Gold += yang;
        if (_deadLettered || _handedOver || _yangUnknown) throw new DeadLetterException("Nothing of this session is written any more");
        if (_writeBehind is null) return;
        using var unit = BeginCommitUnit();
        foreach (var (player, _) in shares)
        {
            player.SyncRow();
            await _writeBehind.SavePlayerCommittedAsync(player.Player, player._session); // joins the unit
        }

        await unit.CommitAsync();
    }

    /// <summary>By difference: a purse may have changed while the write was awaited</summary>
    private static void TakeBackYang(List<(PlayerEntity Player, uint Yang)> shares)
    {
        foreach (var (player, yang) in shares) player.SetPoint(EPoint.GOLD, player.GetPoint(EPoint.GOLD) - Math.Min(yang, player.GetPoint(EPoint.GOLD)));
    }

    /// <summary>Each reads what he got: the client writes the amount from this packet</summary>
    private static void TellYang(List<(PlayerEntity Player, uint Yang)> shares)
    {
        foreach (var (player, yang) in shares)
        {
            if (!player.LeftTheGame) player.SendPointChange(EPoint.GOLD, yang);
        }
    }
}
