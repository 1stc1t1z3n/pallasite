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
    private readonly ILogger<GuildExperienceInvestHandler> _logger;
    private readonly GuildOptions _options;

    public GuildExperienceInvestHandler(IGuildManager guildManager, IGuildExperienceManager experienceManager,
        ILogger<GuildExperienceInvestHandler> logger, IOptions<GameOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Guild;
        _logger = logger;
        _guildManager = guildManager;
        _experienceManager = experienceManager;
    }

    /// <summary>
    /// The player's experience is committed first, the guild takes it after (one transaction): a crash in between
    /// loses the donation and never creates experience. What the guild did not take is given back.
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

        var levelBefore = guild.Level;
        // only what fits up to the maximum level is charged
        amount = Math.Min(amount, GuildManager.Absorb(_experienceManager, guild.Level, guild.Experience, amount).Used);
        if (amount == 0)
        {
            player.SendText(Texts.Guild.MaxLevel);
            return;
        }

        // no await between the check and the charge: two packets of the player cannot spend the same experience
        if (player.Player.GuildId != guildId || player.Player.Experience < amount) return;
        player.SetPoint(EPoint.EXPERIENCE, player.Player.Experience - amount);
        player.SendPoints();
        try
        {
            await player.SavePlayerCommittedAsync();
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            return; // refused or stopped: the session is ending and the guild got nothing
        }

        uint taken;
        try
        {
            taken = await _guildManager.AddExperienceAsync(player.Player.Id, guildId, amount, token);
        }
        catch (WriteOutcomeUnknownException)
        {
            // the guild may have it: giving it back could make the experience twice
            _logger.LogError("Guild experience of player {PlayerId} may or may not have been written", player.Player.Id);
            return;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The guild did not take the experience of player {PlayerId}", player.Player.Id);
            taken = 0; // failed before its commit: nothing was written, so it is given back
        }

        if (taken < amount)
        {
            // left the guild meanwhile, another donation filled the level, or the guild failed: not charged
            player.SetPoint(EPoint.EXPERIENCE, player.Player.Experience + (amount - taken));
            player.SendPoints();
            try
            {
                await player.SavePlayerCommittedAsync();
            }
            catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException or WriteOutcomeUnknownException)
            {
                _logger.LogError(e, "Giving back {Amount} guild experience to player {PlayerId} was not saved",
                    amount - taken, player.Player.Id);
                return;
            }
        }

        if (taken == 0) return;
        guild = await _guildManager.GetGuildByIdAsync(guildId, token);
        if (guild is null || player.Map is not { } map) return;
        foreach (var p in map.World.GetGuildMembers(guildId))
        {
            p.Connection.SendGuildInfo(guild);
            if (guild.Level != levelBefore) p.Connection.SendGuildSkillList(guild); // the new points and the full spirit
        }
    }
}
