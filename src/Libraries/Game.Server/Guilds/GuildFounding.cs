using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

/// <summary>
/// A player founds or disbands a guild at the guild manager, as the original does: the dialogue checks the conditions,
/// asks the client for the name (GC 82), and the answer (CG 81) is checked again before anything is charged. The
/// fee and the guild are one write unit: the guild is written first without a member (that decides the name), and the
/// unit that takes the yang gives it its leader, so a crash leaves a guild with no members (deleted later) or a
/// guild with its leader and the yang taken, never one without the other.
/// </summary>
internal static class GuildFounding
{
    public const int NameMinLength = 2;
    public const int NameMaxLength = 12;

    /// <summary>What stopped the player: the text and its numbers, for <see cref="Say"/></summary>
    internal readonly record struct Refusal(Text Text, object? Arg0 = null);

    internal static void Say(PlayerEntity player, Refusal refusal)
    {
        if (refusal.Arg0 is null) player.SendText(refusal.Text);
        else player.SendText(refusal.Text, refusal.Arg0);
    }

    /// <summary>The conditions of the original, in this order; <c>null</c> when the player may found a guild</summary>
    public static async Task<Refusal?> CheckAsync(PlayerEntity player, GuildOptions options, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(options);
        if (player.WhyNot(Activity.Found) is { } why) return new Refusal(why.Reason is Reason.Trade or Reason.Shop ? Texts.Guild.FoundBusy : why.Text ?? Texts.Refusal.Pending); // the module's own wording; nobody reads a silent one
        if (player.Player.GuildId is not null) return new Refusal(Texts.Guild.FoundInGuild);
        var penalty = await player.Services.GetRequiredService<IGuildManager>().GetJoinPenaltyAsync(player.Player.Id, token);
        if (penalty.DisbandDays > 0) return new Refusal(Texts.Guild.FoundDisbanded, penalty.DisbandDays);
        if (penalty.WithdrawDays > 0) return new Refusal(Texts.Guild.FoundWithdrawn, penalty.WithdrawDays);
        if (player.Player.Level < options.CreateMinLevel) return new Refusal(Texts.Guild.FoundLevel, options.CreateMinLevel);
        if (player.Player.Gold < options.CreateFee) return new Refusal(Texts.Guild.FoundGold, options.CreateFee);
        return null;
    }

    /// <summary>The dialogue is over: opens the client's name window, which stays valid for a while</summary>
    public static void AskForName(PlayerEntity player, GuildOptions options)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(options);
        player.GuildNameAskedUntil = player.UtcNow.AddSeconds(options.NameWindowSeconds);
        player.Connection.Send(new GuildCreateRequest());
    }

    /// <summary>The answer of the name window. Everything is checked again: the player had time to change things.</summary>
    public static async Task FoundAsync(PlayerEntity player, string name, GuildOptions options, ILogger logger,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        // one answer per request, and only to a request that was made: a packet nobody asked for does nothing
        if (player.GuildNameAskedUntil is not { } until || until < player.UtcNow || player.Dead) return;
        player.GuildNameAskedUntil = null;

        if (!Names.IsValid(name, NameMinLength, NameMaxLength))
        {
            player.SendText(Texts.Guild.FoundNameInvalid, NameMinLength, NameMaxLength);
            return;
        }

        if (await CheckAsync(player, options, token) is { } refusal)
        {
            Say(player, refusal);
            return;
        }

        // taken now: a refused write ends the session, which disposes its scope before the clean-up below runs
        var scopes = player.Services.GetRequiredService<IServiceScopeFactory>();
        var guilds = player.Services.GetRequiredService<IGuildManager>();
        GuildData guild;
        try
        {
            guild = await guilds.ReserveGuildAsync(name, player.Player.Id, player.Language, token);
        }
        catch (NameInUseException)
        {
            player.SendText(Texts.Guild.FoundNameTaken);
            return;
        }

        var founded = false;
        try
        {
            // the dialogue took time: no await from the last check to the charge, so two answers cannot both pay
            // and what stopped a founding before the await may have begun in it: a trade, a market request, a yang unit
            if (player.Player.GuildId is not null || player.Player.Gold < options.CreateFee ||
                player.Player.Level < options.CreateMinLevel || player.Dead || player.WhyNot(Activity.Found) is not null)
            {
                player.SendText(Texts.Guild.FoundFailed);
                return;
            }

            using var move = MoveScope.Begin(MoveReason.GuildFounded); // the fee, and the refund below, have their reason in the ledger
            using (var unit = player.BeginWriteUnit())
            {
                player.AddPoint(EPoint.GOLD, -(int)options.CreateFee);
                if (!player.SaveGuildFounding(guild.Id))
                {
                    // no write-behind in this host: the guild gets its leader directly (the yang is not saved either)
                    if (!await guilds.CompleteFoundingAsync(guild.Id, player.Player.Id, token))
                    {
                        player.AddPoint(EPoint.GOLD, (int)options.CreateFee);
                        player.SendText(Texts.Guild.FoundFailed);
                        return;
                    }
                }

                await unit.CommitAsync();
            }

            founded = true;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            // refused or stopped before the commit: neither the guild's leader nor the charge reached the database,
            // and the session ends (a dead letter closes it). The empty guild goes below.
            logger.LogError(e, "Founding a guild for player {PlayerId} was not written", player.Player.Id);
            return;
        }
        catch (WriteOutcomeUnknownException e)
        {
            // it may have landed: nothing is given back. The database is asked for the leader's member row: with it the
            // founding stands (the next login shows it); without it nothing was written and the empty guild goes below
            founded = await LeaderIsMemberAsync(scopes, guild.Id, player.Player.Id);
            logger.LogError(e, "Founding a guild for player {PlayerId} may or may not have been written; the leader is a member: {Found}",
                player.Player.Id, founded);
            // Nothing is given back in memory, whatever the lookup says: a commit that lands late can overtake the read, and the
            // yang would be made twice. The queue has ended the session (a discarded or refused write dead-letters the player),
            // and the next login reads the database, which is the truth.
            return;
        }
        finally
        {
            GuildManager.WaitingFoundings.TryRemove(guild.Id, out _); // decided: the clean-up may look at it again
            if (!founded)
            {
                // a few tries: a busy database must not keep the name of a guild that was never founded for ten minutes
                for (var attempt = 1; attempt <= AbandonAttempts; attempt++)
                {
                    try
                    {
                        using var scope = scopes.CreateScope(); // the player's own scope may be gone already
                        await scope.ServiceProvider.GetRequiredService<IGuildManager>().AbandonGuildAsync(guild.Id, CancellationToken.None);
                        break;
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        if (attempt == AbandonAttempts)
                        {
                            logger.LogWarning(e, "The unfinished guild {GuildId} was not deleted: it goes after ten minutes", guild.Id);
                        }
                        else
                        {
                            await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt), CancellationToken.None);
                        }
                    }
                }
            }
        }

        player.SendPoints();
        player.Player.GuildId = guild.Id;
        await player.RefreshGuildAsync(); // the guild window, and the id for those who see the player
        foreach (var near in player.NearbyPlayers)
        {
            near.Connection.Send(new GuildName { Id = guild.Id, Name = guild.Name });
        }

        player.SendText(Texts.Guild.Founded, guild.Name);
    }

    private const int AbandonAttempts = 3;

    /// <summary>Whether the database has the player as a member of the guild; false when it cannot be asked (the empty guild is then left to the clean-up)</summary>
    internal static async Task<bool> LeaderIsMemberAsync(IServiceScopeFactory scopes, uint guildId, uint playerId)
    {
        try
        {
            using var scope = scopes.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildForPlayerAsync(playerId))?.Id == guildId;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return true; // not known: the guild is not deleted, a guild with a leader is never lost
        }
    }

    /// <summary>The owner disbands the guild (the dialogue asked for the confirmation): the penalties start for everybody</summary>
    public static async Task DisbandAsync(PlayerEntity player, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        var guilds = player.Services.GetRequiredService<IGuildManager>();
        var guild = await guilds.GetGuildForPlayerAsync(player.Player.Id, token);
        if (guild is null)
        {
            player.SendText(Texts.Guild.DisbandNoGuild);
            return;
        }

        if (guild.OwnerId != player.Player.Id) // not IsLeaderAsync: a general is not the owner
        {
            player.SendText(Texts.Guild.DisbandNotLeader);
            return;
        }

        if (guild.Gold > 0)
        {
            player.SendText(Texts.Guild.DisbandHasMoney);
            return;
        }

        var online = player.Map?.World.GetGuildMembers(guild.Id).OfType<PlayerEntity>().ToList() ?? [];
        if (!online.Contains(player)) online.Add(player);
        if (!await guilds.TryDisbandGuildAsync(guild.Id, player.Player.Id, token))
        {
            // the guild changed hands since the read, money came in, or it is at war
            var now = await guilds.GetGuildByIdAsync(guild.Id, token);
            player.SendText(now?.OwnerId != player.Player.Id ? Texts.Guild.DisbandNotLeader
                : now.Gold > 0 ? Texts.Guild.DisbandHasMoney : Texts.War.DisbandAtWar);
            return;
        }

        player.Services.GetService<GuildWars.GuildWarManager>()?.GuildGone(guild.Id, guild.Name);
        await player.Services.GetRequiredService<GuildSync>().AnnounceRemovedAsync(guild.Id);
        foreach (var member in online)
        {
            await member.RefreshGuildAsync();
            member.SendText(Texts.Guild.Disbanded, guild.Name);
        }
    }
}
