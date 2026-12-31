using Pallasite.API;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.KingdomWar;

// The gates of the access grounds: the key that opens one, the move to the Holy Land and the access time (docs/design/combat/kingdom-war.md)
internal sealed partial class KingdomWarService
{
    internal ItemInstance NewKey() => new() { ItemId = File!.KeyItem, Count = 1, IsKey = true };

    /// <summary>A fall on an access ground: his place ends, so he goes to where he came from, and may sign up again while the gate is shut</summary>
    internal void Fell(PlayerEntity player) => (services.GetRequiredService<IWorld>() as World.World)?.RemovePlace(player.Player.Id);

    /// <summary>
    /// A fall on the Holy Land, counted in the step of the blow that kills. He stands up at his kingdom's start there; at the last fall he goes
    /// to where he came from, out of this war
    /// </summary>
    internal void FellOnLand(PlayerEntity player)
    {
        if (Current is not { } run || player.CopyPlace is not { } place) return;
        if (!run.Fighters.TryGetValue(player.Player.AccountId, out var fighter) || fighter.Character != player.Player.Id) return;
        var restart = gameOptions.Value.Restart;
        var (here, town) = (TimeSpan.FromSeconds(restart.HereSeconds), TimeSpan.FromSeconds(restart.TownSeconds));
        Count(run, fighter, player);
        if (++fighter.Falls >= Options.Falls)
        {
            fighter.HasPlace = false;
            place.Restart = new RestartRule(here, town, HereAllowed: false);
            Fell(player);
            player.SendText(Texts.KingdomWar.OutByFalls, fighter.Falls);
            return;
        }

        var start = Start(File!, fighter.Kingdom);
        var at = DungeonManager.Corner(run.Land, start.X, start.Y);
        place.Restart = new RestartRule(here, town, Here: at, Town: at, HereFull: Options.StandUpFull, TownFull: Options.StandUpFull,
            Protect: Options.ProtectSeconds);
        player.SendText(Texts.KingdomWar.Fallen, Options.Falls - fighter.Falls);
    }

    /// <summary>The key is on the seal: the kingdom moves in <c>GateSeconds</c>, and no more of it is admitted</summary>
    internal void OpenGate(KingdomGround ground)
    {
        if (Current is not { } run || !ground.Shut) return;
        ground.OpenedAt = Time.GetTimestamp();
        if (ground.Seal is { } seal) services.GetRequiredService<IWorld>().DespawnEntity(seal);
        var left = run.Grounds.Values.Where(g => g.Shut).Select(g => Name(g.Kingdom)).ToArray();
        Func<Language, string> shut = language => string.Join(", ", left.Select(name => name(language)));
        if (left.Length == 0) Tell(Texts.KingdomWar.LastGate, Name(ground.Kingdom));
        else Tell(Texts.KingdomWar.Gate, Name(ground.Kingdom), shut);
        logger.LogInformation("Kingdom war {War}: the gate of {Kingdom} opened", run.Id, ground.Kingdom);
    }

    /// <summary>
    /// Once a tick while a copy exists: who is away loses his place in time, the keys, the access time, and at most 20 moved to the Holy Land
    /// or sent home
    /// </summary>
    internal void Update()
    {
        if (services.GetRequiredService<IWorld>() is not World.World world) return;
        for (var i = _ending.Count - 1; i >= 0; i--)
        {
            if (SendHome(world, _ending[i])) continue;
            foreach (var map in _ending[i].Maps) map.Closing = true;
            _ending.RemoveAt(i);
        }

        if (Current is not { } run) return;
        if (run.Pending.Count > 0 && !OpenNext(world, run))
        {
            logger.LogError("Kingdom war {War}: a ground could not be opened, the war is ended", run.Id);
            Stop();
            return;
        }

        GivePlacesBack(world, run);
        var late = Time.GetElapsedTime(run.OpenedAt) >= TimeSpan.FromMinutes(Options.AccessMinutes);
        var budget = Quiz.QuizService.MovedPerTick;
        var allOut = run.Pending.Count == 0;
        var allOpen = run.Pending.Count == 0;
        foreach (var ground in run.Grounds.Values)
        {
            ground.KeepTheKey(world);
            if (late && ground.Shut)
            {
                ground.Out = true;
                Tell(Texts.KingdomWar.Late, Name(ground.Kingdom));
                logger.LogInformation("Kingdom war {War}: {Kingdom} is out, its gate still shut at the access time", run.Id, ground.Kingdom);
            }

            allOut &= ground.Out;
            allOpen &= !ground.Shut;
            if (ground.Out || (ground.OpenedAt is { } opened && Time.GetElapsedTime(opened) >= TimeSpan.FromSeconds(Options.GateSeconds)))
                budget = Leave(world, run, ground, budget);
        }

        if (allOut) Stop();
        else if (RunRounds(world, run, allOpen) && run.Land.Rules is HolyLandRules land) land.Fighting = run.Round > 0;
    }

    /// <summary>Those of the kingdom with a place on its access ground go to the Holy Land; when the kingdom is out, they and those on the Holy Land go home</summary>
    private int Leave(World.World world, Run run, KingdomGround ground, int budget)
    {
        var start = ground.Out ? null : Start(File!, ground.Kingdom);
        foreach (var fighter in run.Fighters.Values)
        {
            if (budget == 0) break;
            var character = fighter.Character;
            if (fighter.Kingdom != ground.Kingdom || world.PlaceOf(character) is not { } place) continue;
            if (place.Map != ground.Copy && !(ground.Out && place.Map == run.Land)) continue;
            var player = world.GetPlayerByPid(character) as PlayerEntity;
            if (player is { LeftTheGame: true }) player = null;
            if (player is not null && (player.WarpTo is not null || player.SpawnedOn != place.Map)) continue; // on his way in: a later tick

            budget--;
            world.RemovePlace(character);
            if (start is null || player?.GetPoint(EPoint.LEVEL) < Options.MinLevel)
            {
                if (player is { Dead: true }) player.Revive(false);
                player?.LeaveToExit(); // one who is away logs in where he came from
                continue;
            }

            var spot = DungeonManager.Corner(run.Land, start.X, start.Y);
            fighter.ReachedLand = true;
            if (world.Enter(character, run.Land, spot, place.Exit) is not null) player?.EnterCopy(spot.X, spot.Y);
        }

        return budget;
    }

    private static WarSpot Start(KingdomWarFile file, EEmpire kingdom) => kingdom switch
    {
        EEmpire.SHINSOO => file.HolyLand!.Start!.Shinsoo!,
        EEmpire.CHUNJO => file.HolyLand!.Start!.Chunjo!,
        _ => file.HolyLand!.Start!.Jinno!,
    };

    private static Func<Language, string> Name(EEmpire kingdom) => Texts.KingdomColour(kingdom).Format;
}
