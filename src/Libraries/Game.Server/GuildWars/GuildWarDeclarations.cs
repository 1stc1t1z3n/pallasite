using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities.Guilds;
using static Pallasite.Game.GuildWars.GuildWarManager;

namespace Pallasite.Game.GuildWars;

/// <summary>
/// The leaders' commands of <see cref="GuildWarManager"/> (<c>/war</c>, <c>/nowar</c>): who may give them, how often, and what
/// each one asks of the wars in memory (<see cref="GuildWarBook"/>).
/// </summary>
internal sealed class GuildWarDeclarations(ILogger<GuildWarManager> logger, GuildWarBook book, IServiceScopeFactory scopes, IWorld world)
{
    private readonly HashSet<uint> _busy = []; // guilds with a declare or an answer in flight (tick only)
    private readonly Dictionary<uint, DateTime> _paced = []; // player -> when the next /war or /nowar is allowed (tick only)

    // ---- the commands -----------------------------------------------------------------------------------------

    /// <summary><c>/war name [type]</c>: the leader declares a war on a guild</summary>
    public async Task DeclareAsync(IPlayerEntity leader, string targetName, int type)
    {
        if (leader.Player.GuildId is not { } mine)
        {
            leader.SendText(Texts.War.NoGuild);
            return;
        }

        if (!book.Loaded)
        {
            leader.SendText(Texts.War.NotReady);
            return;
        }

        // what is in memory first: a player who is not the leader costs no read of the database, and a player who
        // sends the command again and again waits
        if (Paced(leader) || !IsLeaderInMemory(leader)) return;

        var onMapType = type is 1 or War.FlagType;
        var noMap = onMapType && (book.MapOf((byte)type).Length == 0 || world.GetMapByName(book.MapOf((byte)type)) is null);
        if (type != 0 && (!onMapType || !book.Options.WarMapsEnabled || noMap))
        {
            leader.SendText(noMap && book.Options.WarMapsEnabled ? Texts.War.NoMap : Texts.War.TypeUnavailable);
            return;
        }

        if (!_busy.Add(mine))
        {
            leader.SendText(Texts.War.BusyNow);
            return;
        }

        try
        {
            var own = await book.GuildAsync(mine);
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

            if (book.IsAtWar(mine) || book.Wars.Exists(w => w.Status == GuildWarStatus.Declared && w.DeclaredBy == mine))
            {
                leader.SendText(Texts.War.OwnBusy);
                return;
            }

            GuildData? target;
            await using (var scope = scopes.CreateAsyncScope())
            {
                target = await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildByNameAsync(targetName, book.Stop);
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

            if (book.IsAtWar(target.Id))
            {
                leader.SendText(Texts.War.TargetBusy, target.Name);
                return;
            }

            if (book.Wars.Exists(w => w.Has(mine) && w.Has(target.Id)))
            {
                leader.SendText(Texts.War.Already);
                return;
            }

            if (book.Wars.Count(w => w.Status == GuildWarStatus.Declared && w.Target == target.Id) >= book.Options.WarMaxAsked)
            {
                leader.SendText(Texts.War.AskedTooMuch, target.Name);
                return;
            }

            // the wait of a pair is the field war's alone
            if (type == 0 && await CoolMinutesAsync(mine, target.Id) is > 0 and var minutes)
            {
                leader.SendText(Texts.War.Cooldown, minutes, target.Name);
                return;
            }

            if (!CanFight(own))
            {
                leader.SendText(Texts.War.CannotFightOwn, book.Options.WarMinMembers);
                return;
            }

            if (!CanFight(target))
            {
                leader.SendText(Texts.War.CannotFightTheirs, target.Name, book.Options.WarMinMembers);
                return;
            }

            if (!await book.IsOwnerOnlineAsync(target))
            {
                leader.SendText(Texts.War.LeaderOffline, target.Name);
                return;
            }

            var now = book.Now;
            var expires = now.AddMinutes(book.Options.DeclarationMinutes);
            var id = await book.Store.DeclareAsync(mine, target.Id, mine, (byte)type, now, expires,
                TimeSpan.FromMinutes(book.Options.DeclareCooldownMinutes), book.Options.WarMaxAsked, book.Stop);
            if (id == GuildWarStore.AskedTooMuch)
            {
                leader.SendText(Texts.War.AskedTooMuch, target.Name); // others were written while this one was checked
                return;
            }

            if (id == 0)
            {
                leader.SendText(Texts.War.Already);
                return;
            }

            var (a, b) = mine < target.Id ? (own, target) : (target, own);
            var war = new War(new StoredWar(id, a.Id, b.Id, a.Name, b.Name, mine, (byte)type, GuildWarStatus.Declared,
                expires, null, null, null, 0, 0, a.OwnerId, b.OwnerId));
            book.Wars.Add(war);
            book.NoteDeclared(war);
            await book.AnnounceAsync(book.Of(MessageKind.Declared, war));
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

            var own = await book.GuildAsync(mine);
            if (own?.OwnerId != leader.Player.Id)
            {
                leader.SendText(Texts.War.NotLeader);
                return;
            }

            var other = war.Other(mine);
            var theirs = await book.GuildAsync(other);
            if (book.Now >= war.ExpiresAt || war.Status != GuildWarStatus.Declared)
            {
                await DropAsync(war, MessageKind.Expired, Texts.War.Expired);
                return;
            }

            if (theirs is null || book.IsAtWar(mine) || book.IsAtWar(other) || !CanFight(own) || !CanFight(theirs))
            {
                await DropAsync(war, MessageKind.Cancelled, Texts.War.Cancelled);
                return;
            }

            // a war on a map is asked again of the leader who declared: he has to be online as well
            if (war.Type != 0 && !await book.IsOwnerOnlineAsync(theirs))
            {
                leader.SendText(Texts.War.LeaderOffline, theirs.Name);
                return;
            }

            var onMap = war.Type != 0;
            var starts = book.Now.AddSeconds((onMap ? book.Options.WarMapReadySeconds : 0) + book.Options.WarStartSeconds);
            var ends = onMap ? starts.AddHours(book.Options.WarMapStopHours) : starts.AddSeconds(book.Options.WarSeconds);
            switch (await book.Store.AcceptAsync(war.Id, starts, ends, book.Stop))
            {
                case AcceptResult.GuildBusy: // the database found another war of one of the guilds (another core accepted it)
                    await DropAsync(war, MessageKind.Cancelled, Texts.War.Cancelled);
                    return;
                case AcceptResult.Gone:
                    book.Remove(war);
                    leader.SendText(Texts.War.Failed);
                    return;
            }

            book.ApplyAccepted(war, starts, ends);
            await book.AnnounceAsync(book.Of(MessageKind.Accepted, war));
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
        if (_paced.TryGetValue(player.Player.Id, out var until) && until > book.Now)
        {
            player.SendText(Texts.War.TooFast);
            return true;
        }

        _paced[player.Player.Id] = book.Now.AddSeconds(book.Options.WarCommandSeconds);
        return false;
    }

    private War? FindDeclaration(uint mine, string name) => book.Wars.Find(w =>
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
            var own = await book.GuildAsync(mine);
            if (own?.OwnerId != leader.Player.Id)
            {
                leader.SendText(Texts.War.NotLeader);
                return;
            }

            await book.Store.DropAsync(war.Id, book.Now, book.Stop);
            book.ApplyRefused(war, mine);
            await book.AnnounceAsync(book.Of(MessageKind.Refused, war, m => m.Guild = mine));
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
        await book.Store.DropAsync(war.Id, book.Now, book.Stop);
        book.ApplyDropped(war, text, false);
        await book.AnnounceAsync(book.Of(kind, war));
    }

    private bool CanFight(GuildData guild) => guild.Members.Length >= book.Options.WarMinMembers && guild.LadderPoints > 0;

    /// <summary>
    /// Minutes left before the pair can declare again, read from the rows of their last war or declaration that did not
    /// become one (so a restart and another core agree); 0 when they can
    /// </summary>
    private async Task<int> CoolMinutesAsync(uint a, uint b)
    {
        if (await book.Store.LastOverAsync(a, b, book.Stop) is not { } over) return 0;
        var until = over.AddMinutes(book.Options.DeclareCooldownMinutes);
        return until <= book.Now ? 0 : (int)Math.Ceiling((until - book.Now).TotalMinutes);
    }

    /// <summary>Once a second: the waits that are over are dropped</summary>
    public void ForgetPaces(DateTime now)
    {
        foreach (var key in _paced.Where(x => x.Value <= now).Select(x => x.Key).ToArray()) _paced.Remove(key);
    }
}
