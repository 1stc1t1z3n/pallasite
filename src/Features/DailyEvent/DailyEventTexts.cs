using Pallasite.API;

namespace Pallasite.Features.DailyEvent;

/// <summary>What the players read of the daily event</summary>
internal static class DailyEventTexts
{
    public static readonly Text Began = new("daily-event.began",
        "Começou o evento! Até às {1}, os monstros largam mais {0}% de itens.",
        "The event has begun! Until {1}, monsters drop {0}% more items.");

    public static readonly Text BeganOnSomeMaps = new("daily-event.began-on-some-maps",
        "Começou o evento! Até às {1}, os monstros de alguns mapas largam mais {0}% de itens.",
        "The event has begun! Until {1}, the monsters of some maps drop {0}% more items.");

    public static readonly Text Ended = new("daily-event.ended",
        "O evento acabou. Obrigado a todos!",
        "The event is over. Thank you all!");

    public static readonly Text IsOn = new("daily-event.is-on",
        "Há um evento a decorrer até às {0}.",
        "An event is running until {0}.");

    public static readonly Text IsOff = new("daily-event.is-off",
        "Não há nenhum evento a decorrer.",
        "No event is running.");

    public static readonly Text NoMinutesLeft = new("daily-event.no-minutes-left",
        "O evento de hoje só pode durar mais {0} minutos.",
        "Today's event has only {0} minutes left.");

    public static readonly Text Usage = new("daily-event.usage",
        "Uso: /event start [minutos, de 1 a 1440] | stop | status",
        "Usage: /event start [minutes, 1 to 1440] | stop | status");
}
