using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// What a quiz hall refuses, to players and watchers alike (docs/design/events/quiz-event.md, section 2)
public partial class PlayerEntity
{
    internal bool InQuiz => Map is Pallasite.Game.World.Map { ForQuiz: true };

    /// <summary>True, with a line, when he is in a quiz hall</summary>
    internal bool RefuseInQuiz()
    {
        if (!InQuiz) return false;
        this.SendText(Texts.Quiz.NotHere);
        return true;
    }
}
