using Pallasite.API.Core.Models;
using Pallasite.API.Game.Skills;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Skills;

#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a fixed one in tests (S1-81)

/// <summary>
/// The training of a grand master skill with a soul stone (<see cref="PlayerSkills.ReadGrandMaster"/>): one action of the engine for the script that talks to the
/// player (<c>choose skill</c> and <c>train skill</c>, content/quests/soul_stone.quest). The stone is used up whether it works or not; one wait of 8 to 12 hours for
/// every skill, skipped once by <see cref="PlayerSkills.NoBookDelayAffect"/> (the exorcism scroll), which the training then uses up
/// </summary>
internal static class GrandMasterTraining
{
    /// <summary>What the player chose, as it was then: the training happens at this level and this cost, or not at all</summary>
    /// <param name="Cost">null: his alignment is too low for it</param>
    internal sealed record Choice(ESkill Skill, ESkillLevel Level, (int Need, bool Doubled, bool GoesNegative)? Cost);

    /// <param name="skill">One of <see cref="PlayerSkills.GrandMasterSkills"/></param>
    public static Choice Choose(PlayerEntity player, ESkill skill)
    {
        var level = player.Skills[skill]!.Level;
        return new Choice(skill, level, Alignment.Cost(player, level));
    }

    /// <summary>The alignment as the player sees it</summary>
    public static int AlignmentOf(PlayerEntity player) => player.Alignment / 10;

    /// <summary>The wait after the last training is over, or a scroll that is on skips it</summary>
    public static bool Ready(PlayerEntity player) => !Waiting(player, DateTimeOffset.UtcNow.ToUnixTimeSeconds()) || player.HasAffect(PlayerSkills.NoBookDelayAffect);

    private static bool Waiting(PlayerEntity player, long now) => now < player.Player.GrandMasterNextReadTime;

    /// <summary>Still this stack, in the bag, not held (expired or in the sash window)</summary>
    public static bool Usable(PlayerEntity player, ItemInstance stone) =>
        stone.Count > 0 && stone.Window == WindowType.INVENTORY && stone.Position < player.Inventory.Size &&
        ReferenceEquals(player.Inventory.GetItem((ushort)stone.Position), stone) && !player.IsHeld(stone);

    /// <summary>The grade the players see: 1 to 10, and 11 for a perfect master</summary>
    public static int GradeOf(ESkillLevel level) => level - ESkillLevel.GRAND_MASTER_G1 + 1;

    /// <summary>The names of the skill table are not in the player's language, so it is the enum's, in words</summary>
    public static string NameOf(ESkill skill) => string.Join(' ', skill.ToString().Split('_').Select(w => w[0] + w[1..].ToLowerInvariant()));

    /// <summary>
    /// One stone, the training (the skill, the wait, the alignment) and the affects it uses up in one unit (#181): a crash keeps all or none, and if the database
    /// refuses (dead letter) everything stays and this throws. The player's answers took time, so everything is asked again here first
    /// </summary>
    /// <returns>Whether the grade went up; null: he cannot train this now, and nothing changed</returns>
    public static async Task<bool?> TrainAsync(PlayerEntity player, ItemInstance stone, Choice chosen)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var waiting = Waiting(player, now);
        if (player.Skills is not PlayerSkills skills || chosen.Cost is not { } cost || !Usable(player, stone) ||
            skills[chosen.Skill]?.Level != chosen.Level || !skills.GrandMasterSkills().Contains(chosen.Skill) ||
            waiting && !player.HasAffect(PlayerSkills.NoBookDelayAffect) || Alignment.Cost(player, chosen.Level) != cost)
        {
            return null;
        }

        uint[] usedUp =
        [
            .. waiting ? [PlayerSkills.NoBookDelayAffect] : Array.Empty<uint>(),
            .. player.HasAffect(PlayerSkills.BookReadBonusAffect) ? [PlayerSkills.BookReadBonusAffect] : Array.Empty<uint>(),
        ];
        var skill = (Skill)skills[chosen.Skill]!;
        var before = (skill.Level, skill.MasterType, skill.ReadsRequired, skill.NextReadTime, skill.GrandMasterReads,
            player.Player.GrandMasterNextReadTime);
        var up = false;
        var charged = 0;
        await player.UseOneAsync(stone,
            usedUp.Length == 0 ? null : [.. player.AffectsToSave().Where(x => !usedUp.Contains(x.Type))],
            () =>
            {
                player.Player.GrandMasterNextReadTime = (int)now + player.Random.Next(8, 13) * 3600;
                up = skills.ReadGrandMaster(chosen.Skill, now);
                charged = Alignment.Charge(player, cost.Need, up);
                player.SaveSkill(skill);
            },
            () =>
            {
                (skill.Level, skill.MasterType, skill.ReadsRequired, skill.NextReadTime, skill.GrandMasterReads,
                    player.Player.GrandMasterNextReadTime) = before;
                player.AddAlignment(-charged); // within the limits before the charge: back exactly
            });
        foreach (var type in usedUp) player.RemoveAffects(type); // already saved without them, with the stone
        return up;
    }

    /// <summary>
    /// The cost in alignment and the refusal, in the units the player sees: his internal alignment / 10, charged × 10. With
    /// need = 1000 + 500 × (level − 30):
    /// <list type="bullet">
    /// <item>refused when alignment &lt; −19000 + need; need doubled when the alignment is negative;</item>
    /// <item>a success costs need, a failure number(need / 3, need / 2).</item>
    /// </list>
    /// </summary>
    private static class Alignment
    {
        /// <returns>null: refused (too low)</returns>
        public static (int Need, bool Doubled, bool GoesNegative)? Cost(PlayerEntity player, ESkillLevel level)
        {
            var alignment = AlignmentOf(player);
            var need = 1000 + 500 * ((int)level - 30);
            if (alignment < -19000 + need) return null;
            return alignment < 0 ? (need * 2, true, false) : (need, false, alignment < need);
        }

        /// <summary>In the stone's write unit (UseOneAsync's effect): must not throw</summary>
        /// <returns>what the alignment changed by (internal units, clamped), for the undo</returns>
        public static int Charge(PlayerEntity player, int need, bool success)
        {
            var before = player.Alignment;
            player.AddAlignment(-10 * (success ? need : player.Random.Next(need / 3, need / 2 + 1)));
            return player.Alignment - before;
        }
    }
}
