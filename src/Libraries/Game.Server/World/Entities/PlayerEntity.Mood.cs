using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;

namespace Pallasite.Game.World.Entities;

// The music, night and snow of a wedding hall (docs/design/marriage.md, section 5): command lines the client obeys
public partial class PlayerEntity
{
    private WeddingMood _mood;

    /// <summary>Every second, on the tick: the hall's mood for who is in one, also for who came in after it was chosen; normal anywhere else</summary>
    internal void TellTheMood() => ShowMood(Map is Pallasite.Game.World.Map { ForWedding: true } hall ? hall.Mood : WeddingMood.None);

    /// <summary>Tells the client what differs from what it was told. Also on every way out of the game or of the map, with none</summary>
    internal void ShowMood(WeddingMood mood)
    {
        var changed = mood ^ _mood;
        if (changed == WeddingMood.None) return;
        _mood = mood;
        if ((changed & WeddingMood.Music) != 0)
        {
            var file = Services.GetRequiredService<MarriageService>().Options.WeddingMusic;
            this.SendChatCommand($"PlayMusic {((mood & WeddingMood.Music) != 0 ? 1 : 0)} {file}");
        }

        if ((changed & WeddingMood.Night) != 0) this.SendChatCommand((mood & WeddingMood.Night) != 0 ? "DayMode dark" : "DayMode light");
        if ((changed & WeddingMood.Snow) != 0) this.SendChatCommand((mood & WeddingMood.Snow) != 0 ? "xmas_snow 1" : "xmas_snow 0");
    }
}
