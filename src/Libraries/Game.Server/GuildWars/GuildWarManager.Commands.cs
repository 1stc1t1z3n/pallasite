using Pallasite.Game.World.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.GuildWars;

/// <summary>
/// The leaders' commands of <see cref="GuildWarManager"/> (<c>/war</c>, <c>/nowar</c>): who may give them, how often, and what
/// each one asks of the state in the other half of the class (the wars in memory, the clock and the messages).
/// </summary>
internal sealed partial class GuildWarManager
{
    // ---- the commands -----------------------------------------------------------------------------------------

    /// <summary><c>/war name [type]</c>: the leader declares a war on a guild</summary>
    public async Task DeclareAsync(IPlayerEntity leader, string targetName, int type)
    {
        if (leader.Player.GuildId is not { } mine)
        {
            leader.SendText(Texts.War.NoGuild);
            return;
        }

        if (!_loaded)
        {
            leader.SendText(Texts.War.NotReady);
            return;
        }

        // what is in memory first: a player who is not the leader costs no read of the database, and a player who
        // sends the command again and again waits
        if (Paced(leader) || !IsLeaderInMemory(leader)) return;

        if (type != 0)
        {
            leader.SendText(Texts.War.TypeUnavailable);
            return;
        }

        if (!_busy.Add(mine))
        {
            leader.SendText(Texts.War.BusyNow);
            return;
        }

        try
        {
            var own = await GuildAsync(mine);
            if (own is null)
            {
                leader.SendText(Texts.War.NoGuild);
                return;
            }

            if (own.OwnerId != leader.Player.Id) // the database has the last word (a leader changed a moment ago)
            {
                leader.SendText(Texts.War.NotLeader);
                return;
            }

            if (IsAtWar(mine) || _wars.Exists(w => w.Status == GuildWarStatus.Declared && w.DeclaredBy == mine))
            {
                leader.SendText(Texts.War.OwnBusy);
                return;
            }

            GuildData? target;
            await using (var scope = scopes.CreateAsyncScope())
            {
                target = await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildByNameAsync(targetName, _stop.Token);
            }

            if (target is null)
            {
                leader.SendText(Texts.War.UnknownGuild, targetName);
                return;
            }

            if (target.Id == mine)
            {
                leader.SendText(Texts.War.Self);
                return;
            }

            if (IsAtWar(target.Id))
            {
                leader.SendText(Texts.War.TargetBusy, target.Name);
                return;
            }

            if (_wars.Exists(w => w.Has(mine) && w.Has(target.Id)))
            {
                leader.SendText(Texts.War.Already);
                return;
            }

            if (_wars.Count(w => w.Status == GuildWarStatus.Declared && w.Target == target.Id) >= _options.WarMaxAsked)
            {
                leader.SendText(Texts.War.AskedTooMuch, target.Name);
                return;
            }

            if (await CoolMinutesAsync(mine, target.Id) is > 0 and var minutes)
            {
                leader.SendText(Texts.War.Cooldown, minutes, target.Name);
                return;
            }

            if (!CanFight(own))
            {
                leader.SendText(Texts.War.CannotFightOwn, _options.WarMinMembers);
                return;
            }

            if (!CanFight(target))
            {
                leader.SendText(Texts.War.CannotFightTheirs, target.Name, _options.WarMinMembers);
                return;
            }

            // ponytail: the target's leader must be on this core; a leader on another core reads as offline
            if (world.GetPlayerByPid(target.OwnerId) is null or PlayerEntity { Invisible: true })
            {
                leader.SendText(Texts.War.LeaderOffline, target.Name);
                return;
            }

            var now = Now;
            var expires = now.AddMinutes(_options.DeclarationMinutes);
            var id = await _store.DeclareAsync(mine, target.Id, mine, (byte)type, now, expires,
                TimeSpan.FromMinutes(_options.DeclareCooldownMinutes), _stop.Token);
            if (id == 0)
            {
                leader.SendText(Texts.War.Already);
                return;
            }

            var (a, b) = mine < target.Id ? (own, target) : (target, own);
            var war = new War(new StoredWar(id, a.Id, b.Id, a.Name, b.Name, mine, (byte)type, GuildWarStatus.Declared,
                expires, null, null, null, 0, 0, a.OwnerId, b.OwnerId));
            _wars.Add(war);
            NoteDeclared(war);
            await AnnounceAsync(Of(MessageKind.Declared, war));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Declaring a guild war failed for guild {GuildId}", mine);
            leader.SendText(Texts.War.Failed);
        }
        finally
        {
            _busy.Remove(mine);
        }
    }

    /// <summary><c>/war name</c> when the guild was asked: the leader accepts the declaration of the guild called <paramref name="name"/></summary>
    public async Task AcceptAsync(IPlayerEntity leader, string name)
    {
        if (leader.Player.GuildId is not { } mine) return;
        if (Paced(leader) || !IsLeaderInMemory(leader)) return;
        if (!_busy.Add(mine))
        {
            leader.SendText(Texts.War.BusyNow);
            return;
        }

        try
        {
            var war = FindDeclaration(mine, name);
            if (war is null)
            {
                leader.SendText(Texts.War.NoDeclaration, name);
                return;
            }

            var own = await GuildAsync(mine);
            if (own?.OwnerId != leader.Player.Id)
            {
                leader.SendText(Texts.War.NotLeader);
                return;
            }

            var other = war.Other(mine);
            var theirs = await GuildAsync(other);
            if (Now >= war.ExpiresAt || war.Status != GuildWarStatus.Declared)
            {
                await DropAsync(war, MessageKind.Expired, Texts.War.Expired);
                return;
            }

            if (theirs is null || IsAtWar(mine) || IsAtWar(other) || !CanFight(own) || !CanFight(theirs))
            {
                await DropAsync(war, MessageKind.Cancelled, Texts.War.Cancelled);
                return;
            }

            var starts = Now.AddSeconds(_options.WarStartSeconds);
            var ends = starts.AddSeconds(_options.WarSeconds);
            switch (await _store.AcceptAsync(war.Id, starts, ends, _stop.Token))
            {
                case AcceptResult.GuildBusy: // the database found another war of one of the guilds (another core accepted it)
                    await DropAsync(war, MessageKind.Cancelled, Texts.War.Cancelled);
                    return;
                case AcceptResult.Gone:
                    _wars.Remove(war);
                    leader.SendText(Texts.War.Failed);
                    return;
            }

            ApplyAccepted(war, starts, ends);
            await AnnounceAsync(Of(MessageKind.Accepted, war));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Accepting a guild war failed for guild {GuildId}", mine);
            leader.SendText(Texts.War.Failed);
        }
        finally
        {
            _busy.Remove(mine);
        }
    }

    /// <summary>The player's own guild, as read in memory, has the player as its leader (the database is asked after, for the rest)</summary>
    private static bool IsLeaderInMemory(IPlayerEntity player)
    {
        if (player.Guild is { } guild && guild.OwnerId == player.Player.Id) return true;
        player.SendText(Texts.War.NotLeader);
        return false;
    }

    /// <summary>A player's <c>/war</c> and <c>/nowar</c> go one at a time, a few seconds apart; <c>true</c> when this one is too soon</summary>
    private bool Paced(IPlayerEntity player)
    {
        if (_paced.TryGetValue(player.Player.Id, out var until) && until > Now)
        {
            player.SendText(Texts.War.TooFast);
            return true;
        }

        _paced[player.Player.Id] = Now.AddSeconds(_options.WarCommandSeconds);
        return false;
    }

    private War? FindDeclaration(uint mine, string name) => _wars.Find(w =>
        w.Status == GuildWarStatus.Declared && w.Target == mine &&
        string.Equals(w.NameOf(w.Other(mine)), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the guild is asked by a declaration that is still there (for the one command that does both)</summary>
    public bool HasDeclarationFor(IPlayerEntity leader, string name) =>
        leader.Player.GuildId is { } mine && FindDeclaration(mine, name) is not null;

    /// <summary><c>/nowar name</c>: the leader of the asked guild refuses</summary>
    public async Task RefuseAsync(IPlayerEntity leader, string name)
    {
        if (leader.Player.GuildId is not { } mine) return;
        if (Paced(leader) || !IsLeaderInMemory(leader)) return;
        var war = FindDeclaration(mine, name);
        if (war is null)
        {
            leader.SendText(Texts.War.NoDeclaration, name);
            return;
        }

        if (war.Busy) return;
        war.Busy = true;
        try
        {
            var own = await GuildAsync(mine);
            if (own?.OwnerId != leader.Player.Id)
            {
                leader.SendText(Texts.War.NotLeader);
                return;
            }

            await _store.DropAsync(war.Id, Now, _stop.Token);
            ApplyRefused(war, mine);
            await AnnounceAsync(Of(MessageKind.Refused, war, m => m.Guild = mine));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Refusing a guild war failed for guild {GuildId}", mine);
            leader.SendText(Texts.War.Failed);
        }
        finally
        {
            war.Busy = false;
        }
    }

    /// <summary>Drops a war that did not happen because of an answer and tells the leaders of both guilds (here and on the other cores)</summary>
    private async Task DropAsync(War war, MessageKind kind, Text text)
    {
        await _store.DropAsync(war.Id, Now, _stop.Token);
        ApplyDropped(war, text, false);
        await AnnounceAsync(Of(kind, war));
    }
}
