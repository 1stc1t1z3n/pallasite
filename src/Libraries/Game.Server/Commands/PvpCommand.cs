using Pallasite.Game.World.Entities;
using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;

namespace Pallasite.Game.Commands;

[Command("pvp", "Ask another player for a duel, or accept theirs")]
[CommandNoPermission]
public class PvpCommand : ICommandHandler<PvpCommandOptions>
{
    private readonly IWorld _world;
    private readonly PvpManager _pvp;

    public PvpCommand(IWorld world, PvpManager pvp)
    {
        _world = world;
        _pvp = pvp;
    }

    public Task ExecuteAsync(CommandContext<PvpCommandOptions> context)
    {
        if (context.Player is PlayerEntity asker && (asker.RefuseInQuiz() || asker.RefuseInWar())) return Task.CompletedTask;
        var target = Find(_world, context.Arguments.Target, context.Player);
        if (target is null) PvpManager.NotFound(context.Player, context.Arguments.Target);
        else _pvp.Request(context.Player, target, context.Arguments.Target);
        return Task.CompletedTask;
    }

    /// <summary>The player to challenge, by vid or by name: a hidden one the asker may not see is not found, as a name nobody has</summary>
    internal static IPlayerEntity? Find(IWorld world, string target, IPlayerEntity asker) =>
        (uint.TryParse(target, out var vid) ? world.GetPlayerById(vid) : world.GetPlayer(target)) is { } found && !found.IsHiddenFrom(asker) && (asker as PlayerEntity)?.RefuseWatching() != true ? found : null;
}

[Command("pvp_refuse", "Refuse a duel somebody asked for, or take back the one you asked for")]
[CommandNoPermission]
public class PvpRefuseCommand : ICommandHandler<PvpCommandOptions>
{
    private readonly IWorld _world;
    private readonly PvpManager _pvp;

    public PvpRefuseCommand(IWorld world, PvpManager pvp)
    {
        _world = world;
        _pvp = pvp;
    }

    public Task ExecuteAsync(CommandContext<PvpCommandOptions> context)
    {
        var target = PvpCommand.Find(_world, context.Arguments.Target, context.Player);
        if (target is null) PvpManager.NotFound(context.Player, context.Arguments.Target);
        else _pvp.Refuse(context.Player, target);
        return Task.CompletedTask;
    }
}

[Command("pvp_block", "Take no duel challenges (on), or take them again (off); without a word it switches")]
[CommandNoPermission]
public class PvpBlockCommand : ICommandHandler<PvpBlockOptions>
{
    private readonly PvpManager _pvp;

    public PvpBlockCommand(PvpManager pvp)
    {
        _pvp = pvp;
    }

    public Task ExecuteAsync(CommandContext<PvpBlockOptions> context)
    {
        bool? wanted = context.Arguments.State?.ToLowerInvariant() switch
        {
            "on" => true,
            "off" => false,
            _ => null,
        };
        _pvp.SetBlocked(context.Player, wanted);
        _pvp.TellBlock(context.Player, line: true);
        return Task.CompletedTask;
    }
}

public class PvpBlockOptions
{
    [Value(0, Required = false)] public string? State { get; set; }
}

public class PvpCommandOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
}
