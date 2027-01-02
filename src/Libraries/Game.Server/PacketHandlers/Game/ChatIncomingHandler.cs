using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ChatIncomingHandler : IGamePacketHandler<ChatIncoming>
{
    private readonly ICommandManager _commandManager;
    private readonly IChatManager _chatManager;
    private readonly ILogger<ChatIncomingHandler> _logger;
    private readonly IItemManager _itemManager;
    private readonly ISanctionService? _sanctions;
    private readonly TimeProvider _time;

    public ChatIncomingHandler(ICommandManager commandManager, IChatManager chatManager,
        ILogger<ChatIncomingHandler> logger, IItemManager itemManager, ISanctionService? sanctions = null,
        TimeProvider? time = null)
    {
        _commandManager = commandManager;
        _chatManager = chatManager;
        _logger = logger;
        _itemManager = itemManager;
        _sanctions = sanctions;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The original's text tag check, after the commands: colour needs a link, a link a prism</summary>
    private async Task<bool> PaidAsync(IPlayerEntity player, string text)
    {
        if (player is not PlayerEntity entity || await ChatTags.PayAsync(entity, text)) return true;

        player.SendChatInfo(ChatTags.Needed(_itemManager, player.Language));
        return false;
    }

    /// <summary>A line of a staff member who watches: the storage's own lines, the staff commands and the ones that leave or tidy, no other</summary>
    private async Task WatcherLineAsync(PlayerEntity watcher, GamePacketContext<ChatIncoming> ctx, string text)
    {
        if (ctx.Packet.MessageType != ChatMessageType.NORMAL || !text.StartsWith('/'))
        {
            watcher.RefuseWatching();
            return;
        }

        if (!watcher.AllowCommand()) return;
        if (watcher.WarWatching)
        {
            if (_commandManager.CommandOfEveryPlayer(text) is "war_leave" or "observer_exit" or "logout" or "quit" or "phase_select" or "language")
                await _commandManager.HandleAsync(ctx.Connection, text);
            else watcher.RefuseWatching();
            return;
        }

        if (await watcher.Storage.HandleLineAsync(watcher, text)) return;
        if (_commandManager.CommandOfEveryPlayer(text) is { } name && name is not ("logout" or "quit" or "phase_select" or "language" or "sort_bag" or "channel"))
        {
            watcher.RefuseWatching();
            return;
        }

        await _commandManager.HandleAsync(ctx.Connection, text);
    }

    public async Task ExecuteAsync(GamePacketContext<ChatIncoming> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is null)
        {
            _logger.LogCritical("Player is not set on connection. This must never happen");
            ctx.Connection.Close();
            return;
        }

        var text = PlayerText.Clean(ctx.Packet.Message);
        // before every branch that reads a line by itself, so that a later one is refused to who watches by default
        // (one who watches a war has ordinary lines and shouts of his own: they go on below, to the other watchers)
        if (ctx.Connection.Player is PlayerEntity { Invisible: true } watcher &&
            !(watcher.WarWatching && !text.StartsWith('/') && ctx.Packet.MessageType is ChatMessageType.NORMAL or ChatMessageType.SHOUT))
        {
            await WatcherLineAsync(watcher, ctx, text);
            return;
        }

        // the build mode's lines are an input of their own, whatever the kind of chat: never shown, never a command
        if ((text == "/build" || text.StartsWith("/build ", StringComparison.Ordinal)) && ctx.Connection.Player is PlayerEntity builder &&
            builder.Services.GetService<Lands.LandService>() is { Builds: true } lands)
        {
            await lands.BuildLineAsync(builder, text);
            return;
        }

        if (ctx.Packet.MessageType == ChatMessageType.NORMAL && text.StartsWith('/'))
        {
            if ((ctx.Connection.Player as PlayerEntity)?.AllowCommand() == false) return;
            // The storage lines carry a password: taken here, never by the command parser nor a log
            if (ctx.Connection.Player is PlayerEntity { } storage && await storage.Storage.HandleLineAsync(storage, text)) return;
            await _commandManager.HandleAsync(ctx.Connection, text);
            return;
        }

        // S2-10: the lines count after the commands, as the original's chat flood counter, the empty ones too
        var entity = ctx.Connection.Player as PlayerEntity;
        if (entity is not null && !entity.AllowChat()) return;
        if (entity?.IsChatBlocked(withTimeLeft: true) == true) return; // after the counter, as the original

        // S2-50: a mute on the account (the normal line and the shout)
        if (entity is not null && await AccountMute.BlocksAsync(entity, _sanctions, _time, _logger, token)) return;

        if (string.IsNullOrWhiteSpace(text)) return; // only control characters (or spaces): nothing to say

        if (entity is { WarWatching: true })
        {
            if (await PaidAsync(entity, text)) ChatManager.WatcherTalk(entity, ctx.Packet.MessageType, ChatManager.Line(entity.Name, text));
            return;
        }

        if (ctx.Packet.MessageType == ChatMessageType.NORMAL && entity is not null && ChatManager.IsFace(text))
        {
            ChatManager.Face(entity, text); // after the counter, the block and the mute, as any line
        }
        else if (ctx.Packet.MessageType == ChatMessageType.NORMAL)
        {
            if (await PaidAsync(ctx.Connection.Player, text))
            {
                _chatManager.Talk(ctx.Connection.Player, ChatManager.Line(ctx.Connection.Player.Name, text));
            }
        }

        // The level and the cooldown before the prisms: the original takes them for a shout it then refuses
        if (ctx.Packet.MessageType == ChatMessageType.SHOUT)
        {
            if (entity?.CanShout() == false) entity.TellShoutWait();
            else if (await PaidAsync(ctx.Connection.Player, text))
            {
                entity?.Shouted();
                await _chatManager.ShoutAsync(ctx.Connection.Player, ChatManager.Line(ctx.Connection.Player.Name, text));
            }
        }

        // the membership is what the server has now, never the packet; who has none is told so, before anything is taken
        if (ctx.Packet.MessageType == ChatMessageType.GROUP && entity is not null)
        {
            if (entity.Party is null) entity.SendText(Texts.Party.NotInParty);
            else if (await PaidAsync(entity, text)) _chatManager.PartyTalk(entity, ChatManager.Line(entity.Name, text));
        }

        if (ctx.Packet.MessageType == ChatMessageType.GUILD && entity is not null)
        {
            if (entity.Player.GuildId is null) entity.SendText(Texts.Guild.NotInGuild);
            else if (await PaidAsync(entity, text)) await _chatManager.GuildTalkAsync(entity, ChatManager.Line(entity.Name, text));
        }
    }
}