using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.Core.Event;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Friends;
using Pallasite.Core.Networking;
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
/// the client's question, unless the player blocks friend requests, the list is full, too many wait already, the
/// asker asked that player not long ago and was not answered, or the character is not online. In those cases nothing
/// comes back, and the one who asked reads the same "no answer" as for a request nobody answered. Only a name that
/// belongs to no character is said so.
/// </para>
/// <para>
/// A request lives in the shared cache too (<c>friends:req:{asker}:{target}</c>, with the time the request lasts): the
/// answer consumes it, so an answer that comes after the request expired, or was withdrawn because the asker left,
/// changes nothing. The pace of a player's requests is counted there as well, by character, so a new login or another
/// core does not start it again.
/// </para>
/// <para>
/// Presence is shown only while both players list each other. Removing is one-sided, as in the original: the one who
/// was removed still has the other on the list, but sees it offline from then on and hears nothing of it.
/// </para>
/// </summary>
internal sealed class FriendsManager(ILogger<FriendsManager> logger, ICacheManager cache, IServiceScopeFactory scopes,
    IOptions<GameOptions> options, IWorld? world = null, SimulationThread? simulation = null, TimeProvider? time = null,
    EventSystem? events = null)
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

        /// <summary>A request to one who is not shown as in the game: never delivered, only answered when his list is not read</summary>
        public bool Offline { get; set; }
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
        Refused,

        /// <summary>FromId removed ToId from the list: ToId stops seeing FromId online</summary>
        Removed,

        /// <summary>The list of ToId is not read: the request of FromId was not delivered</summary>
        NotRead,

        /// <summary>FromId changed its name, FromName being the old one: it leaves every list</summary>
        Renamed
    }

    private sealed class Member(IPlayerEntity player)
    {
        public IPlayerEntity Player { get; } = player;
        public List<FriendEntry> Friends { get; set; } = [];
        public string PresenceKey { get; set; } = "";

        /// <summary>A staff member who watches: offline to his friends</summary>
        public bool Unseen { get; set; }

        /// <summary>The last announcement of this member (online or offline): the next one begins after it</summary>
        public Task Told { get; set; } = Task.CompletedTask;

        /// <summary>The ids of the players who asked this one and wait for the answer, and until when</summary>
        public Dictionary<uint, (string Name, DateTimeOffset Until)> Incoming { get; } = new();

        /// <summary>The ids this one asked and waits for, and until when</summary>
        public Dictionary<uint, (string Name, DateTimeOffset Until)> Outgoing { get; } = new();
    }

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly FriendsOptions _options = options.Value.Friends;
    private readonly Guid _id = Guid.NewGuid();
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<uint, Member> _members = new(); // the players of this core, by character id (tick only)
    private readonly Dictionary<uint, List<Member>> _watchers = new(); // friend id -> who listens for it (tick only)
    private readonly Dictionary<uint, Task> _entering = new(); // whose list is still being read, by character id (tick only)
    private readonly Dictionary<uint, IPlayerEntity> _unread = new(); // whose list could not be read: nothing of theirs is done (tick only)
    private readonly ReadRetry? _retry = events is null ? null : new(events);

    internal int FailedReadsCounted => _retry?.Counted ?? 0;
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

    /// <summary>The key of the shared cache that is there while a player of this name is in the game, on any process (none for an unseen staff member)</summary>
    internal static string KeyOf(string name) => OnlinePrefix + name.ToLowerInvariant();

    private static string RequestKey(uint asker, uint target) => $"friends:req:{asker}:{target}";

    private static string CooldownKey(uint asker, uint target) => $"friends:cool:{asker}:{target}";

    private static string PaceKey(uint asker) => $"friends:pace:{asker}";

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
        // what is asked of him or by him meanwhile waits for this: on a slow database it would be dropped without a word
        var entry = JoinAsync(player, member);
        _entering[me.Id] = entry;
        try
        {
            if (!await entry) return;
        }
        finally
        {
            if (_entering.GetValueOrDefault(me.Id) == entry) _entering.Remove(me.Id);
        }

        member.Told = PresentAsync(member, me.Id, me.Name);
        await member.Told;
    }

    /// <summary>
    /// Done when the read of this character's list is over, however it ended (<see cref="EnterAsync"/> passes its failure on to be logged);
    /// at once for one who is not entering. Then <see cref="_unread"/> says whether it is there. Tick
    /// </summary>
    private async Task EnteredAsync(uint id)
    {
        if (!_entering.TryGetValue(id, out var entry)) return;
#pragma warning disable VSTHRD003 // our own task, begun on the tick as this one is
        await ((Task)entry).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
#pragma warning restore VSTHRD003
    }

    /// <summary>Who watches unseen is answered for as one who is not in the game: nothing waits for him and nothing says he is here</summary>
    private bool Hidden(uint id, IPlayerEntity from) => World?.GetPlayerByPid(id) is { } there && there != from && Unseen(there, from);

    /// <summary><c>true</c> and one line to the player when the list of one of the two could not be read</summary>
    private bool NotRead(IPlayerEntity told, uint id)
    {
        if (!_unread.ContainsKey(id) || Hidden(id, told)) return false;
        told.SendText(Texts.Friends.NotReadYet);
        return true;
    }

    /// <summary>Reads the list and takes the player in; <c>false</c> when there is nothing to tell the friends</summary>
    private async Task<bool> JoinAsync(IPlayerEntity player, Member member)
    {
        var me = player.Player;
        try
        {
            FriendEntry[] friends;
            MessengerFriend[] states;
            await using var scope = scopes.CreateAsyncScope();
            friends = await scope.ServiceProvider.GetRequiredService<IFriendRepository>().GetAsync(me.Id);
            states = new MessengerFriend[friends.Length];
            for (var i = 0; i < friends.Length; i++)
            {
                // only a friend who lists this player back is shown online
                var online = friends[i].Mutual && (World?.GetPlayerByPid(friends[i].Id) is { } here && !Unseen(here, player) ||
                                                   await cache.Shared.ExistsAsync(KeyOf(friends[i].Name)) > 0);
                states[i] = new MessengerFriend { Name = friends[i].Name, State = online ? MessengerState.Online : MessengerState.None };
            }

            // back on the tick: the player may have left meanwhile
            if (_members.TryGetValue(me.Id, out var other) && other.Player != player) Forget(other); // a second entry replaces it
            if (player is Pallasite.Game.World.Entities.PlayerEntity { LeftTheGame: true }) return false;

            _unread.Remove(me.Id);
            _retry?.Done(player);
            member.Friends = [.. friends];
            _members[me.Id] = member;
            foreach (var friend in friends)
            {
                if (friend.Mutual) Watch(friend.Id, member);
            }

            player.Connection.Send(new MessengerList { Friends = states });
            if (me.BlockMode != 0) player.SendChatCommand("setblockmode " + me.BlockMode); // the options window shows it

            if (player is Pallasite.Game.World.Entities.PlayerEntity { StaffWatching: true })
            {
                member.Unseen = true; // came by a warp while watching: he stays offline to his friends
                return false;
            }

            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // not an empty list: nothing is done with it until a read succeeds. Logged once, not at every try
            if (player is Pallasite.Game.World.Entities.PlayerEntity { LeftTheGame: true }) return false;
            if (_unread.GetValueOrDefault(me.Id) != player)
            {
                logger.LogWarning(e, "The friends of {Player} could not be read; tried again while he is in the game", me.Name);
            }

            if (_members.TryGetValue(me.Id, out var before)) Forget(before); // one that got as far as being taken in too
            _unread[me.Id] = player;
            _retry?.Again(player, () => _unread.GetValueOrDefault(me.Id) == player ? EnterAsync(player) : Task.CompletedTask);
            return false;
        }
    }

    private static bool Unseen(IPlayerEntity player, IPlayerEntity by) =>
        player is Pallasite.Game.World.Entities.PlayerEntity { StaffWatching: true } unseen && unseen.IsHiddenFrom(by);

    private async Task PresentAsync(Member member, uint id, string name)
    {
        await cache.Shared.SetAsync(member.PresenceKey, PresenceValue(id), TimeSpan.FromSeconds(_options.PresenceSeconds));
        await AnnounceAsync(MessageKind.Online, id, name);
    }

    /// <summary>A staff member began or ended watching: to his friends a logout or a login. Tick</summary>
    internal void SetUnseen(IPlayerEntity player, bool unseen)
    {
        var me = player.Player;
        if (!_members.TryGetValue(me.Id, out var member) || member.Player != player) return;
        member.Unseen = unseen;
        uint[] asked = [.. member.Outgoing.Keys];
        Tell(member, unseen ? () => LeftAsync(member, me.Id, me.Name, asked) : () => PresentAsync(member, me.Id, me.Name));
    }

    /// <summary>The player left this core (a logout, a lost connection or a warp to another core). Tick.</summary>
    public void Leave(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var me = player.Player;
        if (_unread.GetValueOrDefault(me.Id) == player) _unread.Remove(me.Id);
        if (!_members.TryGetValue(me.Id, out var member) || member.Player != player) return;
        Forget(member);
        if (member.Unseen) return; // offline to everybody already: no second logout
        uint[] asked = [.. member.Outgoing.Keys];
        Tell(member, () => LeftAsync(member, me.Id, me.Name, asked));
    }

    /// <summary>After the one before, also when that one failed: a quick on and off is heard in the order it happened. Tick</summary>
    private static void Tell(Member member, Func<Task> next) => member.Told = AfterAsync(member.Told, next);

    private static async Task AfterAsync(Task before, Func<Task> next)
    {
#pragma warning disable VSTHRD003 // our own task, begun on the tick as this one is
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
#pragma warning restore VSTHRD003
        await next();
    }

    private void Forget(Member member)
    {
        _members.Remove(member.Player.Player.Id);
        foreach (var friend in member.Friends) Unwatch(friend.Id, member);
    }

    private async Task LeftAsync(Member member, uint id, string name, uint[] asked)
    {
        try
        {
            // the requests that wait for an answer are withdrawn: an answer that comes later changes nothing
            foreach (var target in asked) await cache.Shared.DelAsync(RequestKey(id, target));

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

    /// <summary>A character got a new name (the database already has no friendship of it)</summary>
    public Task RenamedAsync(uint id, string oldName) => SendAsync(new Message { Kind = MessageKind.Renamed, FromId = id, FromName = oldName });

    /// <summary>Tells this core's players at once, and the other cores through the channel</summary>
    private async Task SendAsync(Message message)
    {
        message.OwnerCore = _id;
        OnTheTick(() => Apply(message));
        await cache.Shared.PublishAsync(Channel, message);
    }

    private Task AnnounceAsync(MessageKind kind, uint id, string name) =>
        SendAsync(new Message { Kind = kind, FromId = id, FromName = name });

    private async Task RenewLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, _options.PresenceSeconds / 3.0)), _time);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                Member[] mine = [];
                var done = new TaskCompletionSource();
                OnTheTick(() =>
                {
                    mine = [.. _members.Values.Where(m => !m.Unseen)];
                    done.SetResult();
                });
                await done.Task;
                try
                {
                    var last = TimeSpan.FromSeconds(_options.PresenceSeconds);
                    foreach (var member in mine)
                    {
                        if (await cache.Shared.ExpireIfEqualsAsync(member.PresenceKey, PresenceValue(member.Player.Player.Id), last) > 0) continue;

                        // the key is gone (a cache that started again): written again, unless another core has it, after what he told before,
                        // and only while he is here and seen
                        OnTheTick(() =>
                        {
                            var id = member.Player.Player.Id;
                            if (member.Unseen || !_members.TryGetValue(id, out var now) || now != member) return;
                            Tell(member, async () => await cache.Shared.SetIfAbsentAsync(member.PresenceKey, PresenceValue(id), last));
                        });
                    }
                }
#pragma warning disable CA1031 // the cache is away: the next round tries again
                catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
                {
                    logger.LogWarning(e, "Who is online could not be renewed in the cache");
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
        // for one who is still entering: applied once his list is here
        var to = message.Kind switch
        {
            MessageKind.Request or MessageKind.Removed => message.ToId,
            MessageKind.Accepted or MessageKind.Refused or MessageKind.NotRead => message.FromId,
            _ => 0u
        };
        if (_entering.TryGetValue(to, out var entry) && !entry.IsCompleted)
        {
            _ = ApplyAfterAsync(to, message);
            return;
        }

        switch (message.Kind)
        {
            case MessageKind.Online or MessageKind.Offline:
                // the watchers are the players who list the friend and are listed back
                if (!_watchers.TryGetValue(message.FromId, out var watchers)) return;
                foreach (var watcher in watchers.ToArray())
                {
                    if (message.Kind == MessageKind.Online) watcher.Player.Connection.Send(new MessengerLogin { Name = message.FromName });
                    else if (message.OwnerCore == _id) watcher.Player.Connection.Send(new MessengerLogout { Name = message.FromName });
                    else _ = LogoutIfGoneAsync(watcher, message.FromName);
                }

                break;
            case MessageKind.Request:
                if (_members.TryGetValue(message.ToId, out var target))
                {
                    if (!message.Offline) Ask(target, message.FromId, message.FromName);
                }
                // who watches unseen stays as one who is not in the game: no answer
                else if (_unread.TryGetValue(message.ToId, out var unread) &&
                         unread is not Pallasite.Game.World.Entities.PlayerEntity { StaffWatching: true })
                {
                    _ = SayNotReadAsync(message);
                }

                break;
            case MessageKind.NotRead:
                // the asking is undone, so that the next one is delivered
                if (_members.TryGetValue(message.FromId, out var waiting) && waiting.Outgoing.Remove(message.ToId))
                {
                    waiting.Player.SendText(Texts.Friends.NotReadYet);
                }

                break;
            case MessageKind.Accepted:
                if (_members.TryGetValue(message.FromId, out var asker)) Befriended(asker, message.ToId, message.ToName);
                break;
            case MessageKind.Refused:
                if (_members.TryGetValue(message.FromId, out var refused) && refused.Outgoing.Remove(message.ToId))
                {
                    refused.Player.SendText(Texts.Friends.Refused, message.ToName);
                }

                break;
            case MessageKind.Removed:
                if (_members.TryGetValue(message.ToId, out var removed)) NoLongerListed(removed, message.FromId, message.FromName);
                break;
            case MessageKind.Renamed:
                // ponytail: a list still being read at this moment was read after the delete, or keeps the entry until the next login
                foreach (var member in _members.Values)
                {
                    if (member.Friends.RemoveAll(f => f.Id == message.FromId) == 0) continue;
                    Unwatch(message.FromId, member);
                    member.Player.Connection.Send(new MessengerLogout { Name = message.FromName });
                }

                break;
        }
    }

    /// <summary>A request that found its list not read: forgotten in the shared cache, and the asker's core is told. Nobody awaits it</summary>
    private async Task SayNotReadAsync(Message request)
    {
        try
        {
            await cache.Shared.DelAsync(RequestKey(request.FromId, request.ToId));
            await cache.Shared.DelAsync(CooldownKey(request.FromId, request.ToId));
            await SendAsync(new Message
            {
                Kind = MessageKind.NotRead, FromId = request.FromId, FromName = request.FromName, ToId = request.ToId, ToName = request.ToName
            });
        }
#pragma warning disable CA1031 // nobody else would see it
        catch (Exception e)
#pragma warning restore CA1031
        {
            logger.LogError(e, "The request of {From} could not be answered", request.FromName);
        }
    }

    /// <summary>
    /// Nobody awaits it, so a failure is logged here. To one whose list could not be read it does nothing but answer a request
    /// (<see cref="SayNotReadAsync"/>): his next read has what was written.
    /// </summary>
    private async Task ApplyAfterAsync(uint to, Message message)
    {
        try
        {
            await EnteredAsync(to);
            Apply(message);
        }
#pragma warning disable CA1031 // nobody else would see it
        catch (Exception e)
#pragma warning restore CA1031
        {
            logger.LogError(e, "A friends notice of kind {Kind} from {From} could not be applied", message.Kind, message.FromName);
        }
    }

    /// <summary>The friend took this player off its list: it stays on this one, shown offline, with no notices from now on</summary>
    private void NoLongerListed(Member member, uint friendId, string friendName)
    {
        var at = member.Friends.FindIndex(f => f.Id == friendId);
        if (at < 0 || !member.Friends[at].Mutual) return;
        member.Friends[at] = member.Friends[at] with { Mutual = false };
        Unwatch(friendId, member);
        member.Player.Connection.Send(new MessengerLogout { Name = friendName });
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
            if (entity is IPlayerEntity { } other && other.Vid == vid && !other.IsHiddenFrom(from)) return AskByNameAsync(from, other.Name);
        }

        return Task.CompletedTask; // not in view: a packet that names a vid nobody sees does nothing
    }

    public async Task AskByNameAsync(IPlayerEntity from, string name)
    {
        ArgumentNullException.ThrowIfNull(from);
        await EnteredAsync(from.Player.Id);
        if (NotRead(from, from.Player.Id)) return;
        if (!_members.TryGetValue(from.Player.Id, out var asker) || string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (name.Equals(from.Name, StringComparison.OrdinalIgnoreCase))
        {
            from.SendText(Texts.Friends.Self);
            return;
        }

        // the pace is the asker's, by character and in the shared cache: every ask counts, whatever follows, and a new
        // login or another core does not start it again
        if (await CountWindow.CountAsync(cache.Shared, PaceKey(from.Player.Id), TimeSpan.FromMinutes(1), _time.GetUtcNow()) > _options.RequestsPerMinute)
        {
            from.SendText(Texts.Friends.TooFast);
            return;
        }

        if (asker.Friends.Count >= _options.MaxFriends)
        {
            from.SendText(Texts.Friends.Full, _options.MaxFriends);
            return;
        }

        // who the name is, and whether that player is online (here, or on another core)
        var found = World?.GetPlayer(name) is { } named && !Unseen(named, from) ? named : null;
        uint targetId;
        string targetName;
        var online = true;
        if (found is not null)
        {
            (targetId, targetName) = (found.Player.Id, found.Name);
        }
        else
        {
            var value = await cache.Shared.GetAsync<string>(KeyOf(name));
            var colon = value?.LastIndexOf(':') ?? -1;
            if (value is not null && colon >= 0 && uint.TryParse(value.AsSpan(colon + 1), out targetId))
            {
                targetName = name;
            }
            else
            {
                online = false;
                FriendEntry? character = null;
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    character = await scope.ServiceProvider.GetRequiredService<IFriendRepository>().FindCharacterAsync(name);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogWarning(e, "The character {Name} could not be looked up", name);
                }

                if (character is not { } known)
                {
                    from.SendText(Texts.Friends.Unknown, name); // the only thing said: no character has this name
                    return;
                }

                (targetId, targetName) = (known.Id, known.Name);
            }
        }

        if (!Hidden(targetId, from)) await EnteredAsync(targetId);

        // back on the tick: the asker may have left meanwhile
        if (!_members.TryGetValue(from.Player.Id, out var current) || current != asker) return;
        if (NotRead(from, targetId)) return;
        var now = _time.GetUtcNow();
        if (targetId == from.Player.Id) return;
        if (asker.Friends.Any(f => f.Id == targetId && f.Mutual))
        {
            from.SendText(Texts.Friends.Already, targetName);
            return;
        }

        if (asker.Outgoing.TryGetValue(targetId, out var pending) && pending.Until > now)
        {
            from.SendText(Texts.Friends.RequestPending, targetName);
            return;
        }

        // the other player still lists this one (this one removed it): the friendship is made again, no question
        if (await ListedByAsync(targetId, from.Player.Id))
        {
            await RestoreAsync(from, asker, targetId, targetName, online);
            return;
        }

        var until = now.AddSeconds(_options.RequestSeconds);
        asker.Outgoing[targetId] = (targetName, until);
        from.SendText(Texts.Friends.RequestSent, targetName); // the same whatever the other one does with it
        _ = ExpireAsync(asker, targetId, until);

        // delivered only to a player who is online and was not asked by this one a moment ago without an answer
        var cooldown = CooldownKey(from.Player.Id, targetId);
        if (!online)
        {
            // one whose list could not be read is not shown as in the game: his core, if there is one, answers
            await cache.Shared.PublishAsync(Channel, new Message
            {
                OwnerCore = _id, Kind = MessageKind.Request, FromId = from.Player.Id, FromName = from.Name, ToId = targetId,
                ToName = targetName, Offline = true
            });
            return;
        }

        if (await cache.Shared.ExistsAsync(cooldown) > 0) return;
        await cache.Shared.SetAsync(cooldown, "1", TimeSpan.FromSeconds(_options.RepeatSeconds));
        await cache.Shared.SetAsync(RequestKey(from.Player.Id, targetId), "1", TimeSpan.FromSeconds(_options.RequestSeconds));

        var message = new Message
        {
            OwnerCore = _id, Kind = MessageKind.Request, FromId = from.Player.Id, FromName = from.Name, ToId = targetId,
            ToName = targetName
        };
        OnTheTick(() => Apply(message));
        await cache.Shared.PublishAsync(Channel, message);
    }

    private async Task<bool> ListedByAsync(uint owner, uint friend)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IFriendRepository>().ListsAsync(owner, friend);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "A friendship of {Player} could not be read", owner);
            return false;
        }
    }

    /// <summary>The asked player already lists the asker: the missing row is written and both are told, with presence between them again</summary>
    private async Task RestoreAsync(IPlayerEntity from, Member asker, uint targetId, string targetName, bool online)
    {
        bool saved;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            saved = await scope.ServiceProvider.GetRequiredService<IFriendRepository>()
                .AddAsync(from.Player.Id, targetId, _options.MaxFriends);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "A friendship of {Player} could not be saved", from.Name);
            saved = false;
        }

        if (!saved)
        {
            from.SendText(Texts.Friends.NotSaved);
            return;
        }

        if (!_members.TryGetValue(from.Player.Id, out var current) || current != asker) return;
        Befriended(asker, targetId, targetName, online);
        await TellAsync(MessageKind.Accepted, targetId, targetName, from);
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
        if (blocked || target.Friends.Count >= _options.MaxFriends || target.Friends.Any(f => f.Id == fromId && f.Mutual) ||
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
            if (_members.TryGetValue(asker.Player.Player.Id, out var m) && m == asker) asker.Player.SendText(Texts.Friends.NoAnswer, pending.Name);
        });
    }

    /// <summary>The answer of the player who was asked (the client's chat command)</summary>
    public async Task AnswerAsync(IPlayerEntity target, bool accept, string askerName)
    {
        ArgumentNullException.ThrowIfNull(target);
        await EnteredAsync(target.Player.Id);
        if (NotRead(target, target.Player.Id)) return;
        if (!_members.TryGetValue(target.Player.Id, out var member)) return;
        var now = _time.GetUtcNow();
        var entry = member.Incoming.FirstOrDefault(x => x.Value.Name.Equals(askerName, StringComparison.OrdinalIgnoreCase));
        if (entry.Value.Name is null || entry.Value.Until <= now)
        {
            if (entry.Value.Name is not null) member.Incoming.Remove(entry.Key);
            target.SendText(Texts.Friends.NoRequest);
            return;
        }

        var askerId = entry.Key;
        if (!Hidden(askerId, target)) await EnteredAsync(askerId); // he may be entering again (a warp)
        if (!_members.TryGetValue(target.Player.Id, out var still) || still != member || NotRead(target, askerId)) return;
        var name = entry.Value.Name;
        member.Incoming.Remove(askerId); // one answer for one request

        // the request has to be there still: one that expired, or that the asker withdrew by leaving, is not answered.
        // Deleting it is the answer's turn: two answers (two windows) make one friendship
        if (await cache.Shared.DelAsync(RequestKey(askerId, target.Player.Id)) == 0)
        {
            target.SendText(Texts.Friends.NoRequest);
            return;
        }

        await cache.Shared.DelAsync(CooldownKey(askerId, target.Player.Id)); // answered: asking again is allowed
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
            target.SendText(Texts.Friends.NotSaved);
            return;
        }

        if (!saved)
        {
            target.SendText(Texts.Friends.NotSaved);
            return;
        }

        var online = World?.GetPlayerByPid(askerId) is { } asker && !Unseen(asker, target) || await cache.Shared.ExistsAsync(KeyOf(name)) > 0;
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

    /// <summary>Tick. The friend is on the list of this player, listed back: told to the client, and heard from now on</summary>
    private void Befriended(Member member, uint friendId, string friendName, bool online = true)
    {
        member.Outgoing.Remove(friendId);
        var at = member.Friends.FindIndex(f => f.Id == friendId);
        if (at >= 0 && member.Friends[at].Mutual) return;
        if (at >= 0) member.Friends[at] = new FriendEntry(friendId, friendName, true);
        else member.Friends.Add(new FriendEntry(friendId, friendName, true));
        Watch(friendId, member);
        if (online) member.Player.Connection.Send(new MessengerLogin { Name = friendName });
        else member.Player.Connection.Send(new MessengerLogout { Name = friendName });
        member.Player.SendText(Texts.Friends.Added, friendName);
    }

    /// <summary>The player removed a friend: from this list only, as in the original. The friend is told nothing but stops seeing this player online</summary>
    public async Task RemoveAsync(IPlayerEntity player, string name)
    {
        ArgumentNullException.ThrowIfNull(player);
        await EnteredAsync(player.Player.Id);
        if (NotRead(player, player.Player.Id)) return;
        if (!_members.TryGetValue(player.Player.Id, out var member)) return;
        var friend = member.Friends.FirstOrDefault(f => f.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (friend.Name is null) return;
        if (!Hidden(friend.Id, player)) await EnteredAsync(friend.Id);
        if (!_members.TryGetValue(player.Player.Id, out var still) || still != member || NotRead(player, friend.Id)) return;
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

        await SendAsync(new Message { Kind = MessageKind.Removed, FromId = player.Player.Id, FromName = player.Name, ToId = friend.Id });
    }
}
