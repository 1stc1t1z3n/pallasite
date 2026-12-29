using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

internal sealed class WhisperHandler : IGamePacketHandler<WhisperIncoming>
{
    private readonly ILogger<WhisperHandler> _logger;
    private readonly IItemManager _itemManager;
    private readonly ISanctionService? _sanctions;
    private readonly TimeProvider _time;
    private readonly WhisperRelay? _relay;

    public WhisperHandler(ILogger<WhisperHandler> logger, IItemManager itemManager, ISanctionService? sanctions = null,
        TimeProvider? time = null, WhisperRelay? relay = null)
    {
        _logger = logger;
        _itemManager = itemManager;
        _sanctions = sanctions;
        _time = time ?? TimeProvider.System;
        _relay = relay;
    }

    public async Task ExecuteAsync(GamePacketContext<WhisperIncoming> ctx, CancellationToken token = default)
    {
        var sender = ctx.Connection.Player;
        if (sender is null) return;
        var counted = sender as PlayerEntity;
        if (counted?.AllowWhisper() == false) return; // the original's PMCounter, its own and not the chat lines'
        if (counted?.IsChatBlocked(withTimeLeft: false) == true) return; // as the original: before it counts
        if (counted is not null && await AccountMute.BlocksAsync(counted, _sanctions, _time, _logger, token)) return; // S2-50

        // case-insensitive, as the original finds players
        var target = sender.Map!.World.GetPlayer(ctx.Packet.NameTo);
        if (target == sender) return; // as the original: nothing, and it does not count
        counted?.Whispered(); // even to a name that is not online, as there
        var message = PlayerText.Clean(ctx.Packet.Message); // #184 review: not for the ones to oneself
        // the server's own word for who is staff, never anything the sender says
        var type = counted?.IsStaff == true ? WhisperType.STAFF : WhisperType.CHAT;

        // one who watches a war does not whisper to anybody on its map
        if (sender is PlayerEntity { WarWatching: true } onlooker && target is PlayerEntity inside && inside.Map == onlooker.Map)
        {
            onlooker.RefuseWatching();
            return;
        }

        // one who watches gets the line, and who does not see him gets the answer of a name that is not in the game
        var watching = target is PlayerEntity { StaffWatching: true } unseen && unseen.IsHiddenFrom(sender) ? unseen : null;
        if (watching is not null && !string.IsNullOrWhiteSpace(message))
            watching.Connection.Send(new WhisperOutcoming { Type = type, NameFrom = sender.Name, Message = message });
        if (target is null || watching is not null)
        {
            // the other processes of the realm are asked; for one who watches here too, so that both answers come the same way
            if (counted is null) return;
            if (_relay is null) WhisperRelay.NotInTheGame(counted, ctx.Packet.NameTo);
            else _relay.Send(counted, ctx.Packet.NameTo, watching is null ? message : "");
            return;
        }

        // the box "refuse whispers" of the options window: said to who asked, as an error from the target (staff get through)
        if (sender is PlayerEntity from && target is PlayerEntity to && to.RefusesFrom(from, Friends.BlockMode.Whisper))
        {
            sender.Connection.Send(new WhisperOutcoming
            {
                Type = WhisperType.ERROR, NameFrom = target.Name, Message = Texts.Chat.WhisperBlocked.Format(sender.Language, target.Name)
            });
            return;
        }

        // The original's text tag check: refused as a whisper error from the target's name
        if (sender is PlayerEntity entity && !await ChatTags.PayAsync(entity, message))
        {
            sender.Connection.Send(new WhisperOutcoming
            {
                Type = WhisperType.ERROR, NameFrom = ctx.Packet.NameTo, Message = ChatTags.Needed(_itemManager, sender.Language)
            });
            return;
        }

        if (string.IsNullOrWhiteSpace(message)) return; // as the original (buflen > 0): nothing to whisper

        // between kingdoms only the letters the reader knows leave the server
        if (sender is PlayerEntity speaker && target is PlayerEntity reader)
            message = KingdomLanguage.Scramble(message, 0, speaker.Empire, KingdomLanguage.ReadableShare(reader.Understands(speaker)));

        target.Connection.Send(new WhisperOutcoming
        {
            Type = type,
            NameFrom = sender.Name,
            Message = message
        });
        _logger.LogDebug("Player sent a message to {Target}", ctx.Packet.NameTo);
    }
}