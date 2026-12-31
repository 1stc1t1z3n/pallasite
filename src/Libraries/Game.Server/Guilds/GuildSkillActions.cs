using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

/// <summary>
/// What a member does with the guild's skills (CG-12, docs/design/guilds/guilds.md): raise one (the leader), cast one (a rank with the right, in a war), refill the
/// spirit (any member, with his own yang). The database row of the guild is the one owner of the levels and the spirit, and the shared cache of the waits, so
/// two members, channels or processes cannot spend the same point, spirit or wait; every check comes before the wait and the spirit.
/// </summary>
internal static class GuildSkillActions
{
    private static string WaitKey(uint guildId, int index) => $"guild:{guildId}:skill-wait:{index}";

    /// <summary>The rank of a member in this read of the guild; 0 when he is not in it</summary>
    private static byte RankOf(GuildData guild, uint playerId)
    {
        foreach (var m in guild.Members)
        {
            if (m.Id == playerId) return m.Rank;
        }

        return 0;
    }

    private static bool MayCast(GuildData guild, byte rank)
    {
        if (rank == 0) return false;
        if (rank == GuildConstants.LEADER_RANK_POSITION) return true;
        foreach (var r in guild.Ranks)
        {
            if (r.Position == rank) return (r.Permissions & GuildRankPermissions.USE_SKILL) != 0;
        }

        return false;
    }

    /// <summary>
    /// A player's requests about the guild skills go a second apart (<c>Game:Guild:SkillCommandSeconds</c>), granted or not: each reads the database.
    /// <c>true</c> when this one is too soon
    /// </summary>
    private static bool Paced(PlayerEntity player)
    {
        var now = player.UtcNow;
        if (now < player.GuildSkillUntil)
        {
            player.SendText(Texts.Guild.TooFast);
            return true;
        }

        var seconds = player.Services.GetRequiredService<IOptions<GameOptions>>().Value.Guild.SkillCommandSeconds;
        player.GuildSkillUntil = now.AddSeconds(seconds);
        return false;
    }

    /// <summary>The leader gives a point to a skill: one level, any skill, any order, up to 7, only while a point is free</summary>
    public static async Task RaiseAsync(PlayerEntity player, uint skillId, CancellationToken token = default)
    {
        var index = GuildSkills.IndexOf(skillId);
        if (index < 0 || player.Dead) return; // 151 and any other number do nothing here
        if (Paced(player)) return;
        if (player.Player.GuildId is not { } guildId)
        {
            player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        if (player.Services.GetRequiredService<IGuildManager>() is not GuildManager guilds || !await player.IsStillMemberAsync(guilds, token)) return;
        var guild = await guilds.GetGuildByIdAsync(guildId, token);
        if (guild is null) return;
        if (RankOf(guild, player.Player.Id) != GuildConstants.LEADER_RANK_POSITION)
        {
            player.SendText(Texts.GuildSkill.NotLeader);
            return;
        }

        if (!await guilds.RaiseSkillAsync(guildId, index, token))
        {
            player.SendText(Texts.GuildSkill.NoPoint);
            return;
        }

        await TellAllAsync(player, guildId, token);
    }

    /// <summary>
    /// The cast. Every check first (a guild at war, a rank with the right, a skill learned, the caster able to act, someone to receive, the spirit), then the wait
    /// (shared by the whole guild), then the spirit; a cast that did not happen gives the wait back and blocks nobody
    /// </summary>
    public static async Task CastAsync(PlayerEntity caster, uint skillId, CancellationToken token = default)
    {
        var index = GuildSkills.IndexOf(skillId);
        if (index < 0 || caster.Dead || Paced(caster)) return;
        if (caster.Player.GuildId is not { } guildId)
        {
            caster.SendText(Texts.Guild.NotInGuild);
            return;
        }

        var services = caster.Services;
        if (services.GetRequiredService<IGuildManager>() is not GuildManager guilds || !await caster.IsStillMemberAsync(guilds, token)) return;
        var guild = await guilds.GetGuildByIdAsync(guildId, token);
        if (guild is null) return;
        var options = services.GetRequiredService<IOptions<GameOptions>>().Value.Guild;
        if (!MayCast(guild, RankOf(guild, caster.Player.Id))) { caster.SendText(Texts.GuildSkill.NotAllowed); return; }
        var level = guild.SkillLevels[index];
        if (level == 0) { caster.SendText(Texts.GuildSkill.NotLearned); return; }
        if (!StillAble(caster, guildId, out var refusal)) { caster.SendText(refusal!); return; }
        var cost = GuildSkills.Cost(level);
        if (GuildSkills.SpiritNow(guild.Level, guild.Spirit) < cost) { caster.SendText(Texts.GuildSkill.NoSpirit, cost); return; }
        // the caster counts as a receiver: a cast that nobody else would get is allowed (our choice, docs/design/guilds/guilds.md)
        if (Receivers(caster.Map?.World, guildId).Count == 0) { caster.SendText(Texts.GuildSkill.NoReceiver); return; }

        var key = WaitKey(guildId, index);
        var wait = TimeSpan.FromSeconds(GuildSkills.Option(options.SkillWaitSeconds, index, 480));
        if (!await caster.Cache.Shared.SetIfAbsentAsync(key, 1, wait))
        {
            caster.SendText(Texts.GuildSkill.NotReady);
            return;
        }

        GuildSkillCast? cast = null; // set once it was given: nothing goes back then
        var spent = false;
        try
        {
            // the answer came back: the war may be over, the caster dead or gone
            if (!StillAble(caster, guildId, out refusal)) { caster.SendText(refusal!); return; }
            if (!await guilds.SpendSpiritAsync(guildId, cost, token))
            {
                caster.SendText(Texts.GuildSkill.NoSpirit, cost);
                return;
            }

            spent = true;
            // the rank may have changed while the database was asked: read the right again before anything is given
            var now = await guilds.GetGuildByIdAsync(guildId, token);
            if (now is null || !MayCast(now, RankOf(now, caster.Player.Id))) { caster.SendText(Texts.GuildSkill.NotAllowed); return; }
            var receivers = Receivers(caster.Map?.World, guildId);
            if (!StillAble(caster, guildId, out refusal) || receivers.Count == 0)
            {
                caster.SendText(refusal ?? Texts.GuildSkill.NoReceiver);
                return;
            }

            var seconds = GuildSkills.Option(options.SkillSeconds, index, 180) + caster.RoleSkillSeconds;
            var percent = GuildSkills.Percent(index, level);
            Give(receivers, index, percent, seconds, caster.Name);
            caster.EndStealth(); // a cast ends his invisibility, the stealth and the protection of the restart
            caster.EndReviveProtection();
            cast = new GuildSkillCast { Index = index, CasterId = caster.Player.Id, MoreSeconds = caster.RoleSkillSeconds, At = caster.UtcNow };
        }
        finally
        {
            if (cast is null)
            {
                // nothing was given: the wait goes (a process that dies here leaves it to run out by itself), and the spirit comes back
                if (spent) await BestEffortAsync(() => guilds.GiveBackSpiritAsync(guildId, cost, CancellationToken.None));
                await BestEffortAsync(async () => await caster.Cache.Shared.DelAsync(key));
            }
        }

        await TellAllAsync(caster, guildId, token, cast);
    }

    private static void Give(List<PlayerEntity> receivers, int index, int percent, int seconds, string caster)
    {
        var noSpeed = index == 3 && receivers.Exists(r => r.IsPolymorphed);
        foreach (var member in receivers)
        {
            member.GiveGuildSkill(index, percent, seconds);
            member.SendText(noSpeed ? Texts.GuildSkill.CastNoSpeed : Texts.GuildSkill.Cast, caster, Texts.GuildSkill.Name(index).Format(member.Language));
        }
    }

    /// <summary>
    /// A cast of another process (<see cref="GuildSync"/>), <paramref name="age"/> old, given to the members here who are at war and can have it. <c>false</c>
    /// when nobody got it: the row does not bear it out (the caster is not in the guild or has no right, a skill not learned), its time is over, no such member
    /// </summary>
    internal static bool Receive(IWorld world, GuildData guild, GuildSkillCast cast, GuildOptions options, TimeSpan age)
    {
        var percent = GuildSkills.Percent(cast.Index, guild.SkillLevels[cast.Index]);
        var seconds = GuildSkills.Option(options.SkillSeconds, cast.Index, 180)
                      + Math.Clamp(cast.MoreSeconds, 0, PartyRoles.Power(PartyRoles.BlockerState, int.MaxValue)) - (int)age.TotalSeconds;
        var caster = guild.Members.FirstOrDefault(m => m.Id == cast.CasterId);
        if (caster is null || percent == 0 || seconds <= 0 || !MayCast(guild, caster.Rank)) return false;
        var receivers = Receivers(world, guild.Id);
        receivers.RemoveAll(m => !m.InGuildWar || RankOf(guild, m.Player.Id) == 0);
        Give(receivers, cast.Index, percent, seconds, caster.Name);
        return receivers.Count > 0;
    }

    private static async Task BestEffortAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // the wait ends by itself, a spirit not given back is the guild's loss of one cast
        }
    }

    private static bool StillAble(PlayerEntity caster, uint guildId, out Text? refusal)
    {
        refusal = null;
        if (caster.LeftTheGame || caster.Player.GuildId != guildId) return false;
        if (caster.CannotUseSkills) { refusal = Texts.GuildSkill.NotNow; return false; }
        if (!caster.InGuildWar) { refusal = Texts.GuildSkill.NotAtWar; return false; }
        return true;
    }

    /// <summary>The members of the guild online on this process who can receive: alive, anywhere (the rule has no range)</summary>
    private static List<PlayerEntity> Receivers(IWorld? world, uint guildId)
    {
        var list = new List<PlayerEntity>();
        if (world is null) return list;
        foreach (var p in world.GetGuildMembers(guildId))
        {
            if (p is PlayerEntity { CanReceiveGuildSkill: true } member) list.Add(member);
        }

        return list;
    }

    /// <summary>
    /// Any member refills the spirit from his own purse: 100 yang a point, only what is missing, in one write unit with the charge (the update that adds it is
    /// the check: a spirit that filled meanwhile refuses the unit, nothing is charged and he is told to try again)
    /// </summary>
    public static async Task FillAsync(PlayerEntity player, uint asked, CancellationToken token = default)
    {
        if (player.Dead || Paced(player)) return;
        if (player.Player.GuildId is not { } guildId)
        {
            player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        if (player.Services.GetRequiredService<IGuildManager>() is not GuildManager guilds || !await player.IsStillMemberAsync(guilds, token)) return;
        var guild = await guilds.GetGuildByIdAsync(guildId, token);
        if (guild is null) return;
        var missing = GuildSkills.MaxSpirit(guild.Level) - GuildSkills.SpiritNow(guild.Level, guild.Spirit);
        if (missing <= 0)
        {
            player.SendText(Texts.GuildSkill.SpiritFull);
            return;
        }

        // the client asks for points of spirit (its window shows points x 100 yang); the server takes what fits
        var add = (int)Math.Min(asked, (uint)missing);
        if (add <= 0) return;
        var cost = (uint)add * GuildSkills.YangPerPoint;
        // no await from this check to the charge: two packets of the player cannot spend the same yang
        if (player.Player.Gold < cost)
        {
            player.SendText(Texts.GuildSkill.NotEnoughYang);
            return;
        }

        if (player.WhyNot(Activity.Found) is { } why)
        {
            if (why.Text is { } text) player.SendText(text);
            return;
        }

        if (player.WriteBehind is null)
        {
            // no write-behind in this host: the guild gets it directly (the yang is not saved either)
            if (!await guilds.FillSpiritAsync(guildId, add, token)) { player.SendText(Texts.GuildSkill.TryAgain); return; }
            using var direct = MoveScope.Begin(MoveReason.GuildSpirit);
            player.AddPoint(EPoint.GOLD, -(int)cost);
        }
        else
        {
            // BeginYang is not called here: it keeps the snapshots of the player back while a unit of several steps has an outcome that is not yet known
            // (the market's). This unit has no step between the charge and the commit, the charge and its snapshot are queued inside it, and a refusal
            // of the whole unit (StorageConflictException) is known at the await: the yang is given back at once, with a snapshot of its own. An outcome that
            // cannot be known is the one KnownNotWritten decides below. Another yang flow already in flight is kept out by WhyNot(Activity.Found) above.
            var committing = false;
            using var move = MoveScope.Begin(MoveReason.GuildSpirit);
            using var unit = player.BeginCommitUnit();
            player.AddPoint(EPoint.GOLD, -(int)cost);
            try
            {
                player.WriteBehind.FillGuildSpirit(player.Player.Id, guildId, add, player.Session);
                committing = true;
                await unit.CommitAsync();
            }
            catch (StorageConflictException)
            {
                // the whole unit was refused: nothing was charged or added
                player.AddPoint(EPoint.GOLD, (int)cost);
                player.SendText(Texts.GuildSkill.TryAgain);
                return;
            }
            catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException or WriteOutcomeUnknownException)
            {
                if (player.KnownNotWritten(e, committing, "guild spirit")) player.AddPoint(EPoint.GOLD, (int)cost);
                return;
            }
        }

        player.SendPointChange(EPoint.GOLD, -(long)cost);
        player.SendText(Texts.GuildSkill.Filled, cost, add);
        await TellAllAsync(player, guildId, token);
    }

    /// <summary>
    /// The new list to every member online here, and a refresh announced to the other processes (their members read it when they refresh), with the
    /// cast that was made, if one was
    /// </summary>
    private static async Task TellAllAsync(PlayerEntity player, uint guildId, CancellationToken token, GuildSkillCast? cast = null)
    {
        var guilds = player.Services.GetRequiredService<IGuildManager>();
        var guild = await guilds.GetGuildByIdAsync(guildId, token);
        if (guild is not null && player.Map?.World is { } world)
        {
            foreach (var member in world.GetGuildMembers(guildId)) member.Connection.SendGuildSkillList(guild);
        }

        if (player.Services.GetService<IGuildSync>() is { } sync)
            await (cast is null ? sync.AnnounceChangedAsync(guildId, 0) : sync.AnnounceCastAsync(guildId, cast));
    }
}
