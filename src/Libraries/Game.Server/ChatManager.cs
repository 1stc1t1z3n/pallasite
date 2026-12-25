using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

internal sealed class ChatManager : IChatManager, ILoadable
{
    private readonly IGameServer _gameServer;
    private readonly IRedisStore _cacheManager;

    private struct ChatMessage
    {
        public Guid OwnerCore { get; set; }
        public ChatMessageType Type { get; set; }
        public string Message { get; set; }
    }

    private IRedisSubscriber? _subscriber;
    private Guid _id;

    public ChatManager(ICacheManager cacheManager, IGameServer gameServer)
    {
        ArgumentNullException.ThrowIfNull(cacheManager);
        _gameServer = gameServer;
        _cacheManager = cacheManager.Server;
    }


    public Task LoadAsync(CancellationToken token = default)
    {
        _id = Guid.NewGuid();

        _subscriber = _cacheManager.Subscribe();
        _subscriber.Register<ChatMessage>("chat", OnChatMessage);
        _subscriber.Listen();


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
