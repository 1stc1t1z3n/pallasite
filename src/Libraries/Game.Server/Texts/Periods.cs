using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The periods of the configuration (docs/design/events/event-periods.md)</summary>
    public static class Periods
    {
        public static readonly Text Began = new("periods.began",
            "Começou um evento especial! Dura até {0}.",
            "A special event has begun! It lasts until {0}.");

        public static readonly Text Ended = new("periods.ended",
            "O evento especial acabou.",
            "The special event is over.");
    }
}
