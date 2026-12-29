using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

public class GuildExperienceInvestHandler : IGamePacketHandler<GuildExperienceInvestPacket>
{
    private readonly IGuildManager _guildManager;
    private readonly IGuildExperienceManager _experienceManager;
    private readonly GuildOptions _options;
    private readonly ILogger<GuildExperienceInvestHandler> _logger;

    public GuildExperienceInvestHandler(IGuildManager guildManager, IGuildExperienceManager experienceManager,
        IOptions<GameOptions> options, ILogger<GuildExperienceInvestHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Guild;
        _guildManager = guildManager;
        _experienceManager = experienceManager;
        _logger = logger;
    }

    /// <summary>
    /// The player's charge and the guild's credit are written together (<c>WriteBehindQueue.DonateGuildExperienceAsync</c>): both or neither.
    /// How much the guild takes is decided before, from a fresh read
    /// </summary>
    public async Task ExecuteAsync(GamePacketContext<GuildExperienceInvestPacket> ctx,
        CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity player) return;
        if (player.Player.GuildId is not { } guildId)
        {
            player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        var amount = ctx.Packet.Amount / 100 * 100; // round to 100s
        if (amount == 0) return;
        if (player.Player.Experience < amount)
        {
            player.SendText(Texts.Guild.NotEnoughExperience);
            return;
        }

        // what follows reads and writes the database, so it has a pace. One donation at a time for each player is given by
        // the connection, which reads the next packet only after this one is done
        var now = player.UtcNow;
        if (now < player.GuildDonationUntil)
        {
            player.SendText(Texts.Guild.TooFast);
            return;
        }

        player.GuildDonationUntil = now.AddSeconds(_options.DonationCommandSeconds);
        if (!await player.IsStillMemberAsync(_guildManager, token)) return;

        var guild = await _guildManager.GetGuildByIdAsync(guildId, token);
        if (guild is null)
        {
            player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        // only what fits up to the maximum level is charged
        amount = Math.Min(amount, GuildManager.Absorb(_experienceManager, guild.Level, guild.Experience, amount).Used);
        if (amount == 0)
        {
            player.SendText(Texts.Guild.MaxLevel);
            return;
        }

        // no await from this check to the charge: two packets of the player cannot spend the same experience
        if (player.Player.GuildId != guildId || player.Player.Experience < amount) return;
        var levelBefore = guild.Level;
        if (player.WriteBehind is null)
        {
            // no write-behind in this host: the guild gets it directly (the experience is not saved either)
            var taken = await _guildManager.AddExperienceAsync(player.Player.Id, guildId, amount, token);
            if (taken == 0) return;
            Charge(player, -(long)taken);
        }
        else if (!await DonateAsync(player, guild, amount, token))
        {
            return;
        }

        try
        {
            await TellAsync(player, guildId, levelBefore, token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // the donation is made; a window that was not refreshed is refreshed when it is next asked for
            _logger.LogWarning(e, "A donation to guild {GuildId} was made and could not be told", guildId);
        }
    }

    private static void Charge(PlayerEntity player, long amount)
    {
        player.SetPoint(EPoint.EXPERIENCE, (uint)Math.Max(0, player.Player.Experience + amount));
        player.SendPoints();
    }

    /// <summary>True when the donation is in the database</summary>
    private async Task<bool> DonateAsync(PlayerEntity player, GuildData guild, uint amount, CancellationToken token)
    {
        // another unit of the player is on its way: its row and this one would each put the other's back
        if (player.WhyNot(Activity.Found) is { } why)
        {
            if (why.Text is { } text) player.SendText(text);
            return false;
        }

        var table = _experienceManager;
        var spent = guild.Members.FirstOrDefault(x => x.Id == player.Player.Id)?.SpentExperience ?? 0;
        var donation = new GuildDonation(guild.Id, amount, spent, (l, e, a) => GuildManager.Absorb(table, l, e, a));
        var unknown = false;
        // held as a yang unit is: no other row of the player is written, and his logout waits, until the answer is known
        player.BeginYang();
        try
        {
            player.SetPoint(EPoint.EXPERIENCE, player.Player.Experience - amount);
            Task written;
            using (player.AssemblingYang()) written = player.DonateGuildExperienceAsync(donation);
            await written;
        }
        catch (StorageConflictException)
        {
            Charge(player, amount);
            // why: he left the guild, or it has no room for all of it any more
            if (await player.IsStillMemberAsync(_guildManager, token)) player.SendText(Texts.Guild.DonationRefused);
            return false;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException or WriteOutcomeUnknownException)
        {
            if (player.KnownNotWritten(e, committing: true, "guild donation"))
            {
                Charge(player, amount); // refused or stopped: nothing is written, and the session is ending
                return false;
            }

            unknown = true; // nothing of the player is written again: the next login reads what the database has
            var after = await _guildManager.GetGuildByIdAsync(guild.Id, token);
            return after?.Members.Any(x => x.Id == player.Player.Id && x.SpentExperience >= spent + amount) == true;
        }
        finally
        {
            player.EndYang(unknown);
        }

        player.SendPoints();
        return true;
    }

    /// <summary>The window of every member here, and a refresh announced to the other processes</summary>
    private async Task TellAsync(PlayerEntity player, uint guildId, byte levelBefore, CancellationToken token)
    {
        var guild = await _guildManager.GetGuildByIdAsync(guildId, token);
        if (guild is not null && player.Map is { } map)
        {
            // his share of the experience: kept too, so that a level he gains later does not tell the old one
            if (guild.Members.FirstOrDefault(x => x.Id == player.Player.Id) is { } line) player.KeepGuildLine(line);
            player.TellGuildOfMe(others: false); // the others read the guild again, below
            foreach (var member in map.World.GetGuildMembers(guildId))
            {
                member.Connection.SendGuildInfo(guild);
                if (guild.Level != levelBefore) member.Connection.SendGuildSkillList(guild); // the new points and the full spirit
            }
        }

        if (player.Services.GetService<IGuildSync>() is { } sync) await sync.AnnounceChangedAsync(guildId, 0);
    }
}
