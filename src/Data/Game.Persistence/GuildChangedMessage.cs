namespace Pallasite.Game.Persistence;

/// <summary>
/// What is published on <see cref="Channel"/> when something changed for the members of a guild: every process refreshes the ones that are online
/// from the database. Published by the game's guild sync and by the login server (the erasure of an account moves a leadership).
/// </summary>
public sealed class GuildChangedMessage
{
    public const string Channel = "guild:changed";

    /// <summary>The core that published it (it has refreshed its own members); empty for a process that is not a core</summary>
    public Guid OwnerCore { get; set; }

    public uint GuildId { get; set; }

    /// <summary>The member to refresh; 0 for every member of the guild</summary>
    public uint PlayerId { get; set; }

    /// <summary>The name of the guild the member was expelled from, to tell the player; <c>null</c> for any other change</summary>
    public string? ExpelledFrom { get; set; }

    /// <summary>A guild skill was cast: the members of the guild on the other processes get it too; <c>null</c> for any other change</summary>
    public GuildSkillCast? Cast { get; set; }

    /// <summary>The new level of the member <see cref="PlayerId"/>: the others only get the line, nothing is read again; <c>null</c> for any other change</summary>
    public byte? Level { get; set; }
}

/// <summary>
/// A cast of a guild skill, for the other processes. It says who cast what and when, never what it gives: each process reads the level, and the
/// caster's right to cast, from the database
/// </summary>
public sealed class GuildSkillCast
{
    /// <summary>0 to 5, the place of the skill in the guild's levels</summary>
    public int Index { get; set; }

    /// <summary>The character id of the caster</summary>
    public uint CasterId { get; set; }

    /// <summary>The seconds the caster's party role adds</summary>
    public int MoreSeconds { get; set; }

    /// <summary>When it was cast: a message that comes late gives only what is left</summary>
    public DateTimeOffset At { get; set; }
}
