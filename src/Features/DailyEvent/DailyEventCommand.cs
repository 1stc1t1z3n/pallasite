using System.Globalization;
using CommandLine;
using Pallasite.Game;
using Pallasite.API.Game;
using Pallasite.Game.Commands;

namespace Pallasite.Features.DailyEvent;

[Command("event", "Starts, stops or shows the daily event: /event start [minutes] | stop | status")]
internal sealed class DailyEventCommand(DailyEvent daily) : ICommandHandler<DailyEventCommandOptions>
{
    public Task ExecuteAsync(CommandContext<DailyEventCommandOptions> context)
    {
        var (player, arguments) = (context.Player, context.Arguments);
        var before = State();
        switch (arguments.Action?.ToLowerInvariant())
        {
            case "start" when arguments.Minutes is >= 1 and <= 1440:
                if (daily.Start(arguments.Minutes))
                {
                    GmCommandChange.Note($"daily event: {before} -> {State()}"); // everybody hears the start, the GM too
                    break;
                }

                if (daily.EndsAt is null) player.SendText(DailyEventTexts.NoMinutesLeft, daily.StaffMinutesLeft);
                else ShowStatus();
                break;
            case "stop":
                if (daily.Stop()) GmCommandChange.Note($"daily event: {before} -> {State()}");
                else ShowStatus();
                break;
            case "status":
                ShowStatus();
                break;
            default:
                player.SendText(DailyEventTexts.Usage);
                break;
        }

        return Task.CompletedTask;

        string State() => daily.EndsAt is { } until ? string.Create(CultureInfo.InvariantCulture, $"on until {until:u}") : "off";

        void ShowStatus()
        {
            if (daily.EndsAt is { } end) player.SendText(DailyEventTexts.IsOn, daily.Local(end));
            else player.SendText(DailyEventTexts.IsOff);
        }
    }
}

internal sealed class DailyEventCommandOptions
{
    [Value(0)] public string? Action { get; set; }
    [Value(1, Default = 60)] public int Minutes { get; set; }
}
