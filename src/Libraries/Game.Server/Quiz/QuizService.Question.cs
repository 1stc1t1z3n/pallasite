using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quiz;

// One question at a time, started by staff: shown, a warning, judged once by where each player stands, the wrong ones moved
public sealed partial class QuizService
{
    private const int WarnSeconds = 15, JudgeSeconds = 25, MoveSeconds = 30;

    // the walk to the stands is shared out over ticks: each one is shown again to everybody near, too much for one tick with a full hall
    internal const int MovedPerTick = 20; // every mass move of an event: this one and the kingdom war's end

    /// <summary>The question that is being asked. A skip or the end drops it, so it can never judge anything afterwards</summary>
    internal sealed class Asked(QuizQuestion question, long at)
    {
        public QuizQuestion Question { get; } = question;
        /// <summary>On the server's monotonic clock</summary>
        public long At { get; } = at;
        public bool Warned { get; set; }
        public bool Judged { get; set; }

        /// <summary>Who was in the hall on the wrong ground at the judging and still waits to be moved to the stands</summary>
        public List<uint> Wrong { get; } = [];
    }

    /// <summary>Asks the next question, drawn among those not asked in this run; null when it did, otherwise why not</summary>
    internal Text? Ask(PlayerEntity staff)
    {
        if (Current is not { } run) return Texts.Quiz.NotOpen;
        if (run.EndingAt is not null) return Texts.Quiz.Ending;
        if (run.EntryOpen) return Texts.Quiz.EntryStillOpen;
        if (run.Asking is not null) return Texts.Quiz.QuestionRunning;
        var left = Enumerable.Range(0, File.Questions.Count).Where(i => !run.Used.Contains(i)).ToArray();
        if (left.Length == 0) return Texts.Quiz.NoMoreQuestions;
        var index = left[RandomNumberGenerator.GetInt32(left.Length)];
        run.Used.Add(index);
        var question = File.Questions[index];
        run.Asking = new Asked(question, time.GetTimestamp());
        run.Pending = null; // a prize shown before this question is not confirmed after it

        var text = new TextPair(question.Pt, question.En);
        TellHall(run, language => text.For(language));
        if (staff.Map != run.Hall) Notice(staff, text.For(staff.Language));
        return null;
    }

    internal Text? Skip()
    {
        if (Current is not { } run) return Texts.Quiz.NotOpen;
        if (run.Asking is not { Judged: false }) return Texts.Quiz.NoQuestion;
        run.Asking = null;
        TellHall(run, language => Texts.Quiz.Skipped.Format(language));
        return null;
    }

    /// <summary>The clocks of the question and of the end; on the tick</summary>
    internal void Update()
    {
        if (Current is not { } run) return;
        if (run.EndingAt is { } ending)
        {
            if (time.GetElapsedTime(ending).TotalSeconds >= EndSeconds) Stop();
            return;
        }

        if (run.Asking is not { } asked) return;
        var seconds = time.GetElapsedTime(asked.At).TotalSeconds;
        if (!asked.Warned && seconds >= WarnSeconds)
        {
            asked.Warned = true;
            if (seconds < JudgeSeconds) TellHall(run, language => Texts.Quiz.TenSeconds.Format(language));
        }

        if (!asked.Judged && seconds >= JudgeSeconds) Judge(run, asked);
        if (asked.Judged && seconds >= MoveSeconds)
        {
            MoveToTheStands(run, asked.Wrong);
            if (asked.Wrong.Count == 0) run.Asking = null; // until the last one stands outside, no new question
        }
    }

    private void Judge(Run run, Asked asked)
    {
        asked.Judged = true;
        if (services.GetRequiredService<IWorld>() is not World.World world) return;
        var right = asked.Question.Yes == true ? Options.AreaO : Options.AreaX;
        var (cornerX, cornerY) = DungeonManager.Corner(run.Hall, 0, 0);
        foreach (var (account, id) in run.Players.ToArray())
        {
            var player = world.GetPlayerByPid(id) as PlayerEntity;
            if (player?.Map != run.Hall)
            {
                // gone: out, and his way back into the hall with him
                run.Players.Remove(account);
                if (world.PlaceOf(id)?.Map == run.Hall) world.RemovePlace(id);
            }
            else if (!right.Holds(player.PositionX - cornerX, player.PositionY - cornerY))
            {
                run.Players.Remove(account);
                asked.Wrong.Add(id);
            }
        }

        run.Judged = true;
        var answer = asked.Question.Yes == true ? "O" : "X";
        TellHall(run, language => Texts.Quiz.Answer.Format(language, answer, run.Players.Count));
    }

    private void MoveToTheStands(Run run, List<uint> wrong)
    {
        var world = services.GetRequiredService<IWorld>();
        for (var moved = 0; moved < MovedPerTick && wrong.Count > 0; moved++)
        {
            var id = wrong[^1];
            wrong.RemoveAt(wrong.Count - 1);
            // gone, on his way out or dead while he waited: left where he is
            if (world.GetPlayerByPid(id) is not PlayerEntity { Dead: false, WarpTo: null } player || player.Map != run.Hall) continue;
            var (x, y) = InTheStands(run);
            player.PlaceAt(x, y);
        }
    }

    private (int X, int Y) InTheStands(Run run)
    {
        var stands = Options.Stands[RandomNumberGenerator.GetInt32(Options.Stands.Count)];
        var (x, y) = DungeonManager.Corner(run.Hall, stands.X, stands.Y);
        return (x + RandomNumberGenerator.GetInt32(stands.Width * 100), y + RandomNumberGenerator.GetInt32(stands.Height * 100));
    }

    private void TellHall(Run run, Func<Language, string> line)
    {
        foreach (var player in services.GetRequiredService<IWorld>().GetPlayers())
        {
            if (player.Map == run.Hall) Notice(player, line(player.Language));
        }
    }

    private static void Notice(IPlayerEntity player, string message) =>
        player.Connection.Send(new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Message = message });
}
