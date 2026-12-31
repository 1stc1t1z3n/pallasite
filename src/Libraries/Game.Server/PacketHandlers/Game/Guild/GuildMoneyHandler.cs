using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Commands;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

/// <summary>
/// The guild's money (docs/design/guilds/guild-land.md): any member deposits, only the owner withdraws. The player's yang and the guild's money are
/// written together (<c>WriteBehindQueue.MoveGuildMoneyAsync</c>): both or neither
/// </summary>
public class GuildMoneyHandler : IGamePacketHandler<GuildDepositMoney>, IGamePacketHandler<GuildWithdrawMoney>
{
    private readonly IGuildManager _guildManager;
    private readonly GuildOptions _options;
    private readonly ILogger<GuildMoneyHandler> _logger;

    public GuildMoneyHandler(IGuildManager guildManager, IOptions<GameOptions> options, ILogger<GuildMoneyHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Guild;
        _guildManager = guildManager;
        _logger = logger;
    }

    public Task ExecuteAsync(GamePacketContext<GuildDepositMoney> ctx, CancellationToken token = default) =>
        MoveAsync(ctx.Connection.Player, ctx.Packet.Money, deposit: true, token);

    public Task ExecuteAsync(GamePacketContext<GuildWithdrawMoney> ctx, CancellationToken token = default) =>
        MoveAsync(ctx.Connection.Player, ctx.Packet.Money, deposit: false, token);

    private async Task MoveAsync(IPlayerEntity? who, uint amount, bool deposit, CancellationToken token)
    {
        if (who is not PlayerEntity player || player.WriteBehind is null || amount == 0) return;
        if (player.Player.GuildId is not { } guildId)
        {
            player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        // what follows reads and writes the database, so it has a pace, as the donations
        var now = player.UtcNow;
        if (now < player.GuildMoneyUntil)
        {
            player.SendText(Texts.Guild.TooFast);
            return;
        }

        player.GuildMoneyUntil = now.AddSeconds(_options.DonationCommandSeconds);
        if (!await player.IsStillMemberAsync(_guildManager, token)) return;
        var guild = await _guildManager.GetGuildByIdAsync(guildId, token);
        if (guild is null) return;
        if (Refusal(player, guild, amount, deposit) is { } no)
        {
            player.SendText(no);
            return;
        }

        // no await from here to the charge: two packets of the player cannot spend the same yang
        if (player.Player.GuildId != guildId) return;
        if (player.WhyNot(Activity.Found) is { } why)
        {
            if (why.Text is { } text) player.SendText(text);
            return;
        }

        var money = new GuildMoney(Guid.NewGuid(), guildId, deposit ? amount : -(long)amount, _options.MaxMoney, now.UtcDateTime);
        if (!await WriteAsync(player, money, token)) return;

        player.SendPoints();
        player.SendText(deposit ? Texts.Guild.MoneyDeposited : Texts.Guild.MoneyWithdrawn, amount);
        _logger.LogInformation("Guild money: player {PlayerId} {Way} {Amount} yang, guild {GuildId}", player.Player.Id,
            deposit ? "deposited" : "withdrew", amount, guildId);
        try
        {
            if (!deposit) await WarnTheStaffAsync(player, money, token);
            await TellAsync(player, guildId, token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // the money has moved; a window that was not refreshed is refreshed when it is next asked for
            _logger.LogWarning(e, "A change of the money of guild {GuildId} was made and could not be told", guildId);
        }
    }

    /// <summary>Why this cannot be done with the guild and the player as they are; null when it can</summary>
    private Text? Refusal(PlayerEntity player, GuildData guild, uint amount, bool deposit)
    {
        if (deposit)
        {
            if (player.Player.Gold < amount) return Texts.Guild.MoneyNotEnoughYang;
            return (ulong)guild.Gold + amount > _options.MaxMoney ? Texts.Guild.MoneyFull : null;
        }

        if (guild.OwnerId != player.Player.Id) return Texts.Guild.MoneyNotOwner;
        if (guild.Gold < amount) return Texts.Guild.MoneyNotEnough;
        return YangLimit.RefusesAdding(player.Player.Gold, amount) ? Texts.Guild.MoneyTooRich : null;
    }

    /// <summary>True when the change is in the database; the player's yang is then as it says</summary>
    private async Task<bool> WriteAsync(PlayerEntity player, GuildMoney money, CancellationToken token)
    {
        var amount = (uint)Math.Abs(money.Amount);
        var deposit = money.Amount > 0;
        var unknown = false;
        using var move = MoveScope.Begin(deposit ? MoveReason.GuildDeposit : MoveReason.GuildWithdraw);
        // held as every yang unit is: no other row of the player is written, and his logout waits, until the answer is known
        player.BeginYang();
        try
        {
            // a deposit leaves the bag now, a withdrawal enters it when the write is known; meanwhile its room is kept
            if (deposit) player.SetPoint(EPoint.GOLD, player.Player.Gold - amount);
            else player.YangComing = amount;
            Task written;
            using (player.AssemblingYang()) written = player.MoveGuildMoneyAsync(money);
            await written;
            if (!deposit) player.SetPoint(EPoint.GOLD, player.Player.Gold + amount);
        }
        catch (StorageConflictException)
        {
            if (deposit) GiveBack(player, amount);
            // the guild changed since the read: say how, from what it is now
            if (await player.IsStillMemberAsync(_guildManager, token) &&
                await _guildManager.GetGuildByIdAsync(money.GuildId, token) is { } now)
            {
                player.SendText(Refusal(player, now, amount, deposit) ?? Texts.Guild.MoneyRefused);
            }

            return false;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException or WriteOutcomeUnknownException)
        {
            if (player.KnownNotWritten(e, committing: true, "guild money"))
            {
                if (deposit) GiveBack(player, amount);
            }
            else unknown = true; // nothing of the player is written again: the next login reads what the database has

            return false;
        }
        finally
        {
            player.YangComing = 0;
            player.EndYang(unknown);
        }

        return true;
    }

    private static void GiveBack(PlayerEntity player, uint amount)
    {
        player.SetPoint(EPoint.GOLD, player.Player.Gold + amount);
        player.SendPoints();
    }

    /// <summary>
    /// When what was taken from a guild in the last 24 hours passes <see cref="GuildOptions.MoneyWarningYang"/> (0: never), the staff who are
    /// playing are told, with a line in the log: once, by the withdrawal that passed it. It stops nothing: a person looks
    /// </summary>
    private async Task WarnTheStaffAsync(PlayerEntity player, GuildMoney money, CancellationToken token)
    {
        var limit = _options.MoneyWarningYang;
        if (limit == 0) return;
        using var scope = player.Services.CreateScope();
        var (guildId, since) = (money.GuildId, money.At.AddHours(-24));
        var sum = -await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMoneyMoves
            .Where(x => x.GuildId == guildId && x.At > since && x.Amount < 0).SumAsync(x => x.Amount, token);
        if (sum < limit || sum + money.Amount >= limit) return; // not there yet, or told already

        _logger.LogWarning("Guild money: {Sum} yang taken from guild {GuildId} in 24 hours, the last by player {PlayerId}", sum, guildId, player.Player.Id);
        if (player.Map?.World is not { } world || player.Services.GetService<ICommandManager>() is not { } commands) return;
        foreach (var staff in world.GetPlayers().OfType<PlayerEntity>().Where(x => commands.CanUseCommand(x, "gstate")))
            staff.SendText(Texts.Guild.MoneyWarning, player.Name, sum, guildId);
    }

    /// <summary>The window of every member here, and a refresh announced to the other processes</summary>
    internal static async Task TellAsync(PlayerEntity player, uint guildId, CancellationToken token = default)
    {
        using var scope = player.Services.CreateScope(); // not the player's: a read of his may be running
        var guild = await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildByIdAsync(guildId, token);
        if (guild is not null && player.Map?.World is { } world)
        {
            foreach (var member in world.GetGuildMembers(guildId)) member.Connection.SendGuildInfo(guild);
        }

        if (player.Services.GetService<IGuildSync>() is { } sync) await sync.AnnounceChangedAsync(guildId, 0);
    }
}
