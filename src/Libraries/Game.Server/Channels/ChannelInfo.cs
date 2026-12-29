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
        int reservedSeconds = 120, bool legacyKeys = true)
    {
        ReservedSeconds = reservedSeconds;
        _legacyKeys = legacyKeys;
        Id = id;
        Name = name;
        MaxPlayers = maxPlayers;
        BusyPercent = busyPercent;
        All = all ?? [];
        Listed = listed;
    }

    private readonly bool _legacyKeys;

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

    /// <summary>The channel that holds what the realm has one of (the grounds of a guild war): the first of the list</summary>
    public ChannelEntry? Host => All.Count > 1 ? All[0] : null;

    /// <summary>This channel is that one, or the only one</summary>
    public bool IsHost => Host is null || Host.Id == Id;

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

        var legacy = !string.Equals(configuration["Hosting:LegacyMapKeys"], "false", StringComparison.OrdinalIgnoreCase);
        var legacyName = configuration["Management:ChannelName"] is { Length: > 0 and <= 32 } name ? name : "game";
        if (list.Count == 0) return new ChannelInfo(id, legacyName, Default.MaxPlayers, Default.BusyPercent, legacyKeys: legacy);
        var entry = list.FirstOrDefault(e => e.Id == id)
                    ?? throw new FatalLoadException($"Hosting:ChannelId {id} is not in Game:Channels ({string.Join(", ", list.Select(e => e.Id))})");
        return new ChannelInfo(id, entry.Name, entry.MaxPlayers, entry.BusyPercent, list, listed: true, entry.ReservedSeconds, legacy);
    }

    /// <summary>
    /// The port the list gives this channel, 0 when it gives none. It is where the clients come in: of the processes of a channel (several cores
    /// share one <c>Hosting:ChannelId</c>) only one listens on it, so another port is not a mistake of the process
    /// </summary>
    public int EntryPort => Listed ? All.First(e => e.Id == Id).Port : 0;

    /// <summary>The list's entry of this channel (null when there is no list)</summary>
    public ChannelEntry? Entry => Listed ? All.First(e => e.Id == Id) : null;

    /// <summary>This process is the entry of its channel, or the list names no entry port</summary>
    public bool IsEntry(int ownPort) => EntryPort is 0 || EntryPort == ownPort;

    /// <summary>The cache key where the core of a map registers for this channel</summary>
    public string MapKey(string map) => MapKey(Id, map);

    /// <summary>The same key of any channel of the realm</summary>
    internal static string MapKey(int id, string map) => $"ch{id}:maps:{map}";

    public string MapKeys => $"ch{Id}:maps:*";

    /// <summary>The topic where a core tells this channel that it holds a map</summary>
    public string MapsTopic => $"ch{Id}:maps";

    // ponytail: the old keys go in the release after every process of the realm runs this version (a rolling upgrade needs both until then)
    /// <summary>
    /// Channel 1 also keeps the keys and the topic the version before channels used (<c>maps:&lt;map&gt;</c>, <c>maps</c>): a process that was not
    /// upgraded yet reads only those, and an upgraded one finds the maps of a core that registered before the upgrade. <c>Hosting:LegacyMapKeys</c>
    /// <c>false</c> turns it off, once every process of the realm runs this version.
    /// </summary>
    public bool KeepsLegacyKeys => Id == 1 && _legacyKeys;

    /// <summary>The key a process of this channel takes for each map it holds: a second one with the same map is refused at the start</summary>
    public string OwnerKey(string map) => $"ch{Id}:owner:{map}";

    /// <summary>
    /// An address that is the entry of another channel of the list: it is not a core of this one. The port is compared, and the host too when the list
    /// gives an IP (two channels on two machines may use one port number); with a name, the port alone; with no host in the list, the check is not made
    /// </summary>
    public bool BelongsToAnother(string address) =>
        address is not null && All.Any(e => e.Id != Id && !SamePortAsOwnWithAName(e) && IsEntryAddress(e, address, hostRequired: true));

    /// <summary>
    /// A name in the list cannot be compared with the IP a core advertises, so the port is all there is to tell by; if that port is also the own channel's entry port
    /// (two channels on two machines with one port number) there is nothing to tell them apart by, and no check is made
    /// </summary>
    private bool SamePortAsOwnWithAName(ChannelEntry other) =>
        EntryPort > 0 && other.Port == EntryPort && !string.IsNullOrWhiteSpace(other.Host) && !System.Net.IPAddress.TryParse(other.Host, out _);

    /// <summary>The address is the entry of <paramref name="entry"/>: the same port, and the same host when the list says one (<paramref name="hostRequired"/>: no host, no match)</summary>
    internal static bool IsEntryAddress(ChannelEntry entry, string address, bool hostRequired)
    {
        if (entry.Port <= 0 || address.LastIndexOf(':') is not (var at and > 0) || !int.TryParse(address.AsSpan(at + 1), out var port) || port != entry.Port) return false;
        if (string.IsNullOrWhiteSpace(entry.Host)) return !hostRequired;
        // a core registers the address it advertises (an IP): a name in the list is not comparable with it, so the port alone speaks
        if (!System.Net.IPAddress.TryParse(entry.Host, out var host)) return true;
        return System.Net.IPAddress.TryParse(address[..at], out var seen) && seen.Equals(host);
    }

    /// <summary>The list gives more than one channel while the old keys are still on: told at the start, with the option that turns them off</summary>
    public bool WarnsOfOldKeys => All.Count > 1 && KeepsLegacyKeys;
}
