using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Skills;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.Persistence.Extensions;

public static class QueryExtensions
{
    public static IQueryable<PlayerData> SelectPlayerData(this IQueryable<Player> query)
    {
        return query.Select(x => new PlayerData
        {
            Id = x.Id,
            AccountId = x.AccountId,
            Name = x.Name,
            PlayerClass = (EPlayerClassGendered)x.PlayerClass,
            SkillGroup = (ESkillGroup)x.SkillGroup,
            PlayTime = x.PlayTime,
            Level = x.Level,
            Experience = x.Experience,
            Gold = x.Gold,
            St = x.St,
            Ht = x.Ht,
            Dx = x.Dx,
            Iq = x.Iq,
            PositionX = x.PositionX,
            PositionY = x.PositionY,
            Health = x.Health,
            Mana = x.Mana,
            Stamina = x.Stamina,
            BodyPart = x.BodyPart,
            HairPart = x.HairPart,
            SashPart = x.SashPart,
            GrandMasterNextReadTime = x.GrandMasterNextReadTime,
            GivenStatusPoints = x.GivenStatusPoints,
            AvailableStatusPoints = x.AvailableStatusPoints,
            AvailableSkillPoints = x.AvailableSkillPoints,
            RandomHp = x.RandomHp,
            RandomSp = x.RandomSp,
            Alignment = x.Alignment,
            StatResetCount = x.StatResetCount,
            MustChangeName = x.MustChangeName,
            NameChangedAt = x.NameChangedAt,
            HorseLevel = x.HorseLevel,
            HorseName = x.HorseName,
            HorseNameUntil = x.HorseNameUntil,
            HorseTestDay = x.HorseTestDay,
            HorseHealth = x.HorseHealth,
            HorseStamina = x.HorseStamina,
            HorseOutMs = x.HorseOutMs,
            HorseOutSince = x.HorseOutSince,
            HorseStaminaAt = x.HorseStaminaAt,
            BlockMode = x.BlockMode,
            Empire = x.Empire,
            Slot = x.Slot,
            Shape = x.Shape,
            GuildId = x.GuildId
        });
    }

    public static IQueryable<Skill> SelectPlayerSkill(this IQueryable<PlayerSkill> query)
    {
        return query.Select(x => new Skill
        {
            PlayerId = x.PlayerId,
            SkillId = (ESkill)x.SkillId,
            MasterType = x.MasterType,
            Level = (ESkillLevel)x.Level,
            NextReadTime = x.NextReadTime,
            ReadsRequired = x.ReadsRequired,
            GrandMasterReads = x.GrandMasterReads,
        });
    }

    public static IQueryable<GuildData> SelectData(this IQueryable<Guild> query)
    {
        // Members and Ranks are two collections: one query each, or Development throws MultipleCollectionIncludeWarning
        return query.AsSplitQuery().Select(x => new GuildData
        {
            Id = x.Id,
            Name = x.Name,
            Level = x.Level,
            Experience = x.Experience,
            Gold = x.Gold,
            LadderPoints = x.LadderPoints,
            SkillLevels = new[] { x.SkillBlood, x.SkillBenediction, x.SkillArmour, x.SkillAcceleration, x.SkillWrath, x.SkillCasting }.ToImmutableArray(),
            Spirit = x.Spirit,
            Wins = x.Wins,
            Draws = x.Draws,
            Losses = x.Losses,
            OwnerId = x.OwnerId,
            HasLand = x.Land != null,
            MaxMemberCount = GuildConstants.MaxMembers(x.Level, x.Land == null ? 0 : x.Land.Buildings.Max(b => (int?)b.Level) ?? 0), // the rule, not the column
            Members = x.Members.Select(member => new GuildMemberData
            {
                Id = member.Player.Id,
                Name = member.Player.Name,
                Level = member.Player.Level,
                Class = (EPlayerClassGendered)member.Player.PlayerClass,
                SpentExperience = member.SpentExperience,
                Rank = member.RankPosition,
                IsLeader = member.IsLeader
            }).ToImmutableArray(),
            Ranks = x.Ranks.Select(rank => new GuildRankData
            {
                Position = rank.Position, Name = rank.Name, Permissions = rank.Permissions
            }).ToImmutableArray()
        });
    }

    public static IQueryable<ItemInstance> SelectInstance(this IQueryable<Item> query)
    {
        return query.Select(x => new ItemInstance
        {
            Id = x.Id,
            PlayerId = x.PlayerId,
            ItemId = x.ItemId,
            Window = (WindowType)x.Window,
            Position = x.Position,
            Count = x.Count,
            Bound = x.Bound,
            Sockets = new[] { x.Socket0, x.Socket1, x.Socket2 },
            Attributes = new[]
            {
                new ItemAttribute(x.AttrType0, x.AttrValue0), new ItemAttribute(x.AttrType1, x.AttrValue1),
                new ItemAttribute(x.AttrType2, x.AttrValue2), new ItemAttribute(x.AttrType3, x.AttrValue3),
                new ItemAttribute(x.AttrType4, x.AttrValue4), new ItemAttribute(x.AttrType5, x.AttrValue5),
                new ItemAttribute(x.AttrType6, x.AttrValue6)
            }
        });
    }
}