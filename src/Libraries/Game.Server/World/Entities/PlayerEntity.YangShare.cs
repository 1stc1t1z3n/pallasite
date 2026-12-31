using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

// Yang picked up by a member of a party (docs/design/social/party-yang.md): equal parts for the members near him, each a pick-up of its own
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
    /// Writes his own share, a unit of his row alone: null when it is written, else why not. His yang is held from before it changes
    /// (<see cref="BeginYang"/>: no snapshot is written, no other action moves it, a logout waits) until <see cref="SettleShare"/>, which the caller always
    /// calls next. The write is queued before the first wait. Never throws
    /// </summary>
    private async Task<Exception?> WriteShareAsync(uint yang)
    {
        BeginYang();
        Player.Gold += yang;
        try
        {
            if (_deadLettered || _handedOver || _yangUnknown) throw new DeadLetterException("Nothing of this session is written any more");
            SyncRow();
            if (_writeBehind is not null) await _writeBehind.SavePlayerCommittedAsync(Player, _session);
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    /// <summary>
    /// On the tick, when the answer is there: written, he reads what he got; refused, it leaves his purse and this is true (it goes back to the ground);
    /// not known, his session ends and nothing of it is written again, and the share is not put down (the database may have it). Never throws: what fails here
    /// is logged, and the shares of the others go on
    /// </summary>
    internal bool SettleShare(uint yang, Exception? failure)
    {
        var refused = false;
        try
        {
            try
            {
                if (failure is null)
                {
                    if (!LeftTheGame) this.SendPointChange(EPoint.GOLD, yang); // the client writes the amount from this packet
                }
                else
                {
                    refused = KnownNotWritten(failure, committing: true, "share of yang");
                    if (refused) SetPoint(EPoint.GOLD, GetPoint(EPoint.GOLD) - Math.Min(yang, GetPoint(EPoint.GOLD))); // by difference: it may have changed meanwhile
                }
            }
            finally
            {
                EndYang(unknown: failure is not null && !refused);
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Settling a share of {Yang} yang of {Name} failed (written: {Written}, refused: {Refused})", yang, Name, failure is null, refused);
        }

        return refused;
    }

    /// <summary>
    /// A claimed pile, split: each share is a pick-up of its own, so what happens to one member's write is his alone. A refused share lies where the pile
    /// lay, for whom the pile was; when all are refused the pile itself stays. What is written, not known and on the ground is always the pile.
    /// His own failure is thrown, as for an item
    /// </summary>
    private async Task PickUpYangAsync(IGroundItem pile, List<(PlayerEntity Player, uint Yang)> shares)
    {
        using var move = MoveScope.Begin(MoveReason.YangPickedUp);
        var map = Map!; // he may be gone from it when the answers come
        var answers = await Task.WhenAll(shares.Select(async share =>
        {
            var failure = await share.Player.WriteShareAsync(share.Yang);
            return (Failure: failure, Refused: share.Player.SettleShare(share.Yang, failure));
        }).ToList()); // the list: all are queued before the first wait

        if (answers.All(x => x.Refused) && pile is not GroundItem { Gone: true })
        {
            pile.ReleaseClaim();
        }
        else
        {
            for (var i = 0; i < answers.Length; i++)
            {
                if (!answers[i].Refused) continue;
                try
                {
                    map.AddGroundItem(pile.Item, pile.PositionX, pile.PositionY, shares[i].Yang, pile.OwnerName);
                }
                catch (Exception e)
                {
                    _logger.LogError(e, "A refused share of {Yang} yang of {Name} could not be put down", shares[i].Yang, shares[i].Player.Name); // the others still are
                }
            }

            map.DespawnEntity(pile); // nothing happens to one that is gone already
        }

        if (answers[0].Failure is { } own) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(own);
    }
}
