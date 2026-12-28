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

internal sealed class ChatManager : IChatManager, ILoadable
{
    private readonly IGameServer _gameServer;
    private readonly IRedisStore _cacheManager;
    private readonly IRedisStore _realm;
    private readonly SimulationThread? _simulation;

    /// <summary>The most characters of a player's line, the name included: a longer one is cut, and dropped if another process sends it</summary>
    internal const int MaxLineLength = 512;

    /// <summary>A player's line as the others read it, never longer than <see cref="MaxLineLength"/> and never cut inside a character</summary>
    internal static string Line(string name, string text)
    {
        var line = name + " : " + text;
        if (line.Length <= MaxLineLength) return line;
        return line[..(char.IsHighSurrogate(line[MaxLineLength - 1]) ? MaxLineLength - 1 : MaxLineLength)];
    }

    private struct ChatMessage
    {
        public Guid OwnerCore { get; set; }
        public ChatMessageType Type { get; set; }
        public string Message { get; set; }
    }

    private IRedisSubscriber? _subscriber;
    private Guid _id;

    public ChatManager(ICacheManager cacheManager, IGameServer gameServer, SimulationThread? simulation = null)
    {
        ArgumentNullException.ThrowIfNull(cacheManager);
        _gameServer = gameServer;
        _cacheManager = cacheManager.Server;
        _realm = cacheManager.Shared;
        _simulation = simulation;
    }


    public Task LoadAsync(CancellationToken token = default)
    {
        _id = Guid.NewGuid();

        _subscriber = _cacheManager.Subscribe();
        _subscriber.Register<ChatMessage>("chat", OnChatMessage);
        _subscriber.Listen();

        var realm = _realm.Subscribe();
        realm.Register<GuildChatMessage>(GuildChatMessage.Channel, OnGuildMessage);
        realm.Listen();


        return Task.CompletedTask;
    }

    private void OnChatMessage(ChatMessage message)
    {
        if (message.OwnerCore == _id)
        {
            // It's our own message, we don't have to handle it here
            return;
        }

        var chat = new ChatOutcoming
        {
            MessageType = message.Type,
            Vid = 0,
            Empire = EEmpire.SHINSOO, // todo
            Message = message.Message
        };

        // Send message to all connections in the game phase
        _gameServer.ForAllConnections(connection =>
        {
            if (connection.Phase != EPhase.GAME)
            {
                return;
            }

            connection.Send(chat);
        });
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
        foreach (var nearby in entity.NearbyEntities)
        {
            if (nearby is not PlayerEntity p) continue;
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

    public async Task ShoutAsync(string message)
    {
        var chat = new ChatOutcoming
        {
            MessageType = ChatMessageType.SHOUT,
            Vid = 0,
            Empire = EEmpire.SHINSOO, // todo
            Message = message
        };

        // Send message to all connections in the game phase
        _gameServer.ForAllConnections(connection =>
        {
            if (connection.Phase != EPhase.GAME)
            {
                return;
            }

            connection.Send(chat);
        });

        // Broadcast message to all cores
        await _cacheManager.PublishAsync("chat",
            new ChatMessage { Type = ChatMessageType.SHOUT, Message = message, OwnerCore = _id });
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

    private void OnGuildMessage(GuildChatMessage message)
    {
        if (message.OwnerCore == _id || message.Message is not { Length: > 0 and <= MaxLineLength } line) return;

        var clean = PlayerText.Clean(line);
        // who is a member is the world's, so it is read on the tick
        if (_simulation is { IsCurrent: false } simulation) simulation.Posted.Enqueue(() => SendToGuild(message.GuildId, clean));
        else SendToGuild(message.GuildId, clean);
    }

    // no vid, so no bubble shows where the speaker is; the reader's own kingdom, so the client never scrambles the line
    private void SendToGuild(uint guildId, string message) =>
        _gameServer.ForAllConnections(connection =>
        {
            if (connection.Phase == EPhase.GAME && connection is IGameConnection { Player: PlayerEntity member } &&
                member.Player.GuildId == guildId)
            {
                connection.Send(new ChatOutcoming { MessageType = ChatMessageType.GUILD, Vid = 0, Empire = member.Empire, Message = message });
            }
        });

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
