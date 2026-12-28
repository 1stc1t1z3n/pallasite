using CommandLine;
using Microsoft.Extensions.Logging;
using Pallasite.API.Game;
using Pallasite.API.Game.Types;
using Pallasite.Game.Extensions;
using Pallasite.Game.KingdomWar;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.Commands;

[Command("kingdomwar", "Leads the kingdom war: /kingdomwar announce <minutes> | open | status | close | stop")]
internal sealed class KingdomWarCommand(KingdomWarService war, ILogger<KingdomWarCommand> logger) : ICommandHandler<KingdomWarCommandOptions>
{
    public Task ExecuteAsync(CommandContext<KingdomWarCommandOptions> context)
    {
        var player = context.Player;
        if (!war.IsOn)
        {
            player.SendText(Texts.KingdomWar.Off);
            return Task.CompletedTask;
        }

        var action = context.Arguments.Action?.ToLowerInvariant();
        var before = war.State;
        var refusal = action switch
        {
            "announce" => war.Announce(context.Arguments.Minutes),
            "open" => war.Open(),
            "close" => war.Close(),
            "stop" => war.Stop(),
            "status" => war.Current is null ? Texts.KingdomWar.NotOpen : null,
            _ => Texts.KingdomWar.Usage,
        };
        if (refusal != Texts.KingdomWar.Usage)
            logger.LogInformation("Kingdom war: {Who} (account {Account}) used {Action}: {Before} -> {After}", player.Name, player.Player.AccountId, action, before, war.State); // the time is the log's

        if (refusal is null && action != "status")
            GmCommandChange.Note(action == "announce" ? $"war announced in {context.Arguments.Minutes} min" : $"war: {before} -> {war.State}");

        if (refusal is not null)
        {
            player.SendText(refusal);
        }
        else if (action == "status" && war.Current is { } run)
        {
            player.SendText(Texts.KingdomWar.Status, [(run.SignUpOpen ? Texts.KingdomWar.IsOpen : Texts.KingdomWar.IsClosed).Format(player.Language),
                run.Of(EEmpire.SHINSOO), war.Inside(run, EEmpire.SHINSOO), run.Of(EEmpire.CHUNJO), war.Inside(run, EEmpire.CHUNJO),
                run.Of(EEmpire.JINNO), war.Inside(run, EEmpire.JINNO)]);
        }

        return Task.CompletedTask;
    }
}

internal sealed class KingdomWarCommandOptions
{
    [Value(0)] public string? Action { get; set; }
    [Value(1)] public int Minutes { get; set; }
}
