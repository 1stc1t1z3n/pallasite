using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.Game.Channels;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

/// <summary>The change of channel inside the game (C3, docs/design/world/channels.md). On the tick; the cache is read between two of them</summary>
public partial class PlayerEntity
{
    /// <summary>The channel the warp that is on its way takes him to; 0: a map of this one</summary>
    private int _toChannel;

    private bool _asksChannels;
    private readonly ChannelInfo _channel; // kept: the warp issues its key when the scope of the entity is gone

    /// <summary>His session on this process ends for good: he leaves the game, or goes to another channel, whose world is not this one</summary>
    internal bool LeavesThisWorld => WarpTo is null || _toChannel != 0;

    /// <summary>
    /// <c>/channel</c> lists the channels, <c>/channel N</c> asks to go to one: refused where a journey is, then the wait of leaving the game
    /// (<see cref="AskToLeaveAsync"/>: asking again cancels it), then a warp to the same place on the other channel
    /// </summary>
    internal async Task AskForChannelAsync(string? number)
    {
        _simulation?.AssertTick();
        if (_asksChannels) return; // one question to the cache at a time
        if (number is null)
        {
            await ShowChannelsAsync();
            return;
        }

        if (_leave is not null)
        {
            await AskToLeaveAsync(static () => Task.CompletedTask); // the count runs: this cancels it
            return;
        }

        var known = int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var id);
        if (!known || _channel.All.FirstOrDefault(c => c.Id == id) is not { } to)
        {
            if (known) this.SendText(Texts.Channels.Unknown, id);
            else this.SendText(Texts.Channels.Usage);
            return;
        }

        if (id == _channel.Id)
        {
            this.SendText(Texts.Channels.Already, id);
            return;
        }

        CancelIdleTrade();
        if (RefusedToChangeChannel()) return;
        if (await DoorOfAsync(to) is null || !SessionGoesOn) return; // told now, not after the wait
        await AskToLeaveAsync(() => GoToChannelAsync(to));
    }

    private async Task GoToChannelAsync(ChannelEntry to)
    {
        if (await DoorOfAsync(to) is not { } core) return;
        // the world went on while the cache was read, and during the wait
        if (!SessionGoesOn) return; // another warp is under way, or he left: it stays that warp, with its own key and no word of this one
        if (RefusedToChangeChannel() || RefusedToLeave()) return;

        _toChannel = to.Id;
        Warp(PositionX, PositionY, entering: false, trusted: false, core);
        if (WarpTo is null)
        {
            _toChannel = 0; // refused, and told why
            return;
        }

        this.SendText(Texts.Channels.Going, to.Id);
        LeaveHisParty(tell: true); // a party is of one channel
    }

    private bool RefusedToChangeChannel()
    {
        if (Dead) this.SendText(Texts.Channels.Dead);
        else if (Map is { } && !OnOpenGround) this.SendText(Texts.Channels.NotHere);
        else return !MayTravel(EEmpire.NEUTRAL);
        return true;
    }

    /// <summary>Where the channel takes him in, on the map he stands on, or null, and then he is told why</summary>
    private async Task<CoreHost?> DoorOfAsync(ChannelEntry to)
    {
        if (await LookAsync([to]) is not [var seen]) return null;
        if (seen.Core is not { } core)
        {
            this.SendText(Texts.Channels.Closed, to.Id, to.Name);
            return null;
        }

        // ponytail: whoever is let through here is not stopped at the door, so a rush within the 2 s of one count passes the limit by as many; a
        // place kept in the cache if that ever matters
        if (seen.Status == EServerStatus.ONLINE_FULL && !await IsStaffAccountAsync())
        {
            if (!SessionGoesOn) return null;
            this.SendText(Texts.Channels.Full, to.Id, to.Name);
            return null;
        }

        // a core that does not say its address is on the machine he already reaches, as at the login
        return core.Ip.Equals(IPAddress.Any) ? core with { Ip = Connection.BoundIpAddress } : core;
    }

    /// <summary>The question the login asks of who comes to a full channel: any character of the account in a group</summary>
    private async Task<bool> IsStaffAccountAsync()
    {
        try
        {
            var (scopes, account) = (Services.GetRequiredService<IServiceScopeFactory>(), Player.AccountId);
            return await Task.Run(async () => // the database, off the tick
            {
                await using var scope = scopes.CreateAsyncScope();
                return await scope.ServiceProvider.GetRequiredService<IStaffAccounts>().IsStaffAsync(account) == true;
            });
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Could not tell if {AccountId} is staff: not let in a full channel", Player.AccountId);
            return false;
        }
    }

    private async Task ShowChannelsAsync()
    {
        // all at once: one after another, a long list waits for as many trips to the cache
        var others = await LookAsync(_channel.All.Where(c => c.Id != _channel.Id).ToList());
        if (others is null) return;
        var next = 0;
        foreach (var channel in _channel.All)
        {
            if (channel.Id == _channel.Id)
            {
                this.SendText(Texts.Channels.Here, channel.Id, channel.Name);
                continue;
            }

            this.SendText(others[next++].Status switch
            {
                EServerStatus.ONLINE_FULL => Texts.Channels.Full,
                EServerStatus.ONLINE_BUSY => Texts.Channels.Busy,
                EServerStatus.ONLINE => Texts.Channels.Free,
                _ => Texts.Channels.Closed
            }, channel.Id, channel.Name);
        }
    }

    /// <summary>What the cache says of channels at the map he stands on; null: he left or is on a warp meanwhile, or it could not be read (told)</summary>
    private async Task<ChannelSeen[]?> LookAsync(List<ChannelEntry> channels)
    {
        if (Map is not { } map || Services.GetService<ChannelBoard>() is not { } board) return null;
        _asksChannels = true;
        try
        {
            var seen = await Task.WhenAll(channels.Select(c => board.LookAsync(c, map.Name)));
            return SessionGoesOn ? seen : null;
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "The state of the other channels could not be read");
            if (SessionGoesOn) this.SendText(Texts.Channels.NotKnown);
            return null;
        }
        finally
        {
            _asksChannels = false;
        }
    }
}
