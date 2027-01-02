using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

/// <summary>A guild line for the members on the other processes, on a topic of its own of the shared cache</summary>
internal sealed class GuildChatMessage
{
    public const string Channel = "chat:guild";

    public Guid OwnerCore { get; set; }
    public uint GuildId { get; set; }
    public string? Message { get; set; }
}

/// <summary>A shout for the players of the speaker's kingdom on the other processes</summary>
internal sealed class ShoutChatMessage
{
    public const string Channel = "chat:shout";

    public Guid OwnerCore { get; set; }
    public EEmpire Kingdom { get; set; }
    public string? Message { get; set; }
}

internal sealed class ChatManager : IChatManager, ILoadable
{
    private readonly IGameServer _gameServer;
    private readonly IRedisStore _realm;
    private readonly SimulationThread? _simulation;
    private readonly RemoteLineLimit _limit;

    /// <summary>The most characters of a player's line, the name included: a longer one is cut, and dropped if another process sends it</summary>
    internal const int MaxLineLength = 512;

    /// <summary>A player's line as the others read it, never longer than <see cref="MaxLineLength"/> and never cut inside a character</summary>
    internal static string Line(string name, string text)
    {
        var line = name + " : " + text;
        if (line.Length <= MaxLineLength) return line;
        return line[..(char.IsHighSurrogate(line[MaxLineLength - 1]) ? MaxLineLength - 1 : MaxLineLength)];
    }

    private Guid _id;

    public ChatManager(ICacheManager cacheManager, IGameServer gameServer, SimulationThread? simulation = null,
        IOptions<GameOptions>? options = null, ILogger<ChatManager>? logger = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(cacheManager);
        _gameServer = gameServer;
        _realm = cacheManager.Shared;
        _simulation = simulation;
        _limit = new RemoteLineLimit(options?.Value.Chat.RemoteLinesPerSecond ?? 0, time ?? TimeProvider.System, logger, "chat lines");
    }

    public Task LoadAsync(CancellationToken token = default)
    {
        _id = Guid.NewGuid();

        var realm = _realm.Subscribe();
        realm.Register<ShoutChatMessage>(ShoutChatMessage.Channel, OnShoutMessage);
        realm.Register<GuildChatMessage>(GuildChatMessage.Channel, OnGuildMessage);
        realm.Listen();

        return Task.CompletedTask;
    }

    /// <summary>A face over the head: a line of normal chat that is its code and nothing else, "(face:1)" to "(face:9)"</summary>
    internal static bool IsFace(string text) =>
        text.Length == 8 && text.StartsWith("(face:", StringComparison.Ordinal) && text[6] is >= '1' and <= '9' && text[7] == ')';

    /// <summary>
    /// The face of <paramref name="speaker"/>, to him and to those in view who see him: the code alone, with no name, so the client plays it
    /// over his vid; for a reader of any kingdom, with the reader's own kingdom in it as a line has, so that no client rewrites it
    /// </summary>
    internal static void Face(PlayerEntity speaker, string code)
    {
        var packet = new ChatOutcoming { MessageType = ChatMessageType.NORMAL, Vid = speaker.Vid, Empire = speaker.Empire, Message = code };
        speaker.Connection.Send(packet);
        ChatOutcoming? foreign = null; // nothing more is built while only his own kingdom is near
        foreach (var nearby in speaker.NearbyEntities)
        {
            if (nearby is not PlayerEntity reader || (speaker.Hidden && !speaker.IsSeenBy(reader))) continue;
            if (reader.Empire == speaker.Empire)
            {
                reader.Connection.Send(packet);
                continue;
            }

            if (foreign?.Empire != reader.Empire)
                foreign = new ChatOutcoming { MessageType = ChatMessageType.NORMAL, Vid = speaker.Vid, Empire = reader.Empire, Message = code };
            reader.Connection.Send(foreign);
        }
    }

    public void Talk(IEntity entity, string message)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var packet = new ChatOutcoming
        {
            MessageType = ChatMessageType.NORMAL, Vid = entity.Vid, Empire = entity.Empire, Message = message
        };

        if (entity is IPlayerEntity player)
        {
            player.Connection.Send(packet);
        }

        // a hidden speaker is read by the ones near, but the line goes without his vid, so no bubble shows where he is (his party sees him: it has it)
        ChatOutcoming? unnamed = null;
        List<(int Level, ChatOutcoming Line)>? foreign = null; // what the readers of other kingdoms get; nothing built while none is near
        foreach (var nearby in entity.NearbyEntities)
        {
            if (nearby is not PlayerEntity p) continue;
            if (entity is PlayerEntity talker && p.Empire != talker.Empire)
            {
                var vid = talker.Hidden && !talker.IsSeenBy(p) ? 0 : talker.Vid;
                p.Connection.Send(ForeignLine(foreign ??= [], talker, p, message, vid));
                continue;
            }

            if (entity is PlayerEntity { Hidden: true } speaker && !speaker.IsSeenBy(p))
            {
                unnamed ??= new ChatOutcoming { MessageType = ChatMessageType.NORMAL, Vid = 0, Empire = entity.Empire, Message = message };
                p.Connection.Send(unnamed);
            }
            else
            {
                p.Connection.Send(packet);
            }
        }
    }

    // one text for each level of the speaker's language among the readers, one packet for each text, kingdom and vid; with the reader's
    // kingdom in it, so that no client changes it again
    private static ChatOutcoming ForeignLine(List<(int Level, ChatOutcoming Line)> made, PlayerEntity speaker, PlayerEntity reader,
        string message, uint vid)
    {
        var level = reader.Understands(speaker);
        string? text = null;
        foreach (var (at, line) in made)
        {
            if (at != level) continue;
            if (line.Empire == reader.Empire && line.Vid == vid) return line;
            text = line.Message;
        }

        text ??= KingdomLanguage.Scramble(message, speaker.Name.Length + " : ".Length, speaker.Empire, KingdomLanguage.ReadableShare(level));
        var built = new ChatOutcoming { MessageType = ChatMessageType.NORMAL, Vid = vid, Empire = reader.Empire, Message = text };
        made.Add((level, built));
        return built;
    }

    public async Task ShoutAsync(IPlayerEntity speaker, string message)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        var kingdom = speaker.Empire;
        SendShout(kingdom, message);
        await _realm.PublishAsync(ShoutChatMessage.Channel,
            new ShoutChatMessage { OwnerCore = _id, Kingdom = kingdom, Message = message });
    }

    /// <summary>A line or a shout of one who watches a war: for those who watch the same war only, with the kingdoms' languages as anywhere</summary>
    internal static void WatcherTalk(PlayerEntity speaker, ChatMessageType type, string message)
    {
        if (speaker.Map is not Pallasite.Game.World.Map copy) return;
        foreach (var reader in copy.Entities.OfType<PlayerEntity>())
        {
            if (!reader.WarWatching) continue;
            var text = reader.Empire == speaker.Empire ? message
                : KingdomLanguage.Scramble(message, speaker.Name.Length + " : ".Length, speaker.Empire, KingdomLanguage.ReadableShare(reader.Understands(speaker)));
            reader.Connection.Send(new ChatOutcoming { MessageType = type, Vid = 0, Empire = reader.Empire, Message = text });
        }
    }

    public void PartyTalk(IPlayerEntity speaker, string message)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        if (speaker is not PlayerEntity { Party: { } party }) return;

        // a party belongs to its channel, and lives in the memory of the process (PartyManager): nothing is told to others
        var line = new ChatOutcoming { MessageType = ChatMessageType.GROUP, Vid = speaker.Vid, Empire = speaker.Empire, Message = message };
        _gameServer.ForAllConnections(connection =>
        {
            if (connection.Phase == EPhase.GAME && connection is IGameConnection { Player: PlayerEntity member } && member.Party == party)
            {
                connection.Send(line);
            }
        });
    }

    public async Task GuildTalkAsync(IPlayerEntity speaker, string message)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        if (speaker.Player.GuildId is not { } guildId) return;

        SendToGuild(guildId, message);
        await _realm.PublishAsync(GuildChatMessage.Channel,
            new GuildChatMessage { OwnerCore = _id, GuildId = guildId, Message = message });
    }

    private void OnShoutMessage(ShoutChatMessage message)
    {
        if (message.OwnerCore == _id || message.Kingdom is < EEmpire.SHINSOO or > EEmpire.JINNO) return;
        Receive(message.Message, line => SendShout(message.Kingdom, line));
    }

    private void OnGuildMessage(GuildChatMessage message)
    {
        if (message.OwnerCore != _id) Receive(message.Message, line => SendToGuild(message.GuildId, line));
    }

    /// <summary>A line of another process: its length, the limit of each second, cleaned, and given on the tick</summary>
    private void Receive(string? message, Action<string> send)
    {
        if (message is not { Length: > 0 and <= MaxLineLength } || !_limit.Take()) return;

        var clean = PlayerText.Clean(message);
        // who reads it is the world's, so it is read on the tick
        if (_simulation is { IsCurrent: false } simulation) simulation.Posted.Enqueue(() => send(clean));
        else send(clean);
    }

    // a shout is its kingdom's; staff read every kingdom's
    private void SendShout(EEmpire kingdom, string message) =>
        SendAsTheReadersKingdom(ChatMessageType.SHOUT, message, reader => reader.Empire == kingdom || reader.StaffRank > 0);

    private void SendToGuild(uint guildId, string message) =>
        SendAsTheReadersKingdom(ChatMessageType.GUILD, message, reader => reader.Player.GuildId == guildId);

    // no vid, so no bubble shows where the speaker is; the reader's own kingdom, so the client never scrambles the line
    private void SendAsTheReadersKingdom(ChatMessageType type, string message, Func<PlayerEntity, bool> reads)
    {
        var lines = new ChatOutcoming?[(int)EEmpire.JINNO + 1]; // one for each kingdom, not one for each reader
        _gameServer.ForAllConnections(connection =>
        {
            if (connection.Phase == EPhase.GAME && connection is IGameConnection { Player: PlayerEntity reader } && reads(reader))
            {
                connection.Send(lines[(int)reader.Empire] ??=
                    new ChatOutcoming { MessageType = type, Vid = 0, Empire = reader.Empire, Message = message });
            }
        });
    }

    public Task NoticeAsync(string message, bool big = false)
    {
        var chat = new ChatOutcoming
        {
            MessageType = big ? ChatMessageType.BIG_NOTICE : ChatMessageType.NOTICE,
            Vid = 0,
            Empire = 0,
            Message = message
        };

        _gameServer.ForAllConnections(connection =>
        {
            if (connection.Phase == EPhase.GAME)
            {
                connection.Send(chat);
            }
        });

        return Task.CompletedTask;
    }
}
