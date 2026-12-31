using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;

namespace Pallasite.Game.World.Entities;

// The music, night and snow (docs/design/social/marriage.md, section 5): command lines the client obeys. In a wedding hall the hall's mood
// stands; anywhere else it is the sky the staff set over the whole world (server flags, so it outlives a restart)
public partial class PlayerEntity
{
    private WeddingMood _mood;

    /// <summary>The server flags of the world's night and snow</summary>
    internal const string NightFlag = "night", SnowFlag = "xmas_snow";

    /// <summary>Every second and at the entry, on the tick: the hall's mood for who is in one, also for who came in after it was chosen; the world's sky anywhere else</summary>
    internal void TellTheMood() => ShowMood(Map is Pallasite.Game.World.Map { ForWedding: true } hall ? hall.Mood : WorldSky());

    /// <summary>What a character outside a hall sees, and takes with it out of one</summary>
    internal WeddingMood WorldSky() => (ServerFlags?.Get(NightFlag) == 1 ? WeddingMood.Night : WeddingMood.None) |
                                       (ServerFlags?.Get(SnowFlag) == 1 ? WeddingMood.Snow : WeddingMood.None);

    /// <summary>Tells the client what differs from what it was told. Also on every way out of the game or of the map, with the world's sky</summary>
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
