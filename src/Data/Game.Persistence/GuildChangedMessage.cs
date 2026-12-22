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
}
