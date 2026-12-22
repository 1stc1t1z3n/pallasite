using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The roles of a party (BAL-13); {0} is a player's name or a number</summary>
    public static class PartyRole
    {
        public static readonly Text AttackerGiven = new("party.attacker-given",
            "<Grupo> {0} é agora atacante do grupo.",
            "<Party> {0} is now an attacker of the party.");

        public static readonly Text AttackerTaken = new("party.attacker-taken",
            "<Grupo> {0} deixou de ser atacante do grupo.",
            "<Party> {0} is no longer an attacker of the party.");

        public static readonly Text AttackersFull = new("party.attackers-full",
            "<Grupo> O grupo só pode ter {0} atacantes.",
            "<Party> The party can only have {0} attackers.");

        public static readonly Text TooFast = new("party.role-too-fast",
            "<Grupo> Espera um segundo antes de mudar outro papel.",
            "<Party> Wait a second before changing another role.");

        public static readonly Text NotAvailable = new("party.role-not-available",
            "<Grupo> Este papel ainda não está disponível.",
            "<Party> This role is not available yet.");
    }
}
