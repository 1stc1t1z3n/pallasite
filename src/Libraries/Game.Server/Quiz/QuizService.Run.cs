using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quiz;

// A run, led by staff: open, players come in, entry closes, stop. One state, read and changed only on the tick
public sealed partial class QuizService
{
    internal sealed class Run(Map hall)
    {
        /// <summary>The event, as the log names it</summary>
        public Guid Id { get; } = Guid.NewGuid();

        public Map Hall { get; } = hall;

        /// <summary>The players, by account (one character each): the list decides who is in, never where somebody stands</summary>
        public Dictionary<Guid, uint> Players { get; } = [];

        public bool EntryOpen { get; set; } = true;

        public Asked? Asking { get; set; }

        /// <summary>The questions already asked in this run, by their place in the file</summary>
        public HashSet<int> Used { get; } = [];

        /// <summary>A question was judged: from then on a prize may be given</summary>
        public bool Judged { get; set; }

        public Prize? Pending { get; set; }

        /// <summary>The accounts that had the prize of this run. A run is never taken up again, so it need not be kept longer than the run</summary>
        public HashSet<Guid> Paid { get; } = [];

        /// <summary>When the normal end began, on the server's monotonic clock</summary>
        public long? EndingAt { get; set; }
    }

    private Run? _run;

    /// <summary>He is in the hall of the quiz as one who plays</summary>
    internal bool Plays(PlayerEntity player) => player.InQuiz && _run is { } run && run.Players.GetValueOrDefault(player.Player.AccountId) == player.Player.Id;

    internal bool IsOn => Options.Enabled;

    /// <summary>The run that is on, or null: one whose hall the world closed is over</summary>
    internal Run? Current => _run is { Hall.Closing: false } run ? run : null;

    /// <summary>The state of the quiz, as the log of staff commands names it</summary>
    internal string State => Current is { } run
        ? $"{(run.EntryOpen ? "open" : "closed")}, {run.Players.Count} in" +
          (run.Asking is not null ? ", question asked" : "") +
          (run.Pending is { } prize ? $", item {prize.Vnum} x{prize.Count} waits for {prize.Winners.Count}" : "") +
          (run.EndingAt is not null ? ", ending" : "")
        : "no quiz";

    /// <summary>Opens a run; null when it did, otherwise why not</summary>
    internal Text? Open()
    {
        if (!Options.Enabled) return Texts.Quiz.Off;
        if (Current is not null) return Texts.Quiz.AlreadyOpen;
        if (services.GetRequiredService<IWorld>() is not World.World world || world.MakeCopy(Options.Map, quiz: true) is not { } hall) return Texts.Quiz.NoHall;
        hall.IdleLimit = TimeSpan.FromHours(6); // an empty hall waits for its players: staff ends a run
        _run = new Run(hall);
        Announce(Texts.Quiz.Opened);
        return null;
    }

    internal Text? CloseEntry()
    {
        if (Current is not { } run) return Texts.Quiz.NotOpen;
        if (run.EndingAt is not null) return Texts.Quiz.Ending;
        if (!run.EntryOpen) return Texts.Quiz.EntryClosedAlready;
        run.EntryOpen = false;
        Announce(Texts.Quiz.EntryClosed);
        return null;
    }

    /// <summary>Ends it at once: everybody goes back where he came from, no prize, and the list of players is emptied</summary>
    internal Text? Stop()
    {
        if (Current is not { } run) return Texts.Quiz.NotOpen;
        run.Players.Clear();
        run.Hall.Closing = true;
        _run = null;
        Announce(Texts.Quiz.Over);
        return null;
    }

    /// <summary>How many of the list are in the hall now</summary>
    internal int PlayersInside(Run run)
    {
        var world = services.GetRequiredService<IWorld>();
        return run.Players.Values.Count(id => world.GetPlayerByPid(id)?.Map == run.Hall);
    }

    /// <summary>
    /// Takes him into the hall from the entry person: a player while entry is open and his account has no other character in, a watcher otherwise.
    /// Staff only watch
    /// </summary>
    internal void Enter(PlayerEntity player)
    {
        if (Current is not { } run)
        {
            player.SendText(Texts.Quiz.NotOpen);
            return;
        }

        if (player.Map == run.Hall) return;
        if (run.EndingAt is not null)
        {
            player.SendText(Texts.Quiz.Ending);
            return;
        }

        var why = player.WhyNotTravel(afterFight: true);
        if (services.GetRequiredService<IWorld>() is not World.World world || player.Dead || player.CopyPlace is not null || why is not null)
        {
            if (why is { Text: { } text } refused) player.SendText(text, refused.Argument);
            else player.SendText(Texts.Quiz.NotNow);
            return;
        }

        if (run.Hall.PlaceCount >= Options.Places)
        {
            player.SendText(Texts.Quiz.Full);
            return;
        }

        // after the close whoever comes is out, late or back again: he arrives in the stands
        var spot = run.EntryOpen ? DungeonManager.Corner(run.Hall, Options.Entry.X, Options.Entry.Y) : InTheStands(run);
        var (id, account) = (player.Player.Id, player.Player.AccountId);
        if (world.Enter(id, run.Hall, spot, (player.PositionX, player.PositionY)) is null) return;
        player.EndForm(); // no transformation inside
        player.EnterCopy(spot.X, spot.Y);
        if (player.WarpTo is null)
        {
            world.RemovePlace(id); // the warp was refused: he stays
            return;
        }

        if (run.EntryOpen)
        {
            if (player.Groups.Count == 0) run.Players.TryAdd(account, id);
        }
        else if (run.Players.GetValueOrDefault(account) == id)
        {
            run.Players.Remove(account); // he left, or lost his connection, and comes back after the close: he is out
        }
    }

    private void Announce(Text text)
    {
        foreach (var player in services.GetRequiredService<IWorld>().GetPlayers())
        {
            Notice(player, text.Format(player.Language));
        }
    }
}
