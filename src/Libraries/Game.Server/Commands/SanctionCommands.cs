using CommandLine;
using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Services;

namespace Pallasite.Game.Commands;

/// <summary>The commands that give a sanction (S2-50) and the one that lifts them; all go through <see cref="RankedSanctions"/>, which decides who may sanction whom</summary>
internal static class SanctionCommandHelper
{
    public static async Task ApplyAsync(CommandContext<SanctionOptions> ctx, RankedSanctions sanctions,
        TimeProvider time, SanctionKind kind, int minutes)
    {
        var target = ctx.Arguments.Target;
        if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(ctx.Arguments.Reason))
        {
            ctx.Player.SendText(Texts.Gm.SanctionUsage);
            return;
        }

        if (minutes < 0)
        {
            ctx.Player.SendText(Texts.Gm.MinutesNegative);
            return;
        }

        var account = await sanctions.FindAccountAsync(target);
        if (account is null)
        {
            ctx.Player.SendText(Texts.Gm.AccountNotFound);
            return;
        }

        var endsAt = minutes == 0 ? (DateTime?)null : time.GetUtcNow().UtcDateTime.AddMinutes(minutes);
        try
        {
            await sanctions.ApplyAsync(ctx.Player.Connection.AccountId, ctx.Player.Name, account.Value, kind,
                ctx.Arguments.Reason, endsAt);
            GmCommandChange.Note($"account {account}: {kind} {(endsAt is { } end ? $"until {end:u}" : "until lifted")}");
            ctx.Player.SendText(kind switch
            {
                SanctionKind.BAN => Texts.Gm.Banned,
                SanctionKind.MUTE => Texts.Gm.Muted,
                _ => Texts.Gm.Suspended,
            }, target);
        }
        catch (SanctionNotAllowedException e)
        {
            ctx.Player.SendText(e.Text);
        }
    }
}

public sealed class SanctionOptions
{
    [Value(0, Required = true)] public string? Target { get; set; }
    [Value(1)] public int Minutes { get; set; }
    [Value(2)] public string? Reason { get; set; }
}

public sealed class BanOptions
{
    [Value(0, Required = true)] public string? Target { get; set; }
    [Value(1)] public string? Reason { get; set; }
}

[Command("suspend", "Suspends an account: /suspend <account> <minutes, 0 until lifted> \"reason\"")]
public sealed class SuspendCommand(RankedSanctions sanctions, TimeProvider time)
    : ICommandHandler<SanctionOptions>
{
    public Task ExecuteAsync(CommandContext<SanctionOptions> ctx) =>
        SanctionCommandHelper.ApplyAsync(ctx, sanctions, time, SanctionKind.SUSPEND, ctx.Arguments.Minutes);
}

[Command("ban", "Bans an account until it is lifted: /ban <account> \"reason\"")]
public sealed class BanCommand(RankedSanctions sanctions, TimeProvider time) : ICommandHandler<BanOptions>
{
    public Task ExecuteAsync(CommandContext<BanOptions> ctx) =>
        SanctionCommandHelper.ApplyAsync(new CommandContext<SanctionOptions>(ctx.Player,
            new SanctionOptions { Target = ctx.Arguments.Target, Reason = ctx.Arguments.Reason }), sanctions, time,
            SanctionKind.BAN, 0);
}

[Command("mute", "Mutes an account in the chat: /mute <account> <minutes, 0 until lifted> \"reason\"")]
public sealed class MuteCommand(RankedSanctions sanctions, TimeProvider time)
    : ICommandHandler<SanctionOptions>
{
    public Task ExecuteAsync(CommandContext<SanctionOptions> ctx) =>
        SanctionCommandHelper.ApplyAsync(ctx, sanctions, time, SanctionKind.MUTE, ctx.Arguments.Minutes);
}

[Command("lift", "Lifts the suspensions, bans and mutes in force of an account: /lift <account> [\"reason\"]")]
public sealed class LiftSanctionCommand(RankedSanctions sanctions) : ICommandHandler<BanOptions>
{
    public async Task ExecuteAsync(CommandContext<BanOptions> ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.Arguments.Target))
        {
            ctx.Player.SendText(Texts.Gm.LiftUsage);
            return;
        }

        var account = await sanctions.FindAccountAsync(ctx.Arguments.Target);
        if (account is null)
        {
            ctx.Player.SendText(Texts.Gm.AccountNotFound);
            return;
        }

        try
        {
            var lifted = await sanctions.LiftAllAsync(ctx.Player.Connection.AccountId, ctx.Player.Name, account.Value,
                ctx.Arguments.Reason);
            GmCommandChange.Note($"account {account}: {lifted} sanctions lifted");
            ctx.Player.SendText(Texts.Gm.Lifted, lifted, ctx.Arguments.Target);
        }
        catch (SanctionNotAllowedException e)
        {
            ctx.Player.SendText(e.Text);
        }
    }
}
