using Microsoft.Extensions.Configuration;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Channels;

/// <summary>
/// The channel this process is: its number and name, the numbers of its states, and the names of the keys and topics of the shared cache that
/// belong to it. A realm of one channel writes nothing (the default is channel 1); with several, <c>Game:Channels</c> lists them and each process
/// says which one it is with <c>Hosting:ChannelId</c>. Everything a channel keeps for itself in the cache starts with <c>ch&lt;id&gt;:</c>, so two
/// channels on one cache do not step on each other; what the whole realm shares (accounts, friends, guilds, the shout) is not prefixed.
/// </summary>
public sealed class ChannelInfo
{
    public const int MaxId = 99;

    public ChannelInfo(int id, string name, int maxPlayers, int busyPercent, IReadOnlyList<ChannelEntry>? all = null, bool listed = false,
        int reservedSeconds = 120)
    {
        ReservedSeconds = reservedSeconds;
        Id = id;
        Name = name;
        MaxPlayers = maxPlayers;
        BusyPercent = busyPercent;
        All = all ?? [];
        Listed = listed;
    }

    public int Id { get; }

    public string Name { get; }

    /// <summary>Players at which the channel says it is full</summary>
    public int MaxPlayers { get; }

    /// <summary>Percent of <see cref="MaxPlayers"/> at which the channel says it is busy</summary>
    public int BusyPercent { get; }

    /// <summary>Seconds a place stays for an account that lost its connection while the channel is full</summary>
    public int ReservedSeconds { get; }

    /// <summary>The channels of the realm, as <c>Game:Channels</c> says (empty: one channel, this one)</summary>
    public IReadOnlyList<ChannelEntry> All { get; }

    /// <summary>The list names this channel</summary>
    public bool Listed { get; }

    /// <summary>Channel 1 without a list: what an upgrade does not change</summary>
    public static ChannelInfo Default { get; } = new(1, "game", new ChannelEntry().MaxPlayers, new ChannelEntry().BusyPercent);

    /// <summary>
    /// <c>Hosting:ChannelId</c> says which channel this process is (1 when it says nothing; the old <c>Management:Commands:ChannelId</c> still
    /// counts when the new key is absent). The name, the numbers and the list come from <c>Game:Channels</c>. A start with an id the list does
    /// not have, or a bad one, is refused with the key.
    /// </summary>
    public static ChannelInfo From(IConfiguration configuration, IReadOnlyList<ChannelEntry>? list)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        list ??= [];
        var said = configuration["Hosting:ChannelId"] ?? configuration["Hosting:game:ChannelId"] ?? configuration["Management:Commands:ChannelId"];
        var id = 1;
        if (said is { Length: > 0 } && (!int.TryParse(said, out id) || id is < 1 or > MaxId))
            throw new FatalLoadException($"Hosting:ChannelId is 1 to {MaxId}, not '{said}'");

        var legacyName = configuration["Management:ChannelName"] is { Length: > 0 and <= 32 } name ? name : "game";
        if (list.Count == 0) return new ChannelInfo(id, legacyName, Default.MaxPlayers, Default.BusyPercent);
        var entry = list.FirstOrDefault(e => e.Id == id)
                    ?? throw new FatalLoadException($"Hosting:ChannelId {id} is not in Game:Channels ({string.Join(", ", list.Select(e => e.Id))})");
        return new ChannelInfo(id, entry.Name, entry.MaxPlayers, entry.BusyPercent, list, listed: true, entry.ReservedSeconds);
    }

    /// <summary>The list may give this channel a port: it is the one the process listens on, or the start stops</summary>
    public void Check(int ownPort)
    {
        if (Listed && All.First(e => e.Id == Id) is { Port: > 0 } entry && entry.Port != ownPort)
            throw new FatalLoadException($"Game:Channels says channel {Id} listens on {entry.Port}, and Hosting:Port is {ownPort}");
    }

    /// <summary>The cache key where the core of a map registers for this channel</summary>
    public string MapKey(string map) => $"ch{Id}:maps:{map}";

    public string MapKeys => $"ch{Id}:maps:*";

    /// <summary>The topic where a core tells this channel that it holds a map</summary>
    public string MapsTopic => $"ch{Id}:maps";

    /// <summary>
    /// Channel 1 also keeps the keys and the topic the version before channels used (<c>maps:&lt;map&gt;</c>, <c>maps</c>): a process that was not
    /// upgraded yet reads only those, and an upgraded one finds the maps of a core that registered before the upgrade.
    /// </summary>
    public bool KeepsLegacyKeys => Id == 1;
}
