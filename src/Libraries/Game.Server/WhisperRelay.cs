using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.Friends;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

internal enum WhisperStep : byte
{
    /// <summary>Is he there, and does he take it? No text goes with it</summary>
    Question,

    /// <summary>The text, for the process that said he takes it</summary>
    Line,

    /// <summary>The text for a staff member who watches, whom nobody answers for. The sender was told already</summary>
    Unseen,
}

/// <summary>A whisper for the process its receiver is on, on a topic of its own of the shared cache</summary>
internal sealed class WhisperMessage
{
    public const string Channel = "chat:whisper";

    public Guid OwnerCore { get; set; }

    /// <summary>The process it is for; null: whichever has him</summary>
    public Guid? ToCore { get; set; }

    public long Id { get; set; }

    /// <summary>Of a line: the question it follows, which was counted on the limit for both</summary>
    public long QuestionId { get; set; }

    public WhisperStep Step { get; set; }
    public string? From { get; set; }
    public EEmpire Kingdom { get; set; }

    /// <summary>The sender is in a permission group: the receiver's process reads which, and gives him nothing for this alone</summary>
    public bool Staff { get; set; }

    public string? To { get; set; }
    public string? Text { get; set; }
}

internal enum WhisperReply : byte
{
    /// <summary>To a question: he is there and takes it. To a line: he has it</summary>
    Takes,

    /// <summary>His box refuses whispers</summary>
    Refuses,

    /// <summary>For this sender he is not in the game</summary>
    Absent,

    /// <summary>His process has too many whispers of the others in this second: it was not looked at</summary>
    HeldBack,
}

/// <summary>What the receiver's process answers to a question or a line</summary>
internal sealed class WhisperAnswer
{
    public const string Channel = "chat:whisper-answer";

    public Guid OwnerCore { get; set; }
    public Guid ToCore { get; set; }
    public long Id { get; set; }
    public WhisperReply Reply { get; set; }

    /// <summary>His name as it is written</summary>
    public string? Name { get; set; }

    /// <summary>How well he reads the sender's kingdom (<see cref="PlayerEntity.Reads"/>)</summary>
    public int Level { get; set; }
}

/// <summary>
/// Whispers to a name that is not on this process (docs/design/social/whispers.md). The sender's process asks, whoever has the name answers, and the
/// text goes to that process only. Nothing of it is awaited by the packet handler, so the sender's next packets do not wait.
/// </summary>
internal sealed class WhisperRelay : ILoadable
{
    /// <summary>How long an answer is waited for; after it he is not in the game</summary>
    internal static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(2);

    /// <summary>Whispers of one sender that may be on their way at once; they go one after the other</summary>
    private const int MostOnTheWay = 8;

    private readonly Guid _id = Guid.NewGuid();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<WhisperAnswer>> _waiting = new();
    private readonly IRedisStore _realm;
    private readonly IWorld _world;
    private readonly IItemManager _items;
    private readonly IServiceScopeFactory _scopes;
    private readonly SimulationThread _simulation;
    private readonly ILogger<WhisperRelay> _logger;
    private readonly TimeProvider _time;
    private readonly RemoteLineLimit _limit;
    private readonly bool _kingdomLanguages;
    private long _lastId;

    // the questions answered with "he takes it", so that their lines do not count again: two sets that take turns, so none stays for long
    private readonly Lock _countedLock = new();
    private HashSet<(Guid, long)> _counted = [], _countedBefore = [];
    private long _countedSince;

    public WhisperRelay(ICacheManager cache, IWorld world, IItemManager items, IServiceScopeFactory scopes, SimulationThread simulation,
        IOptions<GameOptions> options, ILogger<WhisperRelay> logger, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(options);
        _realm = cache.Shared;
        _world = world;
        _items = items;
        _scopes = scopes;
        _simulation = simulation;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _limit = new RemoteLineLimit(options.Value.Chat.RemoteLinesPerSecond, _time, logger, "whispers");
        _kingdomLanguages = options.Value.Chat.KingdomLanguages;
    }

    public Task LoadAsync(CancellationToken token = default)
    {
        var realm = _realm.Subscribe();
        realm.Register<WhisperMessage>(WhisperMessage.Channel, OnMessage);
        realm.Register<WhisperAnswer>(WhisperAnswer.Channel, OnAnswer);
        realm.Listen();
        return Task.CompletedTask;
    }

    // ---- the sender's process -------------------------------------------------------------------------------

    /// <summary>Tick. The whisper goes after the ones before it of the same sender; he gets the answer when it is known</summary>
    public void Send(PlayerEntity from, string to, string text)
    {
        if (from.WhispersOnTheWay >= MostOnTheWay)
        {
            NotSent(from, to);
            return;
        }

        if (text.Length > ChatManager.MaxLineLength) text = text[..ChatManager.MaxLineLength];
        from.WhispersOnTheWay++;
        from.LastWhisper = AfterAsync(from.LastWhisper, from, to, text);
    }

    private async Task AfterAsync(Task before, PlayerEntity from, string to, string text)
    {
#pragma warning disable VSTHRD003 // our own task, begun on the tick as this one is; the rest runs on the tick too
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
#pragma warning restore VSTHRD003
        try
        {
            await DeliverAsync(from, to, text);
        }
#pragma warning disable CA1031 // the cache is away: whatever it throws, the sender reads one line
        catch (Exception e)
#pragma warning restore CA1031
        {
            _logger.LogWarning(e, "A whisper could not go to the other processes");
            NotSent(from, to);
        }
        finally
        {
            from.WhispersOnTheWay--;
        }
    }

    private async Task DeliverAsync(PlayerEntity from, string to, string text)
    {
        // no key for a staff member who watches: only staff may know of him, so only they ask without one
        var asks = from.StaffRank > 0 || await _realm.ExistsAsync(FriendsManager.KeyOf(to)) > 0;
        var answer = asks ? await AskAsync(from, to, WhisperStep.Question, null, "") : null;
        if (Gone(from)) return;
        if (answer is null or { Reply: WhisperReply.Absent })
        {
            NotInTheGame(from, to);
            if (!string.IsNullOrWhiteSpace(text)) await SendUnseenAsync(from, to, text);
            return;
        }

        var name = to.Equals(answer.Name, StringComparison.OrdinalIgnoreCase) ? answer.Name : to;
        if (answer.Reply != WhisperReply.Takes)
        {
            Tell(from, name, answer);
            return;
        }

        var paying = ChatTags.PayAsync(from, text);
        await from.RunHandlerAsync(nameof(WhisperIncoming), paying); // a warp waits for the item he pays with
        if (!await paying)
        {
            Say(from, WhisperType.ERROR, to, ChatTags.Needed(_items, from.Language));
            return;
        }

        if (string.IsNullOrWhiteSpace(text)) return;
        var level = !_kingdomLanguages || from.IsReadByAll ? KingdomLanguage.Full : answer.Level;
        text = KingdomLanguage.Scramble(text, 0, from.Empire, KingdomLanguage.ReadableShare(level));

        // to that process only: if he left it meanwhile he is not in the game, and nobody reads it twice
        Tell(from, name, await AskAsync(from, to, WhisperStep.Line, answer, text));
    }

    /// <summary>What the sender reads for an answer; nothing when he takes it, "not in the game" when there is none</summary>
    private static void Tell(PlayerEntity from, string name, WhisperAnswer? answer)
    {
        switch (answer?.Reply)
        {
            case WhisperReply.Takes: break;
            case WhisperReply.Refuses:
                Say(from, WhisperType.ERROR, name, Texts.Chat.WhisperBlocked.Format(from.Language, name));
                break;
            case WhisperReply.HeldBack: NotSent(from, name); break;
            default: NotInTheGame(from, name); break;
        }
    }

    private async Task SendUnseenAsync(PlayerEntity from, string to, string text)
    {
        try
        {
            await _realm.PublishAsync(WhisperMessage.Channel, Message(from, to, WhisperStep.Unseen, null, text));
        }
#pragma warning disable CA1031 // the sender has his answer: not a second one
        catch (Exception e)
#pragma warning restore CA1031
        {
            _logger.LogWarning(e, "A whisper could not go to the other processes");
        }
    }

    /// <summary>The first answer, or null when none comes in <see cref="AnswerWait"/></summary>
    private async Task<WhisperAnswer?> AskAsync(PlayerEntity from, string to, WhisperStep step, WhisperAnswer? question, string text)
    {
        var message = Message(from, to, step, question, text);
        var answer = new TaskCompletionSource<WhisperAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[message.Id] = answer;
        try
        {
            // how many processes heard it, this one too: with no other there is nobody to wait for
            if (await _realm.PublishAsync(WhisperMessage.Channel, message) <= 1) return null;
            try
            {
                return await answer.Task.WaitAsync(AnswerWait, _time);
            }
            catch (TimeoutException)
            {
                return null;
            }
        }
        finally
        {
            _waiting.TryRemove(message.Id, out _);
        }
    }

    private WhisperMessage Message(PlayerEntity from, string to, WhisperStep step, WhisperAnswer? question, string text) => new()
    {
        OwnerCore = _id, ToCore = question?.OwnerCore, Id = Interlocked.Increment(ref _lastId), QuestionId = question?.Id ?? 0, Step = step,
        From = from.Name, Kingdom = from.Empire, Staff = from.StaffRank > 0, To = to, Text = text
    };

    private void OnAnswer(WhisperAnswer answer)
    {
        if (answer.ToCore == _id && _waiting.TryGetValue(answer.Id, out var waiting)) waiting.TrySetResult(answer);
    }

    private static bool Gone(PlayerEntity player) => player.LeftTheGame || player.WarpTo is not null;

    private static void Say(PlayerEntity to, WhisperType type, string name, string text)
    {
        if (!Gone(to)) to.Connection.Send(new WhisperOutcoming { Type = type, NameFrom = name, Message = text });
    }

    internal static void NotInTheGame(PlayerEntity from, string to) => Say(from, WhisperType.UNKNOWN_RECIPIENT, to, "");

    private static void NotSent(PlayerEntity from, string to) => Say(from, WhisperType.ERROR, to, Texts.Chat.WhisperNotSent.Format(from.Language, to));

    // ---- the receiver's process -----------------------------------------------------------------------------

    private void OnMessage(WhisperMessage message)
    {
        if (message.OwnerCore == _id || (message.ToCore is { } core && core != _id)) return;
        if (message is not { From.Length: > 0 and <= 24, To.Length: > 0 and <= 24, Text.Length: <= ChatManager.MaxLineLength }) return;
        if (_world.GetPlayer(message.To) is not PlayerEntity to)
        {
            if (message.Step == WhisperStep.Line) Reply(message, WhisperReply.Absent); // left since the question
            return;
        }

        if (!(message.Step == WhisperStep.Line && WasCounted(message)) && !_limit.Take())
        {
            // over the limit nobody reads his rank: who watches stays nobody
            if (to.StaffWatching) AnswerAsNobody(message);
            else if (message.Step != WhisperStep.Unseen) Reply(message, WhisperReply.HeldBack);
            return;
        }

        // only for a name that is here: which groups the sender is in, off the tick
        if (message.Staff) _ = Task.Run(() => ReadTheSenderAsync(message));
        else OnTheTick(() => Judge(message, 0, false));
    }

    private bool WasCounted(WhisperMessage line)
    {
        var key = (line.OwnerCore, line.QuestionId);
        lock (_countedLock) return _counted.Remove(key) || _countedBefore.Remove(key);
    }

    private void Count(WhisperMessage question)
    {
        lock (_countedLock)
        {
            var now = _time.GetTimestamp();
            if (_time.GetElapsedTime(_countedSince, now) >= 5 * AnswerWait)
            {
                (_counted, _countedBefore) = (_countedBefore, _counted);
                _counted.Clear();
                _countedSince = now;
            }

            _counted.Add((question.OwnerCore, question.Id));
        }
    }

    private void OnTheTick(Action work)
    {
        if (_simulation.IsCurrent) work();
        else _simulation.Posted.Enqueue(work);
    }

    /// <summary>The rank and the rights of the sender are what this process reads in the database, never what the message says</summary>
    private async Task ReadTheSenderAsync(WhisperMessage message)
    {
        Guid[] groups = [];
        var staff = false;
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            if (await scope.ServiceProvider.GetRequiredService<IFriendRepository>().FindCharacterAsync(message.From!) is { } sender)
            {
                groups = [.. await scope.ServiceProvider.GetRequiredService<ICommandPermissionRepository>().GetGroupsForPlayerAsync(sender.Id)];
                var commands = scope.ServiceProvider.GetRequiredService<ICommandManager>();
                staff = groups.Any(x => x == PermGroup.OperatorGroup || commands.HavePerm(x, PlayerEntity.StaffPermission));
            }
        }
#pragma warning disable CA1031 // without the database he is a player like the others
        catch (Exception e)
#pragma warning restore CA1031
        {
            _logger.LogWarning(e, "The groups of a whisper's sender could not be read");
            groups = [];
        }

        OnTheTick(() => Judge(message, PlayerEntity.RankOf(groups), staff));
    }

    /// <summary>Tick. The receiver's own answers: he watches unseen, he refuses, or he takes it</summary>
    private void Judge(WhisperMessage message, int rank, bool staff)
    {
        if (_world.GetPlayer(message.To!) is not PlayerEntity to || Gone(to))
        {
            if (message.Step == WhisperStep.Line) Reply(message, WhisperReply.Absent);
            return;
        }

        var unseen = to.WatchesUnseenBy(rank);
        var refuses = !unseen && to.Blocks(BlockMode.Whisper) && !staff;
        if (message.Step == WhisperStep.Line && !refuses || message.Step == WhisperStep.Unseen && unseen)
        {
            var text = PlayerText.Clean(message.Text!);
            if (string.IsNullOrWhiteSpace(text)) return;
            Say(to, staff ? WhisperType.STAFF : WhisperType.CHAT, PlayerText.Clean(message.From!), text);
        }

        if (message.Step == WhisperStep.Unseen) return;
        if (unseen)
        {
            AnswerAsNobody(message);
            return;
        }

        if (message.Step == WhisperStep.Question && !refuses) Count(message);
        Reply(message, refuses ? WhisperReply.Refuses : WhisperReply.Takes, to.Name, to.Reads(message.Kingdom));
    }

    /// <summary>
    /// He is here and this sender may not know: the answer comes when it would come for a name that nobody has. A player asks only when there is a
    /// key, and without one he is answered at once; staff ask every process and wait for one that does not answer
    /// </summary>
    private void AnswerAsNobody(WhisperMessage message)
    {
        if (message.Step == WhisperStep.Line || message.Step == WhisperStep.Question && !message.Staff) Reply(message, WhisperReply.Absent);
    }

    private void Reply(WhisperMessage message, WhisperReply reply, string? name = null, int level = 0) => _ = AnswerAsync(new WhisperAnswer
    {
        OwnerCore = _id, ToCore = message.OwnerCore, Id = message.Id, Reply = reply, Name = name, Level = level
    });

    private async Task AnswerAsync(WhisperAnswer answer)
    {
        try
        {
            await _realm.PublishAsync(WhisperAnswer.Channel, answer);
        }
#pragma warning disable CA1031 // the one who asked waits no longer than AnswerWait
        catch (Exception e)
#pragma warning restore CA1031
        {
            _logger.LogWarning(e, "The answer to a whisper could not go to the other process");
        }
    }
}
