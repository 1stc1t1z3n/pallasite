using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Guild skills, points and spirit (docs/design/guilds/guilds.md). Only refusals and the cast are said: the guild window shows the rest</summary>
    public static class GuildSkill
    {
        public static readonly Text NotLeader = new("guild-skill.not-leader",
            "[Guild] Só o líder da Guild pode subir as habilidades.",
            "[Guild] Only the guild leader can raise the skills.");

        public static readonly Text NoPoint = new("guild-skill.no-point",
            "[Guild] A Guild não tem pontos livres, ou essa habilidade já está no nível máximo.",
            "[Guild] The guild has no free point, or that skill is already at its maximum level.");

        public static readonly Text NotAllowed = new("guild-skill.not-allowed",
            "[Guild] O teu cargo não pode usar as habilidades da Guild.",
            "[Guild] Your rank cannot use the guild's skills.");

        public static readonly Text NotLearned = new("guild-skill.not-learned",
            "[Guild] A Guild ainda não aprendeu essa habilidade.",
            "[Guild] The guild has not learned that skill yet.");

        public static readonly Text NotAtWar = new("guild-skill.not-at-war",
            "[Guild] As habilidades da Guild só se usam durante uma guerra de Guilds.",
            "[Guild] The guild's skills can only be used during a guild war.");

        public static readonly Text NotNow = new("guild-skill.not-now",
            "[Guild] Não podes usar as habilidades da Guild montado, transformado, atordoado ou morto.",
            "[Guild] You cannot use the guild's skills while riding, transformed, stunned or dead.");

        public static readonly Text NotReady = new("guild-skill.not-ready",
            "[Guild] A Guild ainda não pode usar essa habilidade outra vez.",
            "[Guild] The guild cannot use that skill again yet.");

        public static readonly Text NoSpirit = new("guild-skill.no-spirit",
            "[Guild] A Guild não tem espírito suficiente ({0} necessário).",
            "[Guild] The guild does not have enough spirit ({0} needed).");

        public static readonly Text NoReceiver = new("guild-skill.no-receiver",
            "[Guild] Nenhum membro da Guild está em condições de receber o efeito.",
            "[Guild] No guild member is able to receive the effect.");

        public static readonly Text Cast = new("guild-skill.cast",
            "[Guild] {0} usou {1}.",
            "[Guild] {0} used {1}.");

        public static readonly Text CastNoSpeed = new("guild-skill.cast-no-speed",
            "[Guild] {0} usou {1} (os membros transformados não recebem as velocidades).",
            "[Guild] {0} used {1} (transformed members do not get the speeds).");

        public static readonly Text SpiritFull = new("guild-skill.spirit-full",
            "[Guild] O espírito da Guild já está cheio.",
            "[Guild] The guild's spirit is already full.");

        public static readonly Text NotEnoughYang = new("guild-skill.not-enough-yang",
            "[Guild] Não tens yang suficiente para pagar o espírito.",
            "[Guild] You do not have enough yang to pay for the spirit.");

        public static readonly Text Filled = new("guild-skill.filled",
            "[Guild] Pagaste {0} yang e o espírito da Guild subiu {1}.",
            "[Guild] You paid {0} yang and the guild's spirit rose by {1}.");

        public static readonly Text TryAgain = new("guild-skill.try-again",
            "[Guild] O espírito da Guild mudou entretanto: nada foi cobrado, tenta outra vez.",
            "[Guild] The guild's spirit changed meanwhile: nothing was charged, try again.");

        private static readonly Text Name0 = new("guild-skill.name-0", "Sangue do Deus Dragão", "Blood of the Dragon God");
        private static readonly Text Name1 = new("guild-skill.name-1", "Bênção do Deus Dragão", "Benediction of the Dragon God");
        private static readonly Text Name2 = new("guild-skill.name-2", "Armadura Sagrada", "Holy Armour");
        private static readonly Text Name3 = new("guild-skill.name-3", "Aceleração", "Acceleration");
        private static readonly Text Name4 = new("guild-skill.name-4", "Ira do Deus Dragão", "Wrath of the Dragon God");
        private static readonly Text Name5 = new("guild-skill.name-5", "Auxílio de Conjuração", "Casting Aid");

        /// <summary>The name of skill <paramref name="index"/> (0 to 5)</summary>
        public static Text Name(int index) => index switch { 0 => Name0, 1 => Name1, 2 => Name2, 3 => Name3, 4 => Name4, _ => Name5 };
    }
}
