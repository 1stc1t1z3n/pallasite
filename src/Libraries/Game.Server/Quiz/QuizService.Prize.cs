using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Commands;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quiz;

// The normal end, and the prize: staff names an item and a count, sees the total, confirms; everybody still in gets the same, once for each event
public sealed partial class QuizService
{
    private const int EndSeconds = 5;

    /// <summary>A prize that was shown and waits for the confirmation of the one it was shown to (<paramref name="Staff"/>, a character)</summary>
    internal sealed record Prize(uint Staff, uint Vnum, byte Count, IReadOnlyList<Guid> Winners);

    /// <summary>Ends it the normal way: everybody goes home after a few seconds</summary>
    internal Text? End()
    {
        if (Current is not { } run) return Texts.Quiz.NotOpen;
        if (run.EndingAt is not null) return Texts.Quiz.Ending;
        run.EndingAt = time.GetTimestamp();
        (run.EntryOpen, run.Asking, run.Pending) = (false, null, null);
        Announce(Texts.Quiz.EndsSoon);
        return null;
    }

    /// <summary>Checks the prize and shows the staff what it would give; nothing is given before <see cref="ConfirmAsync"/></summary>
    internal void Offer(IPlayerEntity staff, uint vnum, int count)
    {
        if (WhyNoPrize() is { } why)
        {
            staff.SendText(why);
            return;
        }

        if (services.GetRequiredService<IItemManager>().GetItem(vnum) is not { } proto)
        {
            staff.SendText(Texts.Quiz.NoSuchItem);
            return;
        }

        var most = Inventory.MostInOnePlace(proto.Flags);
        if (Options.MaxPrizeCount > 0) most = Math.Min(most, Options.MaxPrizeCount);
        if (count < 1 || count > most)
        {
            staff.SendText(Texts.Quiz.BadCount, most);
            return;
        }

        var run = Current!;
        if (run.Pending is { } old && old.Staff != staff.Player.Id &&
            services.GetRequiredService<IWorld>().GetPlayerByPid(old.Staff) is { } first)
        {
            first.SendText(Texts.Quiz.OfferReplaced);
        }

        Show(staff, run, new Prize(staff.Player.Id, vnum, (byte)count, Winners(run).Keys.ToList()));
    }

    /// <summary>Gives the prize that was shown. When who would get it has changed, it is shown again instead</summary>
    internal async Task ConfirmAsync(IPlayerEntity staff)
    {
        if (WhyNoPrize() is { } why)
        {
            staff.SendText(why);
            return;
        }

        var run = Current!;
        if (run.Pending is not { } prize)
        {
            staff.SendText(Texts.Quiz.NothingToConfirm);
            return;
        }

        if (prize.Staff != staff.Player.Id)
        {
            staff.SendText(Texts.Quiz.NotYourOffer);
            return;
        }

        var winners = Winners(run);
        if (!winners.Keys.ToHashSet().SetEquals(prize.Winners))
        {
            Show(staff, run, prize with { Winners = winners.Keys.ToList() });
            return;
        }

        run.Pending = null; // a second confirmation finds nothing
        logger.LogInformation("Quiz {Event}: {Staff} gives {Count} x item {Vnum} to each of {Winners} players", run.Id, staff.Name, prize.Count,
            prize.Vnum, winners.Count);
        // each grant takes its place in the bag and marks the account at once, on this tick; only the writes are waited for
        var given = await Task.WhenAll(winners.Select(w => PayAsync(run, w.Key, w.Value, prize)));
        var missed = winners.Keys.Where((_, i) => !given[i]).ToList();
        var done = winners.Count - missed.Count;
        GmCommandChange.Note($"prize item {prize.Vnum} x{prize.Count} reached {done} of {winners.Count}");
        logger.LogInformation("Quiz {Event}: the prize reached {Done} of {Winners} players", run.Id, done, winners.Count);
        staff.SendText(Texts.Quiz.Given, done, missed.Count);
        // the same prize waits for who did not get it, unless the run moved on while it was being written
        if (missed.Count > 0 && Current == run && run is { Pending: null, Asking: null, EndingAt: null })
        {
            run.Pending = prize with { Winners = missed };
            staff.SendText(Texts.Quiz.ConfirmAgain);
        }
    }

    private Text? WhyNoPrize()
    {
        if (Current is not { } run) return Texts.Quiz.NotOpen;
        if (run.EndingAt is not null) return Texts.Quiz.Ending;
        if (run.Asking is not null) return Texts.Quiz.QuestionRunning;
        return run.Judged ? null : Texts.Quiz.NoJudged;
    }

    private void Show(IPlayerEntity staff, Run run, Prize prize)
    {
        if (prize.Winners.Count == 0)
        {
            run.Pending = null;
            staff.SendText(Texts.Quiz.NoWinners);
            return;
        }

        run.Pending = prize;
        var name = services.GetRequiredService<IItemManager>().GetItem(prize.Vnum)!.TranslatedName;
        staff.SendText(Texts.Quiz.Offer, $"{name} x{prize.Count}", prize.Winners.Count, prize.Count * prize.Winners.Count);
    }

    /// <summary>Who is still in, in the hall now, and has not had the prize of this event</summary>
    private Dictionary<Guid, PlayerEntity> Winners(Run run)
    {
        var world = services.GetRequiredService<IWorld>();
        var winners = new Dictionary<Guid, PlayerEntity>();
        foreach (var (account, id) in run.Players)
        {
            // staff never win, also who became staff after he came in
            if (world.GetPlayerByPid(id) is PlayerEntity player && player.Map == run.Hall && player.Groups.Count == 0 && !run.Paid.Contains(account))
                winners[account] = player;
        }

        return winners;
    }

    /// <summary>
    /// The item, and the account marked as paid in the same step: the mark is taken back only when the write is known not to be done, so one whose
    /// outcome is not known counts as paid
    /// </summary>
    private async Task<bool> PayAsync(Run run, Guid account, PlayerEntity player, Prize prize)
    {
        try
        {
            var items = services.GetRequiredService<IItemManager>();
            if (items.GetItem(prize.Vnum) is not { } proto || run.Paid.Contains(account)) return false;
            var item = items.CreateItem(proto, prize.Count);
            services.GetRequiredService<CreationBonuses>().Draw(proto, item); // a prize is an item found
            item.PlayerId = player.Player.Id;
            using var move = MoveScope.Begin(MoveReason.QuizPrize);
            var granted = await player.GrantAsync(new PlayerEntity.Grant([item], InUnit: () => run.Paid.Add(account), Undo: () => run.Paid.Remove(account)));
            if (!granted.Done)
            {
                player.SendText(granted.Outcome == PlayerEntity.GrantOutcome.NoSpace ? Texts.Quiz.PrizeNoRoom : Texts.Quiz.PrizeNotNow);
                return false;
            }

            player.SendText(Texts.Quiz.PrizeWon);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Quiz {Event}: the prize of player {PlayerId} was not written", run.Id, player.Player.Id);
            player.SendText(Texts.Quiz.PrizeNotNow);
            return false;
        }
    }
}
