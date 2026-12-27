using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quiz;

// The normal end, and the prize: staff names an item and a count, sees the total, confirms; everybody still in gets the same, once for each event
public sealed partial class QuizService
{
    private const int EndSeconds = 5;

    /// <summary>A prize that was shown to the staff and waits for the confirmation</summary>
    internal sealed record Prize(uint Vnum, byte Count, IReadOnlyList<Guid> Winners);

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

        Show(staff, Current!, new Prize(vnum, (byte)count, Winners(Current!).Keys.ToList()));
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
        var given = await Task.WhenAll(winners.Select(w => PayAsync(run.Id, w.Key, w.Value, prize)));
        var done = given.Count(x => x);
        logger.LogInformation("Quiz {Event}: the prize reached {Done} of {Winners} players", run.Id, done, winners.Count);
        staff.SendText(Texts.Quiz.Given, done, winners.Count - done);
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
            if (world.GetPlayerByPid(id) is PlayerEntity player && player.Map == run.Hall && Flags.Get(PaidFlag(run.Id, account)) == 0)
                winners[account] = player;
        }

        return winners;
    }

    // ponytail: one flag row for each winner of each event, never cleared; a table of its own if events ever make it large
    internal static string PaidFlag(Guid run, Guid account) => $"quizprize-{run.ToString("N")[..16]}-{account:N}";

    /// <summary>The item and the mark that this account had its prize, in one write unit: both or neither</summary>
    private async Task<bool> PayAsync(Guid run, Guid account, PlayerEntity player, Prize prize)
    {
        try
        {
            var items = services.GetRequiredService<IItemManager>();
            var flag = PaidFlag(run, account);
            if (items.GetItem(prize.Vnum) is not { } proto || Flags.Get(flag) != 0) return false;
            var item = items.CreateItem(proto, prize.Count);
            item.PlayerId = player.Player.Id;
            using var move = MoveScope.Begin(MoveReason.QuizPrize);
            var granted = await player.GrantAsync(new PlayerEntity.Grant([item], InUnit: () => Flags.Set(flag, 1), Undo: () => Flags.Set(flag, 0)));
            if (!granted.Done)
            {
                player.SendText(Texts.Quiz.PrizeNoRoom);
                return false;
            }

            player.SendText(Texts.Quiz.PrizeWon);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Quiz {Event}: the prize of player {PlayerId} was not written", run, player.Player.Id);
            return false;
        }
    }
}
