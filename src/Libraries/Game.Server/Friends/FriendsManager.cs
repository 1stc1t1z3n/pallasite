using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Friends;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.Friends;

/// <summary>
/// The friends list (S2-61), one per core: who is online, the requests that wait for an answer and the notices of
/// friends coming and going. Everything of a player is changed on the tick; what comes from another core (a message of
/// the shared cache) is posted to the tick first, and the database is only reached off it (the awaits come back to the
/// tick). Who is online is a key of the shared cache (<c>friends:online:{name}</c>, renewed while the player plays) and
/// the messages of the channel <c>friends</c>; no query of the tick asks for either.
/// <para>
/// A request is one asking, one answering: the one who asks is told it was sent whatever follows; the other one gets
/// the client's question, unless the player blocks friend requests, the list is full, or too many wait already. In
/// those cases nothing comes back, and the one who asked reads the same "no answer" as for a request nobody answered.
/// </para>
/// </summary>
internal sealed class FriendsManager(ILogger<FriendsManager> logger, ICacheManager cache, IServiceScopeFactory scopes,
    IOptions<GameOptions> options, IWorld? world = null, SimulationThread? simulation = null, TimeProvider? time = null)
    : ILoadable, IDisposable
{
    private const string Channel = "friends";
    private const string OnlinePrefix = "friends:online:";

    /// <summary>What goes between cores. A class with properties: the shared cache turns it into text and back.</summary>
    public sealed class Message
    {
        public Guid OwnerCore { get; set; }
        public MessageKind Kind { get; set; }
        public uint FromId { get; set; }
        public string FromName { get; set; } = "";
        public uint ToId { get; set; }
        public string ToName { get; set; } = "";
    }

    public enum MessageKind
    {
        /// <summary>FromId (FromName) came online</summary>
        Online,

        /// <summary>FromId (FromName) went offline</summary>
        Offline,

        /// <summary>FromId asks ToId for friendship</summary>
        Request,

        /// <summary>ToId accepted the request of FromId: the friendship is saved</summary>
        Accepted,

        /// <summary>ToId refused the request of FromId</summary>
        Refused
    }

    private sealed class Member(IPlayerEntity player)
    {
        public IPlayerEntity Player { get; } = player;
        public List<FriendEntry> Friends { get; set; } = [];
        public string PresenceKey { get; set; } = "";

        /// <summary>The ids of the players who asked this one and wait for the answer, and until when</summary>
        public Dictionary<uint, (string Name, DateTimeOffset Until)> Incoming { get; } = new();

        /// <summary>The ids this one asked and waits for, and until when</summary>
        public Dictionary<uint, (string Name, DateTimeOffset Until)> Outgoing { get; } = new();

        public DateTimeOffset RateStart { get; set; }
        public int RateCount { get; set; }
    }

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly FriendsOptions _options = options.Value.Friends;
    private readonly Guid _id = Guid.NewGuid();
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<uint, Member> _members = new(); // the players of this core, by character id (tick only)
    private readonly Dictionary<uint, List<Member>> _watchers = new(); // friend id -> who listens for it (tick only)
    private Task _renew = Task.CompletedTask;

    /// <summary>Where the players of this core are looked up</summary>
    private IWorld? World { get; } = world;

    public Task LoadAsync(CancellationToken token = default)
    {
        var subscriber = cache.Shared.Subscribe();
        subscriber.Register<Message>(Channel, OnMessage);
        subscriber.Listen();
        _renew = RenewLoopAsync(_stop.Token);
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    private static string KeyOf(string name) => OnlinePrefix + name.ToLowerInvariant();

    private string PresenceValue(uint id) => $"{_id:N}:{id}";

    private void OnTheTick(Action work)
    {
        if (simulation is { } sim && !sim.IsCurrent) sim.Posted.Enqueue(work);
        else work();
    }

    // ---- entering and leaving -------------------------------------------------------------------------------

    /// <summary>
    /// The player entered the world of this core: the list goes to the client with who is online, the player starts
    /// to hear about the friends and the friends about the player. Tick; the work after the awaits comes back to it.
    /// </summary>
    public async Task EnterAsync(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var me = player.Player;
        var member = new Member(player) { PresenceKey = KeyOf(me.Name) };
        FriendEntry[] friends;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            friends = await scope.ServiceProvider.GetRequiredService<IFriendRepository>().GetAsync(me.Id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The friends of {Player} could not be loaded: an empty list", me.Name);
            friends = [];
        }

        var states = new MessengerFriend[friends.Length];
        for (var i = 0; i < friends.Length; i++)
        {
            var online = World?.GetPlayerById(friends[i].Id) is not null ||
                         await cache.Shared.ExistsAsync(KeyOf(friends[i].Name)) > 0;
            states[i] = new MessengerFriend { Name = friends[i].Name, State = online ? MessengerState.Online : MessengerState.None };
        }

        // back on the tick: the player may have left meanwhile
        if (_members.TryGetValue(me.Id, out var other) && other.Player != player) Forget(other); // a second entry replaces it
        if (player is Pallasite.Game.World.Entities.PlayerEntity { LeftTheGame: true }) return;

        member.Friends = [.. friends];
        _members[me.Id] = member;
        foreach (var friend in friends) Watch(friend.Id, member);
        player.Connection.Send(new MessengerList { Friends = states });
        if (me.BlockMode != 0) player.SendChatCommand("setblockmode " + me.BlockMode); // the options window shows it

        await cache.Shared.SetAsync(member.PresenceKey, PresenceValue(me.Id), TimeSpan.FromSeconds(_options.PresenceSeconds));
        await AnnounceAsync(MessageKind.Online, me.Id, me.Name);
    }

    /// <summary>The player left this core (a logout, a lost connection or a warp to another core). Tick.</summary>
    public void Leave(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var me = player.Player;
        if (!_members.TryGetValue(me.Id, out var member) || member.Player != player) return;
        Forget(member);
        _ = LeftAsync(member, me.Id, me.Name);
    }

    private void Forget(Member member)
    {
        _members.Remove(member.Player.Player.Id);
        foreach (var friend in member.Friends) Unwatch(friend.Id, member);
    }

    private async Task LeftAsync(Member member, uint id, string name)
    {
        try
        {
            // only while the key is this core's: a warp to another core may have set its own already
            await cache.Shared.DelIfEqualsAsync(member.PresenceKey, PresenceValue(id));
            await AnnounceAsync(MessageKind.Offline, id, name);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The logout of {Player} could not be announced to the friends", name);
        }
    }

    private void Watch(uint friendId, Member member)
    {
        if (!_watchers.TryGetValue(friendId, out var list)) _watchers[friendId] = list = [];
        if (!list.Contains(member)) list.Add(member);
    }

    private void Unwatch(uint friendId, Member member)
    {
        if (!_watchers.TryGetValue(friendId, out var list)) return;
        list.Remove(member);
        if (list.Count == 0) _watchers.Remove(friendId);
    }

    /// <summary>Tells this core's watchers at once, and the other cores through the channel</summary>
    private async Task AnnounceAsync(MessageKind kind, uint id, string name)
    {
        var message = new Message { OwnerCore = _id, Kind = kind, FromId = id, FromName = name };
        OnTheTick(() => Apply(message));
        await cache.Shared.PublishAsync(Channel, message);
    }

    private async Task RenewLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, _options.PresenceSeconds / 3.0)), _time);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                (string Key, string Value)[] mine = [];
                var done = new TaskCompletionSource();
                OnTheTick(() =>
                {
                    mine = [.. _members.Values.Select(m => (m.PresenceKey, PresenceValue(m.Player.Player.Id)))];
                    done.SetResult();
                });
                await done.Task;
                foreach (var (key, value) in mine)
                {
                    await cache.Shared.ExpireIfEqualsAsync(key, value, TimeSpan.FromSeconds(_options.PresenceSeconds));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    // ---- messages from the other cores ----------------------------------------------------------------------

    private void OnMessage(Message message)
    {
        if (message.OwnerCore == _id) return; // this core did it already
        OnTheTick(() => Apply(message));
    }

    /// <summary>Tick. What a message does here: only the players of this core it concerns are touched</summary>
    private void Apply(Message message)
    {
        switch (message.Kind)
        {
            case MessageKind.Online or MessageKind.Offline:
                if (!_watchers.TryGetValue(message.FromId, out var watchers)) return;
                foreach (var watcher in watchers.ToArray())
                {
                    if (message.Kind == MessageKind.Online) watcher.Player.Connection.Send(new MessengerLogin { Name = message.FromName });
                    else if (message.OwnerCore == _id) watcher.Player.Connection.Send(new MessengerLogout { Name = message.FromName });
                    else _ = LogoutIfGoneAsync(watcher, message.FromName);
                }

                break;
            case MessageKind.Request:
                if (_members.TryGetValue(message.ToId, out var target)) Ask(target, message.FromId, message.FromName);
                break;
            case MessageKind.Accepted:
                if (_members.TryGetValue(message.FromId, out var asker)) Befriended(asker, message.ToId, message.ToName);
                break;
            case MessageKind.Refused:
                if (_members.TryGetValue(message.FromId, out var refused) && refused.Outgoing.Remove(message.ToId))
                {
                    refused.Player.SendText(Texts.FriendsRefused, message.ToName);
                }

                break;
        }
    }

    /// <summary>An offline notice from another core counts only if the friend did not come back meanwhile (a warp between cores)</summary>
    private async Task LogoutIfGoneAsync(Member watcher, string name)
    {
        if (await cache.Shared.ExistsAsync(KeyOf(name)) > 0) return;
        OnTheTick(() => watcher.Player.Connection.Send(new MessengerLogout { Name = name }));
    }

    // ---- asking, answering, removing ------------------------------------------------------------------------

    /// <summary>The player asks a player in view (the client's "add friend" on a character)</summary>
    public Task AskByVidAsync(IPlayerEntity from, uint vid)
    {
        ArgumentNullException.ThrowIfNull(from);
        foreach (var entity in from.NearbyEntities)
        {
            if (entity is IPlayerEntity { } other && other.Vid == vid) return AskByNameAsync(from, other.Name);
        }

        return Task.CompletedTask; // not in view: a packet that names a vid nobody sees does nothing
    }

    public async Task AskByNameAsync(IPlayerEntity from, string name)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (!_members.TryGetValue(from.Player.Id, out var asker) || string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        var now = _time.GetUtcNow();
        if (name.Equals(from.Name, StringComparison.OrdinalIgnoreCase))
        {
            from.SendText(Texts.FriendsSelf);
            return;
        }

        // the pace is the asker's: every ask counts, whatever follows
        if (now - asker.RateStart >= TimeSpan.FromMinutes(1))
        {
            asker.RateStart = now;
            asker.RateCount = 0;
        }

        if (++asker.RateCount > _options.RequestsPerMinute)
        {
            from.SendText(Texts.FriendsTooFast);
            return;
        }

        if (asker.Friends.Count >= _options.MaxFriends)
        {
            from.SendText(Texts.FriendsFull, _options.MaxFriends);
            return;
        }

        var found = World?.GetPlayer(name);
        uint targetId;
        string targetName;
        if (found is not null)
        {
            (targetId, targetName) = (found.Player.Id, found.Name);
        }
        else
        {
            var value = await cache.Shared.GetAsync<string>(KeyOf(name));
            var colon = value?.LastIndexOf(':') ?? -1;
            if (value is null || colon < 0 || !uint.TryParse(value.AsSpan(colon + 1), out targetId))
            {
                from.SendText(Texts.FriendsNotOnline, name);
                return;
            }

            targetName = name;
        }

        if (targetId == from.Player.Id) return;
        if (asker.Friends.Any(f => f.Id == targetId))
        {
            from.SendText(Texts.FriendsAlready, targetName);
            return;
        }

        if (asker.Outgoing.TryGetValue(targetId, out var pending) && pending.Until > now)
        {
            from.SendText(Texts.FriendsRequestPending, targetName);
            return;
        }

        var until = now.AddSeconds(_options.RequestSeconds);
        asker.Outgoing[targetId] = (targetName, until);
        from.SendText(Texts.FriendsRequestSent, targetName); // the same whatever the other one does with it
        _ = ExpireAsync(asker, targetId, until);

        var message = new Message
        {
            OwnerCore = _id, Kind = MessageKind.Request, FromId = from.Player.Id, FromName = from.Name, ToId = targetId,
            ToName = targetName
        };
        if (_members.TryGetValue(targetId, out var local)) Ask(local, from.Player.Id, from.Name);
        else await cache.Shared.PublishAsync(Channel, message);
    }

    /// <summary>Tick. The request reaches its player: the client's question, or nothing</summary>
    private void Ask(Member target, uint fromId, string fromName)
    {
        var now = _time.GetUtcNow();
        foreach (var gone in target.Incoming.Where(x => x.Value.Until <= now).Select(x => x.Key).ToArray())
        {
            target.Incoming.Remove(gone);
        }

        var blocked = ((BlockMode)target.Player.Player.BlockMode & BlockMode.FriendInvite) != 0;
        if (blocked || target.Friends.Count >= _options.MaxFriends || target.Friends.Any(f => f.Id == fromId) ||
            target.Incoming.ContainsKey(fromId) || target.Incoming.Count >= _options.MaxPendingPerTarget)
        {
            return;
        }

        target.Incoming[fromId] = (fromName, now.AddSeconds(_options.RequestSeconds));
        target.Player.SendChatCommand("messenger_auth " + fromName);
    }

    private async Task ExpireAsync(Member asker, uint targetId, DateTimeOffset until)
    {
        await Task.Delay(until - _time.GetUtcNow(), _time, _stop.Token).ConfigureAwait(false);
        OnTheTick(() =>
        {
            // still the same request (an answer takes it out, a new one has another end)
            if (!asker.Outgoing.TryGetValue(targetId, out var pending) || pending.Until != until) return;
            asker.Outgoing.Remove(targetId);
            if (_members.TryGetValue(asker.Player.Player.Id, out var m) && m == asker) asker.Player.SendText(Texts.FriendsNoAnswer, pending.Name);
        });
    }

    /// <summary>The answer of the player who was asked (the client's chat command)</summary>
    public async Task AnswerAsync(IPlayerEntity target, bool accept, string askerName)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!_members.TryGetValue(target.Player.Id, out var member)) return;
        var now = _time.GetUtcNow();
        var entry = member.Incoming.FirstOrDefault(x => x.Value.Name.Equals(askerName, StringComparison.OrdinalIgnoreCase));
        if (entry.Value.Name is null || entry.Value.Until <= now)
        {
            if (entry.Value.Name is not null) member.Incoming.Remove(entry.Key);
            target.SendText(Texts.FriendsNoRequest);
            return;
        }

        var askerId = entry.Key;
        var name = entry.Value.Name;
        member.Incoming.Remove(askerId); // one answer for one request
        if (!accept)
        {
            await TellAsync(MessageKind.Refused, askerId, name, target);
            return;
        }

        bool saved;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            saved = await scope.ServiceProvider.GetRequiredService<IFriendRepository>()
                .AddAsync(target.Player.Id, askerId, _options.MaxFriends);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "A friendship of {Player} could not be saved", target.Name);
            target.SendText(Texts.FriendsNotSaved);
            return;
        }

        if (!saved)
        {
            target.SendText(Texts.FriendsNotSaved);
            return;
        }

        var online = World?.GetPlayerById(askerId) is not null || await cache.Shared.ExistsAsync(KeyOf(name)) > 0;
        if (!_members.TryGetValue(target.Player.Id, out var again) || again != member) return; // left meanwhile
        Befriended(member, askerId, name, online);
        await TellAsync(MessageKind.Accepted, askerId, name, target);
    }

    /// <summary>The answer goes to the one who asked: at once if it is in this core, else through the channel</summary>
    private async Task TellAsync(MessageKind kind, uint askerId, string askerName, IPlayerEntity answerer)
    {
        var message = new Message
        {
            OwnerCore = _id, Kind = kind, FromId = askerId, FromName = askerName, ToId = answerer.Player.Id,
            ToName = answerer.Name
        };
        OnTheTick(() =>
        {
            if (_members.ContainsKey(askerId)) Apply(message);
        });
        await cache.Shared.PublishAsync(Channel, message);
    }

    /// <summary>Tick. The friend is on the list of this player: told to the client, and heard from now on</summary>
    private void Befriended(Member member, uint friendId, string friendName, bool online = true)
    {
        member.Outgoing.Remove(friendId);
        if (member.Friends.Any(f => f.Id == friendId)) return;
        member.Friends.Add(new FriendEntry(friendId, friendName));
        Watch(friendId, member);
        if (online) member.Player.Connection.Send(new MessengerLogin { Name = friendName });
        else member.Player.Connection.Send(new MessengerLogout { Name = friendName });
        member.Player.SendText(Texts.FriendsAdded, friendName);
    }

    /// <summary>The player removed a friend: from this list only, as in the original</summary>
    public async Task RemoveAsync(IPlayerEntity player, string name)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!_members.TryGetValue(player.Player.Id, out var member)) return;
        var friend = member.Friends.FirstOrDefault(f => f.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (friend.Name is null) return;
        member.Friends.Remove(friend);
        Unwatch(friend.Id, member);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IFriendRepository>().RemoveAsync(player.Player.Id, friend.Id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "A friend of {Player} could not be removed", player.Name);
        }
    }
}
