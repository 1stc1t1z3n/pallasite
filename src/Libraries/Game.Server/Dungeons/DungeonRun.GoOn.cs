using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// A rest phase (docs/design/dungeon-pieces.md, P6): no monsters and no end, an NPC that asks whether to go on. Who has its level says, and
/// everybody goes up; at <c>restSeconds</c> they go by themselves when somebody of the level is inside, else the copy closes
/// </summary>
internal sealed partial class DungeonRun
{
    private MonsterEntity? _goOnNpc;
    private bool _goOn; // somebody said yes: the step of this tick goes on

    internal MonsterEntity? GoOnNpc => _goOnNpc;

    private PhaseGoOn? Rest => Now == Stage.Resting && !_lost && !Copy.Closing ? File.PhaseList[Phase].GoOn : null;

    private static bool HasLevel(PlayerEntity player, PhaseGoOn goOn) => player.GetPoint(EPoint.LEVEL) >= goOn.MinLevel;

    private void BeginRest(PhaseGoOn goOn, int seconds)
    {
        Now = Stage.Resting;
        _goOnNpc = Copy.SpawnMonster(goOn.Npc, goOn.X, goOn.Y);
        if (_goOnNpc is null) Broken = $"the npc {goOn.Npc} of a rest phase could not be put";
        var minutes = (seconds + 59) / 60;
        if (goOn.MinLevel > 0) Tell(Texts.Dungeons.RestLevelClock, minutes, goOn.MinLevel);
        else Tell(Texts.Dungeons.RestClock, minutes);
    }

    private void StepRest(PhaseGoOn goOn, TickContext ctx)
    {
        if (!_goOn)
        {
            if (ctx.ElapsedSince(_since) < TimeSpan.FromSeconds(File.PhaseList[Phase].RestSeconds)) return;
            if (!SomebodyHasLevel(goOn))
            {
                Tell(Texts.Dungeons.RestNobody, goOn.MinLevel);
                _lost = true;
                return;
            }
        }

        _goOn = false;
        if (_goOnNpc is not null) world.DespawnEntity(_goOnNpc);
        _goOnNpc = null;
        foreach (var place in world.PlacesOn(Copy)) (place.Work, place.Casts, place.Acts) = (0, 0, 0); // a rest is no part of the floor that comes
        Begin(Phase + 1, ctx);
    }

    private bool SomebodyHasLevel(PhaseGoOn goOn)
    {
        foreach (var entity in Copy.Entities)
        {
            if (entity is PlayerEntity { Dead: false } player && HasLevel(player, goOn)) return true; // a party of the dead goes nowhere by itself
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
            if (await quest.AskAsync([Texts.Dungeons.RestAsk.Format(language)], Texts.Dungeons.RestGo.Format(language),
                    Texts.Dungeons.RestStay.Format(language)) is not { } answer) return;
            quest.EndQuest();
            if (answer == QuestionAnswer.Yes && Phase == phase) SaidGoOn(player);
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
