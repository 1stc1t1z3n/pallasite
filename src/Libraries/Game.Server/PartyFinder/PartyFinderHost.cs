using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PartyFinding;

/// <summary>The party finder of this server: what it asks of the world, the parties, the wars and the monsters</summary>
internal static class PartyFinderHost
{
    // The affects that hide a player from the others: the ninja's camouflage, the invisibility of the staff and of a revive
    private const ulong Hidden = (ulong)(EAffectFlags.INVISIBILITY | EAffectFlags.EUNHYUNG | EAffectFlags.REVIVE_INVISIBLE);

    public static PartyFinder Create(IServiceProvider services) => Create(services, null);

    /// <param name="fixedTargets">A catalogue of its own, for the tests: none reads the bosses of the maps</param>
    public static PartyFinder Create(IServiceProvider services, IReadOnlyList<FinderTarget>? fixedTargets)
    {
        var world = new Lazy<World.World>(() => (World.World)services.GetRequiredService<IWorld>());
        var parties = services.GetRequiredService<IPartyManager>();
        var wars = services.GetRequiredService<GuildWarManager>();
        var gameOptions = services.GetRequiredService<IOptions<GameOptions>>().Value;
        var options = gameOptions.PartyFinder;
        var monsters = services.GetRequiredService<IMonsterManager>();
        var items = services.GetRequiredService<IItemManager>();
        var dropProvider = services.GetRequiredService<IDropProvider>();
        var log = services.GetRequiredService<ILogger<PartyFinder>>();
        var host = new FinderHost
        {
            Find = pid => world.Value.GetPlayerByPid(pid) is PlayerEntity player ? Describe(player) : null,
            EnemiesOf = wars.EnemiesOf,
            Admit = (leader, asker) => world.Value.GetPlayerByPid(leader) is { } l && world.Value.GetPlayerByPid(asker) is { } a
                ? PartyRules.Admit(l, a, parties, world.Value)
                : PartyJoinError.AlreadyInParty,
            Drops = (monster, level) => monsters.GetMonster(monster) is { } data ? DropChances.Rows(dropProvider, gameOptions, data, level) : [],
            DungeonDrops = (id, level) => services.GetService<Dungeons.DungeonManager>()?.Get(id) is { } file
                ? FinderDungeonDrops.Rows(file, world.Value.GetGroup, monster =>
                    monsters.GetMonster(monster) is { } data ? DropChances.Rows(dropProvider, gameOptions, data, level) : [])
                : [],
            Item = items.GetItem,
            Lycan = gameOptions.Lycan.Enabled,
            Targets = () => fixedTargets ?? FinderCatalogue.Join(
                FinderCatalogue.Dungeons(services.GetService<Dungeons.DungeonManager>()?.EnabledById() ?? []), BossesOf(world.Value, services, log)),
            Mine = (pid, mine) =>
            {
                if (world.Value.GetPlayerByPid(pid) is PlayerEntity player) FinderPackets.SendMine(player, mine, 0);
            },
            AskEnded = (pid, code) =>
            {
                if (world.Value.GetPlayerByPid(pid) is PlayerEntity player) FinderPackets.AskEnded(player, code);
            },
            Tell = (pid, note) =>
            {
                if (world.Value.GetPlayerByPid(pid) is not { } player) return;
                var target = player.Language == Pallasite.API.Language.En && note.TargetEn.Length > 0 ? note.TargetEn : note.Target; // in his language
                if (note.Kind == FinderNoteKind.Listed) player.SendText(Texts.PartyFinder.Listed, target, note.Leader);
                else player.SendText(Texts.PartyFinder.Ended, target);
            },
        };
        return new PartyFinder(services.GetRequiredService<TimeProvider>(), parties, host, options, log);
    }

    /// <summary>The finder's view of a player: null while he is not in the world, and a change of map is that too</summary>
    public static FinderPlayer? Describe(PlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var why = player.WhyNot(Activity.FindParty);
        if (why is { Reason: Reason.Gone } || player.LeftTheGame) return null;
        var data = player.Player;
        return new FinderPlayer(data.Id, data.AccountId, data.Name, (byte)data.PlayerClass, data.Level, data.Empire, data.GuildId,
            Visible: (player.AffectFlags & Hidden) == 0 && !player.Invisible, InPlace: player.Map is Map { IsCopy: true } || player.CopyPlace is not null,
            Fighting: player.InDuel || player.InWarFight, player.RefusesParty, why?.Reason);
    }

    private static IReadOnlyList<FinderTarget> BossesOf(World.World world, IServiceProvider services, ILogger log)
    {
        var monsters = services.GetRequiredService<IMonsterManager>();
        return FinderCatalogue.Bosses([.. world.LocalMaps.Select(m => (m.Name, m.SpawnPoints))], world.GetGroup, world.GetGroupCollection, monsters.GetMonster,
            warning => log.LogWarning("{Warning}", warning));
    }
}
