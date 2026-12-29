using System.Globalization;
using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.Game.GuildWars;
using Pallasite.Game.Matches;

namespace Pallasite.Game.Commands;

// Staff: the arena duels and the guild wars that are on, and the end of them. An ended duel has no winner; /gwstop ends a war as a draw,
// whatever the score, and /gwcancel drops it with no result

[Command("duel_list", "Lists the arena duels that are on")]
internal sealed class DuelListCommand(MatchManager matches) : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (matches.Running.Count == 0) context.Player.SendText(Texts.Gm.NoDuels);
        foreach (var match in matches.Running)
        {
            string Team(int team) => string.Join(" + ", match.Teams[team].Select(id => match.Names.GetValueOrDefault(id, id.ToString(CultureInfo.InvariantCulture))));
            var line = $"#{match.Number}: {Team(0)} x {Team(1)} ({match.State} {match.Wins[0]}-{match.Wins[1]})";
            context.Player.SendChatInfo(line);
        }

        return Task.CompletedTask;
    }
}

[Command("end_duel", "Ends the arena duel of a player, with no winner: /end_duel <player>")]
internal sealed class EndDuelCommand(MatchManager matches, IWorld world) : ICommandHandler<EndDuelOptions>
{
    public Task ExecuteAsync(CommandContext<EndDuelOptions> context)
    {
        if (world.GetPlayer(context.Arguments.Target) is not { } target)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
            return Task.CompletedTask;
        }

        if (!matches.End(target.Player.Id))
        {
            context.Player.SendText(Texts.Gm.NotInDuel, target.Name);
            return Task.CompletedTask;
        }

        GmCommandChange.Note($"duel of {target.Name} ended");
        context.Player.SendText(Texts.Gm.DuelsEnded, 1);
        return Task.CompletedTask;
    }
}

[Command("end_all_duel", "Ends every arena duel, with no winner; the queue goes on")]
internal sealed class EndAllDuelsCommand(MatchManager matches) : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        var count = matches.Running.Count;
        matches.Stop();
        GmCommandChange.Note($"{count} duel(s) ended");
        context.Player.SendText(Texts.Gm.AllDuelsEnded, count);
        return Task.CompletedTask;
    }
}

[Command("gwlist", "Lists the guild wars that are on, waiting or declared")]
internal sealed class GuildWarListCommand(GuildWarManager wars, TimeProvider time) : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (wars.Wars.Count == 0) context.Player.SendText(Texts.Gm.NoWars);
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var war in wars.Wars)
        {
            var since = war.Status == Persistence.Entities.Guilds.GuildWarStatus.OnWar ? $" {(int)(now - war.StartsAt).TotalSeconds} s" : "";
            var line = $"{war.NameA} x {war.NameB}: {war.Status} type {war.Type} {war.ScoreA}-{war.ScoreB}{since}";
            context.Player.SendChatInfo(line);
        }

        return Task.CompletedTask;
    }
}

[Command("gwstop", "Ends a running guild war as a draw: /gwstop <guild> <guild>")]
internal sealed class GuildWarStopCommand(GuildWarManager wars) : ICommandHandler<TwoGuildsOptions>
{
    public Task ExecuteAsync(CommandContext<TwoGuildsOptions> context)
    {
        var (first, second) = (context.Arguments.First, context.Arguments.Second);
        if (wars.Between(first, second) is not { } war || !wars.StopByStaff(war))
        {
            context.Player.SendText(Texts.Gm.NoSuchWar, first, second);
            return Task.CompletedTask;
        }

        GmCommandChange.Note($"war {war.NameA} against {war.NameB} ({war.ScoreA}-{war.ScoreB}) stopped as a draw");
        context.Player.SendText(Texts.Gm.WarEnding, war.NameA, war.NameB);
        return Task.CompletedTask;
    }
}

[Command("gwcancel", "Cancels a guild war, with no result: /gwcancel <guild> <guild>")]
internal sealed class GuildWarCancelCommand(GuildWarManager wars) : ICommandHandler<TwoGuildsOptions>
{
    public Task ExecuteAsync(CommandContext<TwoGuildsOptions> context)
    {
        var (first, second) = (context.Arguments.First, context.Arguments.Second);
        if (wars.Between(first, second) is not { } war || !wars.CancelByStaff(war))
        {
            context.Player.SendText(Texts.Gm.NoSuchWar, first, second);
            return Task.CompletedTask;
        }

        GmCommandChange.Note($"war {war.NameA} against {war.NameB} cancelled");
        context.Player.SendText(Texts.Gm.WarEnding, war.NameA, war.NameB);
        return Task.CompletedTask;
    }
}

internal sealed class EndDuelOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
}

internal sealed class TwoGuildsOptions
{
    [Value(0, Required = true)] public string First { get; set; } = "";
    [Value(1, Required = true)] public string Second { get; set; } = "";
}
