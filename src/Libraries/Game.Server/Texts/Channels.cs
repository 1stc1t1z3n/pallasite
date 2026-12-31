using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The channels of the realm: <c>/channel</c> (docs/design/world/channels.md)</summary>
    public static class Channels
    {
        public static readonly Text Usage = new("channels.usage",
            "Para mudar de canal: /channel e o número.", "To change channel: /channel and the number.");

        public static readonly Text Here = new("channels.here", "Canal {0} ({1}): estás aqui.", "Channel {0} ({1}): you are here.");
        public static readonly Text Free = new("channels.free", "Canal {0} ({1}): normal.", "Channel {0} ({1}): normal.");
        public static readonly Text Busy = new("channels.busy", "Canal {0} ({1}): cheio de gente.", "Channel {0} ({1}): busy.");
        public static readonly Text Full = new("channels.full", "Canal {0} ({1}): lotado.", "Channel {0} ({1}): full.");
        public static readonly Text Closed = new("channels.closed", "Canal {0} ({1}): fechado.", "Channel {0} ({1}): closed.");

        public static readonly Text Unknown = new("channels.unknown", "Não há nenhum canal {0}.", "There is no channel {0}.");
        public static readonly Text Already = new("channels.already", "Já estás no canal {0}.", "You are already on channel {0}.");

        public static readonly Text NotKnown = new("channels.not-known",
            "Não foi possível falar com os outros canais. Tenta daqui a pouco.",
            "The other channels could not be reached. Try again in a moment.");

        public static readonly Text NotHere = new("channels.not-here",
            "Não podes mudar de canal aqui.", "You cannot change channel here.");

        public static readonly Text Dead = new("channels.dead",
            "Não podes mudar de canal enquanto estás morto.", "You cannot change channel while you are dead.");

        public static readonly Text Going = new("channels.going", "A mudar para o canal {0}.", "Changing to channel {0}.");
    }
}
