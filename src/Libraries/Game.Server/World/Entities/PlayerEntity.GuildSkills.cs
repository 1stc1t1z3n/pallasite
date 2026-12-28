using Pallasite.API;
using Pallasite.API.Game.Types.Items;

namespace Pallasite.Game.World.Entities;

// The effects of the guild's skills on this member (CG-12, docs/design/guilds.md): one timed affect for each skill (two for Acceleration), put on by the
// cast of a member with the right to, and taken off when the last war of the guild ends or the member is no longer in that guild
public partial class PlayerEntity
{
    /// <summary>The shared cache: where the waits of the guild skills live, for every channel</summary>
    internal ICacheManager Cache => _cacheManager;

    private bool _guildEffects;
    private uint _guildEffectsOf;

    /// <summary>A war of this player's guild has begun and not ended (any kind)</summary>
    internal bool InGuildWar => Player.GuildId is not null && _pvp.InWar(this);

    /// <summary>Where the guild's skills do not reach: in a match of an arena, in a duel, and in a copy of a map (a dungeon; not the copy of a guild war), from the moment the place in the copy is given, before he arrives. The one place that asks it</summary>
    internal bool OutOfGuildSkills => InMatch || InDuel || CopyPlace is { Map.ForGuildWar: false } ||
                                      Map is Pallasite.Game.World.Map { IsCopy: true, ForGuildWar: false };

    /// <summary>Whether the member can receive the effect: online, alive, and not out of its reach</summary>
    internal bool CanReceiveGuildSkill => !Dead && !LeftTheGame && !Invisible && !OutOfGuildSkills;

    /// <summary>
    /// Puts the effect of skill <paramref name="index"/> on this member for <paramref name="seconds"/>, replacing the one it had. A transformed member
    /// does not get the speeds of Acceleration (the form's speeds are the ones he has; the text of the cast says so); everything else counts, on foot or riding.
    /// </summary>
    internal void GiveGuildSkill(int index, int percent, int seconds)
    {
        if (percent <= 0 || seconds <= 0 || Player.GuildId is not { } guild) return;
        foreach (var apply in GuildSkills.Applies(index))
        {
            if (Form is not null && apply is EApplyType.MOV_SPEED or EApplyType.ATTACK_SPEED) continue;
            AddAffect(GuildSkills.FirstAffect + (uint)index, apply, percent, 0, seconds, 0);
        }

        _guildEffects = true;
        _guildEffectsOf = guild;
    }

    /// <summary>Once a second (<see cref="CheckPartyBonus"/>): the effects end with the war, with the guild, and in a match, a duel or a copy (a copy at once: <c>World.Places</c> ends them)</summary>
    private void LookAtGuildEffects()
    {
        if (Player.GuildId != _guildEffectsOf || !InGuildWar || OutOfGuildSkills)
        {
            EndGuildEffects();
            return;
        }

        if (!_activeAffects.Exists(a => GuildSkills.IsAffect(a.Type))) _guildEffects = false; // all ran out
    }

    internal void EndGuildEffects()
    {
        _guildEffects = false;
        for (var i = _activeAffects.Count - 1; i >= 0; i--)
        {
            if (GuildSkills.IsAffect(_activeAffects[i].Type)) RemoveAffect(_activeAffects[i]);
        }
    }
}
