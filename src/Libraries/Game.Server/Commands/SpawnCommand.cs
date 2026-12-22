using System.Security.Cryptography;
using CommandLine;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("m", "Spawn a monster or npc")]
[Command("mob", "Spawn a monster or npc")]
[Command("spawn", "Spawn a monster or npc")]
public class SpawnCommand : ICommandHandler<SpawnCommandOptions>
{
    private readonly IMonsterManager _monsterManager;
    private readonly IAnimationManager _animationManager;
    private readonly IWorld _world;
    private readonly ILogger<SpawnCommand> _logger;
    private readonly IDropProvider _dropProvider;
    private readonly IServiceProvider _serviceProvider;

    public SpawnCommand(IMonsterManager monsterManager, IAnimationManager animationManager, IWorld world,
        ILogger<SpawnCommand> logger, IDropProvider dropProvider, IServiceProvider serviceProvider)
    {
        _monsterManager = monsterManager;
        _animationManager = animationManager;
        _world = world;
        _logger = logger;
        _dropProvider = dropProvider;
        _serviceProvider = serviceProvider;
    }

    public Task ExecuteAsync(CommandContext<SpawnCommandOptions> context)
    {
        var proto = _monsterManager.GetMonster(context.Arguments.MonsterId);
        if (proto is null)
        {
            context.Player.SendText(Texts.Gm.NoMonster);
            return Task.CompletedTask;
        }

        for (var i = 0; i < context.Arguments.Count; i++)
        {
            // Calculate random spawn position close by the player
            var x = context.Player.PositionX + RandomNumberGenerator.GetInt32(-1500, 1501);
            var y = context.Player.PositionY + RandomNumberGenerator.GetInt32(-1500, 1501);

            var map = context.Player.Map; // the map he stands in, which a copy shares the coordinates of

            if (map is null || !map.IsPositionInside(x, y)) // near an edge the random point can fall outside it
            {
                context.Player.SendText(Texts.Gm.MapNotFound);
                return Task.CompletedTask;
            }

            // Create entity instance
            var monster = new MonsterEntity(_monsterManager, _dropProvider, _animationManager, _serviceProvider, map,
                _logger,
                context.Arguments.MonsterId, x, y);
            _world.SpawnEntity(monster);
        }

        return Task.CompletedTask;
    }
}

public class SpawnCommandOptions
{
    [Value(0, Required = true)] public uint MonsterId { get; set; }

    [Value(1)] public uint Count { get; set; } = 1;
}
