using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// A rest phase (docs/design/dungeons/dungeon-pieces.md, P6): no monsters and no end, an NPC that asks whether to go on. Who has its level says, and
/// everybody goes up; at <c>restSeconds</c> they go by themselves when somebody of the level is inside, else the copy closes
/// </summary>
internal sealed partial class DungeonRun
{
    private MonsterEntity? _goOnNpc;
    private bool _goOn; // somebody said yes: the step of this tick goes on
    private DungeonSmith? _smith;
    private readonly Dictionary<uint, int> _smithTries = new(); // of the whole run, by character

    internal MonsterEntity? GoOnNpc => _goOnNpc;

    /// <summary>The smith, when that is him and his rest lasts</summary>
    internal DungeonSmith? SmithAt(IEntity npc) => _smith is { Gone: false } smith && ReferenceEquals(smith.Npc, npc) ? smith : null;

    private PhaseGoOn? Rest => Now == Stage.Resting && !_lost && !Copy.Closing ? File.PhaseList[Phase].GoOn : null;

    private static bool HasLevel(PlayerEntity player, PhaseGoOn goOn) => player.GetPoint(EPoint.LEVEL) >= goOn.MinLevel;

    private void BeginRest(PhaseGoOn goOn, DungeonPhase phase)
    {
        Now = Stage.Resting;
        var smith = phase.Smiths is { DrawnFrom: { } list } ? Among(dice, list) : null; // one of them stands where the NPC would
        var npc = smith?.Npc ?? goOn.Npc;
        _goOnNpc = Copy.SpawnMonster(npc, goOn.X, goOn.Y);
        if (_goOnNpc is null) Broken = $"the npc {npc} of a rest phase could not be put";
        else if (smith is not null) _smith = new DungeonSmith(phase.Smiths!, smith.Takes!, _goOnNpc, _smithTries);
        var minutes = (phase.RestSeconds + 59) / 60;
        if (goOn.NoClock && goOn.MinLevel > 0) Tell(Texts.Dungeons.RestLevelNoClock, goOn.MinLevel);
        else if (goOn.NoClock) Tell(Texts.Dungeons.RestNoClock);
        else if (goOn.MinLevel > 0) Tell(Texts.Dungeons.RestLevelClock, minutes, goOn.MinLevel);
        else Tell(Texts.Dungeons.RestClock, minutes);
        if (goOn.Takes is not null && !goOn.NoClock) Tell(Texts.Dungeons.RestClockTakes); // at the end of the clock nobody is asked
    }

    private void StepRest(PhaseGoOn goOn, TickContext ctx)
    {
        if (!_goOn)
        {
            // with no clock nothing else would end a rest that nobody can end
            if (goOn.NoClock ? !NobodyCanSay(goOn) : ctx.ElapsedSince(_since) < TimeSpan.FromSeconds(File.PhaseList[Phase].RestSeconds)) return;
            if (goOn.NoClock || !SomebodyHasLevel(goOn))
            {
                Tell(Texts.Dungeons.RestNobody, goOn.MinLevel);
                _lost = true;
                return;
            }
        }

        _goOn = false;
        if (goOn.Takes is { } takes && !TakeToGoOn(takes))
        {
            Tell(Texts.Dungeons.RestNobodyHasIt);
            _lost = true;
            return;
        }

        PhasesOver++; // a body that lay in the rest is not revived in what comes next
        EndSmith();
        if (_goOnNpc is not null) world.DespawnEntity(_goOnNpc);
        _goOnNpc = null;
        TakeAway(); // what the rest put does not walk into the next phase
        foreach (var place in world.PlacesOn(Copy)) (place.Work, place.Casts, place.Acts) = (0, 0, 0); // a rest is no part of the floor that comes
        Begin(Phase + 1, ctx);
    }

    /// <summary>
    /// Takes the thing from everybody who goes up, in one write. Who has none leaves by the exit, and who is away loses his place and is told when
    /// he is back. False: nobody has it. The check, the taking and the places are one step of the tick
    /// </summary>
    private bool TakeToGoOn(DungeonTakes takes)
    {
        List<PlayerEntity> pay = [], without = [];
        List<uint> away = [];
        foreach (var place in world.PlacesOn(Copy))
        {
            if (Present(place.CharacterId) is not { } player) away.Add(place.CharacterId);
            else if (!player.Dead || !OutOfDeaths(place.CharacterId)) (player.SpendableOf(takes.Item) >= takes.Count ? pay : without).Add(player); // one out of deaths is on his way out
        }

        if (pay.Count == 0) return false;
        foreach (var character in away)
        {
            world.RemovePlace(character);
            world.TellPlaceLost(character);
        }

        foreach (var player in without)
        {
            player.SendText(Texts.Dungeons.RestWithoutIt);
            world.RemovePlace(player.Player.Id);
            player.LeaveCopy();
        }

        _ = PayToGoOnAsync(takes, pay); // everything is taken before it first waits, in this tick
        return true;
    }

    /// <summary>The character of a place when he is on the copy, connected and on no warp; else he counts as away</summary>
    private PlayerEntity? Present(uint character) =>
        PlayerOf(character) is { LeftTheGame: false, IsGone: false, WarpTo: null } player && player.SpawnedOn == Copy ? player : null;

    /// <summary>How many of those present would be put out if the group went up now</summary>
    private int Lacking(DungeonTakes takes) => world.PlacesOn(Copy).Count(place =>
        Present(place.CharacterId) is { } player && !(player.Dead && OutOfDeaths(place.CharacterId)) && player.SpendableOf(takes.Item) < takes.Count);

    /// <summary>As at the entry: the database gets all of it or none, and a write that is refused or of unknown outcome closes the copy</summary>
    private async Task PayToGoOnAsync(DungeonTakes takes, List<PlayerEntity> pay)
    {
        using var unit = pay[0].BeginWriteUnit();
        foreach (var member in pay)
        {
            if (member.Spend(takes.Item, takes.Count) is var took && took < takes.Count)
                Log?.LogError("Dungeon {Id}: going on took {Took} of {Count} of the item {Item} from {Name}", File.Id, took, takes.Count, takes.Item, member.Name); // cannot happen: checked just before
        }

        try
        {
            await unit.CommitAsync();
        }
        catch (WriteBehindStoppedException)
        {
            // the server is stopping: the copy goes with it
        }
        catch (Exception e)
        {
            // refused, or not known whether it was written (the queue ends the sessions in both): nothing is given back in memory
            Log?.LogError(e, "Dungeon {Id}: what going on took was not written, or may not have been: the copy closes", File.Id);
            Copy.Closing = true;
        }
    }

    private void EndSmith()
    {
        if (_smith is not null) _smith.Gone = true;
        _smith = null;
    }

    /// <summary>Everybody who has a place is here and below the level: one who is away may still come back with it</summary>
    private bool NobodyCanSay(PhaseGoOn goOn) =>
        goOn.MinLevel > 0 && world.PlacesOn(Copy).All(place => Present(place.CharacterId) is { } player && !HasLevel(player, goOn));

    private bool SomebodyHasLevel(PhaseGoOn goOn)
    {
        foreach (var entity in Copy.Entities)
        {
            if (entity is PlayerEntity { Dead: false, Invisible: false } player && HasLevel(player, goOn)) return true; // a party of the dead goes nowhere by itself
        }

        return false;
    }

    /// <summary>A click on the NPC, from near: the question to who has the level, the level to who has not</summary>
    internal void TalkGoOn(PlayerEntity player)
    {
        if (Rest is not { } goOn || player.Dead) return;
        if (!HasLevel(player, goOn))
        {
            player.SendText(Texts.Dungeons.RestNeedsLevel, goOn.MinLevel);
            return;
        }

        _ = AskGoOnAsync(player);
    }

    /// <summary>The answer comes on the tick, from the packet of the client: nothing here waits for anything else</summary>
    private async Task AskGoOnAsync(PlayerEntity player)
    {
        try
        {
            if (player.GetQuestInstance<InternalQuest>() is not { } quest) return;
            if (quest.AskedByServer || player.CurrentQuest is not null)
            {
                player.SendText(Texts.Dungeons.RestBusy); // a second question would take the place of the first
                return;
            }

            var language = player.Language;
            var phase = Phase;
            var takes = Rest?.Takes;
            var told = takes is null ? 0 : Lacking(takes);
            var ask = Texts.Dungeons.RestAsk.Format(language);
            if (await quest.AskAsync(told > 0 ? [ask, Texts.Dungeons.RestAskLacking.Format(language, told)] : [ask], Texts.Dungeons.RestGo.Format(language),
                    Texts.Dungeons.RestStay.Format(language)) is not { } answer) return;
            quest.EndQuest();
            if (answer != QuestionAnswer.Yes || Phase != phase) return;
            if (takes is not null && Lacking(takes) > told) _ = AskGoOnAsync(player); // more would be put out than he was told: asked again
            else SaidGoOn(player);
        }
        catch (Exception e)
        {
            Log?.LogError(e, "Dungeon {Id}: the question of the rest to {Name} failed", File.Id, player.Name);
        }
    }

    /// <summary>Yes: asked again of the one who says it, for he may have died, left or lost the level since the click</summary>
    internal void SaidGoOn(PlayerEntity player)
    {
        if (Rest is { } goOn && !player.Dead && player.SpawnedOn == Copy && player.WarpTo is null && !player.IsGone && !player.LeftTheGame && HasLevel(player, goOn)) _goOn = true;
    }
}
