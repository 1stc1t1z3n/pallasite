using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quiz;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("quiz", "Leads the quiz event: /quiz open | close | question | skip | prize <item> <count> | confirm | end | stop | status")]
internal sealed class QuizCommand(QuizService quiz) : ICommandHandler<QuizCommandOptions>
{
    public async Task ExecuteAsync(CommandContext<QuizCommandOptions> context)
    {
        var player = context.Player;
        if (!quiz.IsOn)
        {
            player.SendText(Texts.Quiz.Off);
            return;
        }

        var before = quiz.State;
        switch (context.Arguments.Action?.ToLowerInvariant())
        {
            case "prize":
                quiz.Offer(player, context.Arguments.Item, context.Arguments.Count);
                NoteChange(before);
                return;
            case "confirm":
                await quiz.ConfirmAsync(player);
                NoteChange(before);
                return;
        }

        var refusal = context.Arguments.Action?.ToLowerInvariant() switch
        {
            "open" => quiz.Open(),
            "close" => quiz.CloseEntry(),
            "question" => player is PlayerEntity staff ? quiz.Ask(staff) : Texts.Quiz.NeedsAPlayer,
            "skip" => quiz.Skip(),
            "end" => quiz.End(),
            "stop" => quiz.Stop(),
            "status" => quiz.Current is null ? Texts.Quiz.NotOpen : null,
            _ => Texts.Quiz.Usage,
        };
        NoteChange(before);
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
    }

    private void NoteChange(string before)
    {
        if (quiz.State != before) GmCommandChange.Note($"quiz: {before} -> {quiz.State}");
    }
}

internal sealed class QuizCommandOptions
{
    [Value(0)] public string? Action { get; set; }
    [Value(1)] public uint Item { get; set; }
    [Value(2)] public int Count { get; set; }
}
