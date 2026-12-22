namespace Pallasite.Game.Friends;

/// <summary>What a player refuses, as the client's option window sets it (a bit mask, saved with the character)</summary>
[Flags]
public enum BlockMode : byte
{
    None = 0,
    Exchange = 1 << 0,
    PartyInvite = 1 << 1,
    GuildInvite = 1 << 2,
    Whisper = 1 << 3,
    FriendInvite = 1 << 4,
    PartyRequest = 1 << 5,

    /// <summary>Every bit the client knows; a mask with another bit is cut to this</summary>
    All = Exchange | PartyInvite | GuildInvite | Whisper | FriendInvite | PartyRequest
}
