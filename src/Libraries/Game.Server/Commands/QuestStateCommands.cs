using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.API.Core.Models;

namespace Pallasite.Game.Commands;

// Staff: the saved state of a player's quests, for support (read, set, delete). The player has to be in the game; the change is saved and
// shown to him like one the quest made. /setqf takes "@state" as the flag to move the quest to a step ("-" for none): no flag has an "@"
internal static class QuestStateCommands
{
    public const string StateName = "@state";

    public static IPlayerEntity? Target(IPlayerEntity staff, IWorld world, string name)
    {
        var target = world.GetPlayer(name);
        if (target is null) staff.SendText(Texts.Gm.TargetNotFound);
        return target;
    }

    public static QuestState? Quest(IPlayerEntity staff, IPlayerEntity target, string id)
    {
        var state = target.Quests.Values.OfType<Quest.Quest>().FirstOrDefault(q => q.State.QuestId == id && id.Length > 0)?.State;
        if (state is null) staff.SendText(Texts.Gm.QuestUnknown, target.Name);
        return state;
    }

    /// <summary>A page of the quest is open before him: what it says and what its answer does would no longer match</summary>
    public static bool PageOpen(IPlayerEntity staff, IPlayerEntity target, QuestState state)
    {
        if (target.CurrentQuest is not Quest.Quest open || open.State != state) return false;
        staff.SendText(Texts.Gm.QuestPageOpen, target.Name);
        return true;
    }

    public static string Line(QuestState state) =>
        $"{state.QuestId}: @state={(state.Name.Length == 0 ? "-" : state.Name)} {string.Join(' ', state.Flags.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}={f.Value}"))}".TrimEnd();
}

[Command("getqf", "Shows a player's quest state: /getqf <player> [quest]")]
internal sealed class GetQuestFlagCommand(IWorld world) : ICommandHandler<GetQuestFlagOptions>
{
    public Task ExecuteAsync(CommandContext<GetQuestFlagOptions> context)
    {
        var args = context.Arguments;
        if (QuestStateCommands.Target(context.Player, world, args.Target) is not { } target) return Task.CompletedTask;
        if (args.Quest is { } id)
        {
            if (QuestStateCommands.Quest(context.Player, target, id) is { } one) context.Player.SendChatInfo(QuestStateCommands.Line(one));
            return Task.CompletedTask;
        }

        var held = target.Quests.Values.OfType<Quest.Quest>().Select(q => q.State).Where(s => s.QuestId.Length > 0 && !s.IsEmpty)
            .OrderBy(s => s.QuestId, StringComparer.Ordinal).ToList();
        if (held.Count == 0) context.Player.SendText(Texts.Gm.QuestNone, target.Name);
        foreach (var state in held) context.Player.SendChatInfo(QuestStateCommands.Line(state));
        return Task.CompletedTask;
    }
}

[Command("setqf", "Sets a flag of a player's quest (0 removes it): /setqf <player> <quest> <flag or @state> <value>")]
internal sealed class SetQuestFlagCommand(IWorld world) : ICommandHandler<SetQuestFlagOptions>
{
    public Task ExecuteAsync(CommandContext<SetQuestFlagOptions> context)
    {
        var args = context.Arguments;
        if (QuestStateCommands.Target(context.Player, world, args.Target) is not { } target) return Task.CompletedTask;
        if (QuestStateCommands.Quest(context.Player, target, args.Quest) is not { } state || QuestStateCommands.PageOpen(context.Player, target, state)) return Task.CompletedTask;

        var before = QuestStateCommands.Line(state);
        if (args.Flag == QuestStateCommands.StateName)
        {
            var name = args.Value == "-" ? "" : args.Value;
            if (name.Length > 0 && !QuestState.IsValidName(name))
            {
                context.Player.SendText(Texts.Gm.QuestValue);
                return Task.CompletedTask;
            }

            state.SetName(name);
        }
        else
        {
            if (!QuestState.IsValidName(args.Flag) || !int.TryParse(args.Value, out var value))
            {
                context.Player.SendText(Texts.Gm.QuestValue);
                return Task.CompletedTask;
            }

            if (!state.TrySetFlag(args.Flag, value))
            {
                context.Player.SendText(Texts.Gm.QuestFull);
                return Task.CompletedTask;
            }
        }

        var after = QuestStateCommands.Line(state);
        GmCommandChange.Note($"{target.Name}: quest {before} -> {after}");
        context.Player.SendChatInfo(after);
        return Task.CompletedTask;
    }
}

[Command("delqf", "Removes a flag of a player's quest, or the quest's whole state: /delqf <player> <quest> [flag]")]
internal sealed class DeleteQuestFlagCommand(IWorld world) : ICommandHandler<DeleteQuestFlagOptions>
{
    public Task ExecuteAsync(CommandContext<DeleteQuestFlagOptions> context)
    {
        var args = context.Arguments;
        if (QuestStateCommands.Target(context.Player, world, args.Target) is not { } target) return Task.CompletedTask;
        if (QuestStateCommands.Quest(context.Player, target, args.Quest) is not { } state || QuestStateCommands.PageOpen(context.Player, target, state)) return Task.CompletedTask;

        var before = QuestStateCommands.Line(state);
        if (args.Flag is null) state.Reset();
        else if (!QuestState.IsValidName(args.Flag) || !state.ClearFlag(args.Flag))
        {
            context.Player.SendText(Texts.Gm.QuestNoFlag);
            return Task.CompletedTask;
        }

        var after = QuestStateCommands.Line(state);
        GmCommandChange.Note($"{target.Name}: quest {before} -> {after}");
        context.Player.SendChatInfo(after);
        return Task.CompletedTask;
    }
}

internal sealed class GetQuestFlagOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
    [Value(1)] public string? Quest { get; set; }
}

internal sealed class SetQuestFlagOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
    [Value(1, Required = true)] public string Quest { get; set; } = "";
    [Value(2, Required = true)] public string Flag { get; set; } = "";
    [Value(3, Required = true)] public string Value { get; set; } = "";
}

internal sealed class DeleteQuestFlagOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
    [Value(1, Required = true)] public string Quest { get; set; } = "";
    [Value(2)] public string? Flag { get; set; }
}
