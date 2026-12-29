using CommandLine;
using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

/// <summary>Night and snow over the whole world: a server flag, so it outlives a restart, told to who is in and to who comes in</summary>
internal static class WorldSky
{
    public const string Night = "night", Snow = "xmas_snow";

    public static string Command(string flag, bool on) => flag == Night ? on ? "DayMode dark" : "DayMode light" : on ? "xmas_snow 1" : "xmas_snow 0";

    /// <summary>At the entry into the game: only what is on has to be told</summary>
    public static void Tell(PlayerEntity player)
    {
        foreach (var flag in (ReadOnlySpan<string>)[Night, Snow])
        {
            if (player.ServerFlags?.Get(flag) == 1) player.SendChatCommand(Command(flag, true));
        }
    }

    public static void Set(CommandContext<OnOffOptions> context, ServerFlags flags, string flag)
    {
        var value = context.Arguments.Value;
        if (value is not (0 or 1))
        {
            context.Player.SendText(Texts.Gm.ValueInvalid);
            return;
        }

        var before = flags.Get(flag);
        flags.Set(flag, value);
        foreach (var player in context.Player.Map!.World.GetPlayers().OfType<PlayerEntity>()) player.SendChatCommand(Command(flag, value == 1));
        GmCommandChange.Note($"flag {flag}: {before} -> {value}");
        context.Player.SendText(Texts.Gm.FlagValue, flag, (long)value);
    }
}

[Command("eclipse", "Night over the whole world (1) or day again (0): /eclipse <0 or 1>")]
internal sealed class EclipseCommand(ServerFlags flags) : ICommandHandler<OnOffOptions>
{
    public Task ExecuteAsync(CommandContext<OnOffOptions> context)
    {
        WorldSky.Set(context, flags, WorldSky.Night);
        return Task.CompletedTask;
    }
}

[Command("xmas_snow", "Snow over the whole world (1) or none (0): /xmas_snow <0 or 1>")]
internal sealed class SnowCommand(ServerFlags flags) : ICommandHandler<OnOffOptions>
{
    public Task ExecuteAsync(CommandContext<OnOffOptions> context)
    {
        WorldSky.Set(context, flags, WorldSky.Snow);
        return Task.CompletedTask;
    }
}

[Command("notice_map", "A notice to everybody on your map: /notice_map \"message\"")]
internal sealed class NoticeMapCommand : ICommandHandler<NoticeMapOptions>
{
    public Task ExecuteAsync(CommandContext<NoticeMapOptions> context)
    {
        if (string.IsNullOrWhiteSpace(context.Arguments.Message))
        {
            context.Player.SendText(Texts.Gm.NoticeMapUsage);
            return Task.CompletedTask;
        }

        var chat = new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Vid = 0, Empire = 0, Message = context.Arguments.Message };
        foreach (var player in context.Player.Map!.World.GetPlayers())
        {
            if (player.Map == context.Player.Map) player.Connection.Send(chat);
        }

        return Task.CompletedTask;
    }
}

[Command("cooltime", "No waits for your skills until you log out: /cooltime")]
internal sealed class CooltimeCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is not PlayerEntity player) return Task.CompletedTask;
        player.NoSkillWaits = true;
        GmCommandChange.Note($"{player.Name}: no skill waits");
        player.SendText(Texts.Gm.NoSkillWaits);
        return Task.CompletedTask;
    }
}

internal sealed class OnOffOptions
{
    [Value(0, Required = true)] public int Value { get; set; }
}

internal sealed class NoticeMapOptions
{
    [Value(0, Required = true)] public string Message { get; set; } = "";
}
