using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World.Entities;
using static Pallasite.Game.GuildWars.GuildWarManager;

namespace Pallasite.Game.GuildWars;

/// <summary>
/// The wars this process has in memory, and what the parts of <see cref="GuildWarManager"/> share: who is in which guild, what is told to the other
/// cores, and what a declaration, an answer and a start do to the players of this one. Changed on the tick only
/// </summary>
internal sealed class GuildWarBook(ILogger<GuildWarManager> logger, ICacheManager cache, IServiceScopeFactory scopes, GuildOptions options, IWorld world,
    TimeProvider time, Channels.ChannelInfo channel) : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private volatile bool _loaded = true;

    public GuildOptions Options { get; } = options;
    public GuildWarStore Store { get; } = new(scopes);
    public Guid Id { get; } = Guid.NewGuid();
    public CancellationToken Stop => _stop.Token;
    public DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>The wars of the database are in memory (false from the start until the first read works)</summary>
    public bool Loaded { get => _loaded; set => _loaded = value; }

    /// <summary>The wars that are not ended (tick only)</summary>
    public List<War> Wars { get; } = [];

    /// <summary>The pairs that fight: read by every hit; replaced, never changed</summary>
    public (uint A, uint B, long EndsAt)[] Running { get; private set; } = [];

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    private static readonly TimeSpan LeaveAfter = TimeSpan.FromSeconds(10);
    private readonly List<(World.Map Copy, DateTime At)> _leaving = [];

    /// <summary>
    /// A war that is over in any way: out of memory, and its copy of the map closes, which takes everybody on it back. With
    /// <paramref name="fought"/>, after the moment they have to read who won
    /// </summary>
    public bool Remove(War war, bool fought = false)
    {
        if (!Wars.Remove(war)) return false;
        GuildWarFlags.Clear(war);
        if (war.Copy is { } copy)
        {
            if (fought) _leaving.Add((copy, Now + LeaveAfter));
            else copy.Closing = true;
        }

        if (war.Type != 0) RefreshOffers(war);
        return true;
    }

    /// <summary>Once a second: the copies whose time to close came</summary>
    public void CloseLeft()
    {
        for (var i = _leaving.Count - 1; i >= 0; i--)
        {
            if (Now < _leaving[i].At) continue;
            _leaving[i].Copy.Closing = true;
            _leaving.RemoveAt(i);
        }
    }

    /// <summary>The running war on a map that this player may go into now: his guild's, on this process, when he is nowhere that holds him</summary>
    public War? OfferedTo(IPlayerEntity player) =>
        player is PlayerEntity { CopyPlace: null, InMatch: false, InDuel: false, LeftTheGame: false } && player.Player.GuildId is { } guild
            ? Wars.Find(w => w is { Status: GuildWarStatus.OnWar, Over: false, Copy.Closing: false } && w.Has(guild))
            : null;

    /// <summary>The line of the quest page that asks, shown or taken away for the members of both guilds</summary>
    private void RefreshOffers(War war)
    {
        foreach (var member in MembersOf(war.A, war.B)) (member as PlayerEntity)?.SendQuestLetters(Quest.GuildWarQuest.Id);
    }

    /// <summary>
    /// This process is the one to open and cancel the war's copy: it serves the map of its kind, or there is no such map at all (then the war is
    /// cancelled for want of one). With several channels every one has the map, and the first of the list holds the wars: one war, one copy
    /// </summary>
    public bool HostsWarMap(byte type) => MapOf(type).Length == 0 || (channel.IsHost && world.GetMapByName(MapOf(type)) is World.Map);

    /// <summary>The channel the members here go to for a war on a map; null when it is this one</summary>
    public string? OtherWarChannel => channel.IsHost ? null : channel.Host!.Name;

    /// <summary>The map of a war of this kind; empty: there are none</summary>
    public string MapOf(byte type) => type == War.FlagType ? Options.WarFlagMap : Options.WarArenaMap;

    /// <summary>The copy of the war's map, told to the members on this process; false when none can be had</summary>
    public bool OpenCopy(War war)
    {
        if (world is not World.World worlds || MapOf(war.Type).Length == 0 ||
            worlds.MakeCopy(MapOf(war.Type), guildWarCap: Options.WarMapMaxCopies) is not { } copy) return false;
        copy.IdleLimit = TimeSpan.FromHours(Options.WarMapStopHours + 1); // an empty one waits: the war ends it
        war.Copy = copy;
        var seconds = (int)Math.Max(0, Math.Round((war.StartsAt - Now).TotalSeconds));
        foreach (var member in MembersOf(war.A, war.B)) member.SendText(Texts.War.GroundsReady, seconds);
        return true;
    }

    private static readonly TimeSpan NoWinByScoreFor = TimeSpan.FromSeconds(30);

    /// <summary>The score that wins a war on a map is there; only the process that has the copy says so</summary>
    public bool LimitReached(War war) =>
        war is { Copy: not null, Status: GuildWarStatus.OnWar } && Math.Max(war.ScoreA, war.ScoreB) >= (war.Type == War.FlagType ? Options.WarFlagScore : Options.WarArenaKills) &&
        Now >= war.StartsAt + NoWinByScoreFor;

    public void PublishRunning() =>
        Running = Wars.Where(w => w.Status == GuildWarStatus.OnWar && !w.Over).Select(w => (w.A, w.B, w.EndsAt.Ticks)).ToArray();

    /// <summary>A guild with a war that waits to start or runs (nothing else, a declaration does not hold a guild)</summary>
    public bool IsAtWar(uint guild) => Wars.Exists(w => w.Open && w.Has(guild));

    /// <summary>The leader of the guild is in the game, on any process of the realm (an unseen staff member reads as away)</summary>
    public async Task<bool> IsOwnerOnlineAsync(GuildData guild)
    {
        if (world.GetPlayerByPid(guild.OwnerId) is { } here) return here is not PlayerEntity { StaffWatching: true };
        var name = guild.Members.FirstOrDefault(m => m.Id == guild.OwnerId)?.Name;
        return name is not null && await cache.Shared.ExistsAsync(Friends.FriendsManager.KeyOf(name)) > 0;
    }

    public List<IPlayerEntity> MembersOf(params uint[] guilds)
    {
        var result = new List<IPlayerEntity>();
        foreach (var p in world.GetPlayers())
        {
            if (p.Player.GuildId is { } g && Array.IndexOf(guilds, g) >= 0) result.Add(p);
        }

        return result;
    }

    public async Task<GuildData?> GuildAsync(uint id)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildByIdAsync(id, Stop);
    }

    // ---- the other cores ----------------------------------------------------------------------------------------

    public Message Of(MessageKind kind, War war, Action<Message>? more = null)
    {
        var message = new Message
        {
            OwnerCore = Id, Kind = kind, WarId = war.Id, A = war.A, B = war.B, NameA = war.NameA, NameB = war.NameB,
            OwnerA = war.OwnerA, OwnerB = war.OwnerB, DeclaredBy = war.DeclaredBy, Type = war.Type,
            ExpiresAt = war.ExpiresAt, StartsAt = war.StartsAt, EndsAt = war.EndsAt, ScoreA = war.ScoreA, ScoreB = war.ScoreB
        };
        more?.Invoke(message);
        return message;
    }

    public void Announce(Message message) => _ = AnnounceAsync(message);

    public async Task AnnounceAsync(Message message)
    {
        try
        {
            await cache.Shared.PublishAsync(GuildWarManager.Channel, message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "A guild war change was not sent to the other cores ({Kind}, war {WarId})", message.Kind, message.WarId);
        }
    }

    // ---- what a change does here: the war in memory and the players of this core --------------------------------

    /// <summary>The leader of the player's guild as the guild in memory has it now (a leader changed since the war began is the new one)</summary>
    private static bool IsLeaderNow(IPlayerEntity player) => player.Guild is { } guild && guild.OwnerId == player.Player.Id;

    public static void Tell(IPlayerEntity player, War war, GuildWarPhase phase)
    {
        var mine = player.Player.GuildId!.Value;
        player.Connection.Send(new GuildName { Id = war.Other(mine), Name = war.NameOf(war.Other(mine)) });
        player.Connection.Send(new GuildWarState { Guild = mine, Enemy = war.Other(mine), Type = war.Type, Phase = phase });
    }

    public static void SendList(IEnumerable<IPlayerEntity> to, IEnumerable<(uint A, uint B)> pairs, bool end)
    {
        var list = pairs.Select(p => new GuildWarPair { First = p.A, Second = p.B }).ToArray();
        if (list.Length == 0) return;
        foreach (var player in to)
        {
            if (end) player.Connection.Send(new GuildWarEndList { Pairs = list });
            else player.Connection.Send(new GuildWarList { Pairs = list });
        }
    }

    public void NoteDeclared(War war)
    {
        foreach (var member in MembersOf(war.A, war.B))
        {
            var mine = member.Player.GuildId!.Value;
            if (!IsLeaderNow(member)) continue;
            if (mine == war.DeclaredBy)
            {
                member.SendText(Texts.War.Declared, war.NameOf(war.Other(mine)));
                Tell(member, war, GuildWarPhase.SendDeclare);
            }
            else
            {
                member.SendText(Texts.War.Asked, war.NameOf(war.Other(mine)));
                Tell(member, war, GuildWarPhase.ReceiveDeclare);
            }
        }
    }

    public void ApplyAccepted(War war, DateTime starts, DateTime ends)
    {
        if (war.Status != GuildWarStatus.Declared) return;
        (war.Status, war.StartsAt, war.EndsAt) = (GuildWarStatus.Waiting, starts, ends);
        var seconds = (int)Math.Max(0, Math.Round((starts - Now).TotalSeconds));
        foreach (var member in MembersOf(war.A, war.B))
        {
            member.SendText(Texts.War.Accepted, war.NameA, war.NameB, seconds);
            Tell(member, war, GuildWarPhase.WaitStart);
        }
    }

    /// <summary>The war did not happen (run out, cancelled): out of memory, the pair cools down, the leaders (or every member) are told</summary>
    public void ApplyDropped(War war, Text text, bool everyone)
    {
        if (!Remove(war)) return;
        // a war on a map is cancelled for more than a guild that cannot fight, and every member is told
        var onMap = war.Type != 0 && war.Open;
        if (onMap && text == Texts.War.Cancelled) text = Texts.War.MapCancelled;
        if (war.Status == GuildWarStatus.OnWar) PublishRunning();
        foreach (var member in MembersOf(war.A, war.B))
        {
            if (everyone || onMap || IsLeaderNow(member)) member.SendText(text, war.NameA, war.NameB);
            if (onMap) Tell(member, war, GuildWarPhase.End);
        }

        if (war.Status == GuildWarStatus.OnWar) SendList(world.GetPlayers(), [(war.A, war.B)], end: true);
    }

    public void ApplyRefused(War war, uint by)
    {
        if (!Remove(war)) return;
        foreach (var member in MembersOf(war.A, war.B))
        {
            var mine = member.Player.GuildId!.Value;
            if (!IsLeaderNow(member)) continue;
            if (mine == by) member.SendText(Texts.War.Refused, war.NameOf(war.Other(mine)));
            else
            {
                member.SendText(Texts.War.RefusedBy, war.NameOf(by));
                Tell(member, war, GuildWarPhase.Refuse);
            }
        }
    }

    public void ApplyStarted(War war)
    {
        if (war.Status == GuildWarStatus.OnWar || !Wars.Contains(war)) return;
        war.Status = GuildWarStatus.OnWar;
        war.LastFlush = Now;
        PublishRunning();
        foreach (var member in MembersOf(war.A, war.B))
        {
            var enemy = war.NameOf(war.Other(member.Player.GuildId!.Value));
            if (war.Type != 0) member.SendText(Texts.War.StartedMap, enemy);
            else member.SendText(Texts.War.Started, enemy, Math.Max(1, Options.WarSeconds / 60));
            Tell(member, war, GuildWarPhase.OnWar);
        }

        SendList(world.GetPlayers(), [(war.A, war.B)], end: false);
        if (war.Type != 0) RefreshOffers(war);
    }
}
