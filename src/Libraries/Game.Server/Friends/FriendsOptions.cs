namespace Pallasite.Game.Friends;

/// <summary>The friends list (S2-61): its size and how fast a player may ask for friends</summary>
public class FriendsOptions
{
    /// <summary>Friends one player may have; the list is sent in one packet of 4096 bytes at most (about 150 names)</summary>
    public int MaxFriends { get; set; } = 50;

    /// <summary>Seconds a request waits for an answer; after it the one who asked is told nobody answered</summary>
    public int RequestSeconds { get; set; } = 60;

    /// <summary>Requests one player may send in a minute, to anyone (whatever the answers)</summary>
    public int RequestsPerMinute { get; set; } = 6;

    /// <summary>Requests that may wait for one player's answer at once; the next ones are dropped without a word</summary>
    public int MaxPendingPerTarget { get; set; } = 3;

    /// <summary>Seconds a player counts as online in the shared cache without being renewed (renewed every third of it)</summary>
    public int PresenceSeconds { get; set; } = 60;
}
