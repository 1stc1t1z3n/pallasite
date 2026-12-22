using System.Diagnostics;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.API.Core.Models;

[DebuggerDisplay("{Name} ({Id})")]
public class SkillData
{
    public required ESkill Id { get; set; }

    /// <summary>
    /// The number of the row in the table. Same as <see cref="Id"/> for the skills of the players (0 to 255); a skill of the monsters has a higher one
    /// (<see cref="Id"/> is a byte there and stays <see cref="ESkill.UNKNOWN"/>)
    /// </summary>
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public ESkillCategoryType Type { get; set; }
    public short LevelStep { get; set; }
    public short MaxLevel { get; set; }
    public short LevelLimit { get; set; }
    public string PointOn { get; set; } = "0";
    public EApplyType PointOnType { get; set; } = EApplyType.NONE;
    public string PointPoly { get; set; } = "";
    public string SpCostPoly { get; set; } = "";
    public string DurationPoly { get; set; } = "";
    public string DurationSpCostPoly { get; set; } = "";
    public string CooldownPoly { get; set; } = "";
    public string MasterBonusPoly { get; set; } = "";

    /// <summary>SP cost from grand master up; empty means the normal <see cref="SpCostPoly"/>.</summary>
    public string GrandMasterAddSpCostPoly { get; set; } = "";
    public string AttackGradePoly { get; set; } = "";
    public ESkillFlags Flags { get; set; }
    public EAffectFlags AffectFlag { get; set; } = EAffectFlags.YMIR;
    public string PointOn2 { get; set; } = "None";
    public EApplyType PointOnType2 { get; set; } = EApplyType.NONE;
    public string PointPoly2 { get; set; } = "";
    public string DurationPoly2 { get; set; } = "";
    public EAffectFlags AffectFlag2 { get; set; } = EAffectFlags.YMIR;
    public int PrerequisiteSkillVnum { get; set; }
    public int PrerequisiteSkillLevel { get; set; }
    public ESkillType SkillType { get; set; } = ESkillType.NORMAL;
    public short MaxHit { get; set; }
    public string SplashAroundDamageAdjustPoly { get; set; } = "1";
    public int TargetRange { get; set; } = 1000;
    public uint SplashRange { get; set; }
}