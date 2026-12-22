using System.Security.Cryptography;
using CommandLine;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("group", "Spawn a monster group")]
public class GroupCommand : ICommandHandler<GroupCommandOptions>
{
    private readonly IMonsterManager _monsterManager;
    private readonly IAnimationManager _animationManager;
    private readonly IWorld _world;
    private readonly ILogger<GroupCommand> _logger;
    private readonly IDropProvider _dropProvider;
    private readonly IServiceProvider _serviceProvider;

    public GroupCommand(IMonsterManager monsterManager, IAnimationManager animationManager, IWorld world,
        ILogger<GroupCommand> logger, IDropProvider dropProvider,
        IServiceProvider serviceProvider)
    {
        _monsterManager = monsterManager;
        _animationManager = animationManager;
        _world = world;
        _logger = logger;
        _dropProvider = dropProvider;
        _serviceProvider = serviceProvider;
    }

    public Task ExecuteAsync(CommandContext<GroupCommandOptions> context)
    {
        var group = _world.GetGroup(context.Arguments.GroupId);
        if (group is null)
        {
            context.Player.SendText(Texts.Gm.NoMonsterGroup);
            return Task.CompletedTask;
        }


        foreach (var monsterId in group.Members.Select(x => x.Id).Prepend(group.Leader))
        {
            var proto = _monsterManager.GetMonster(monsterId);
            if (proto is null)
            {
                _logger.LogWarning("Tried to spawn monster {MonsterId} in group {GroupId} but it does not exist",
                    monsterId, group.Id);
                continue;
            }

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
                _logger, monsterId, x, y);
            _world.SpawnEntity(monster);
        }

        return Task.CompletedTask;
    }
}

public class GroupCommandOptions
{
    [Value(0, Required = true)] public uint GroupId { get; set; }
}
