using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quiz;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("quiz", "Leads the quiz event: /quiz open | close | question | skip | stop | status")]
internal sealed class QuizCommand(QuizService quiz) : ICommandHandler<QuizCommandOptions>
{
    public Task ExecuteAsync(CommandContext<QuizCommandOptions> context)
    {
        var player = context.Player;
        if (!quiz.IsOn)
        {
            player.SendText(Texts.Quiz.Off);
            return Task.CompletedTask;
        }

        var refusal = context.Arguments.Action?.ToLowerInvariant() switch
        {
            "open" => quiz.Open(),
            "close" => quiz.CloseEntry(),
            "question" => player is PlayerEntity staff ? quiz.Ask(staff) : null,
            "skip" => quiz.Skip(),
            "stop" => quiz.Stop(),
            "status" => quiz.Current is null ? Texts.Quiz.NotOpen : null,
            _ => Texts.Quiz.Usage,
        };
        if (refusal is not null)
        {
            player.SendText(refusal);
        }
        else if (quiz.Current is { } run && string.Equals(context.Arguments.Action, "status", StringComparison.OrdinalIgnoreCase))
        {
            var inside = quiz.PlayersInside(run);
            var entry = (run.EntryOpen ? Texts.Quiz.EntryIsOpen : Texts.Quiz.EntryIsClosed).Format(player.Language);
            player.SendText(Texts.Quiz.Status, entry, inside, Math.Max(0, run.Hall.PlayerCount - inside));
        }

        return Task.CompletedTask;
    }
}

internal sealed class QuizCommandOptions
{
    [Value(0)] public string? Action { get; set; }
}
