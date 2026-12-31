using AwesomeAssertions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The attack of the character window includes the party's attacker bonus; it is looked at every 3 seconds, and the last value is the one that goes out</summary>
public class PartyAttackShownTests
{
    [Fact]
    public void ManyChangesInsideOneLook_GiveAtMostOnePacket_AndTheLastValueIsTheRightOne()
    {
        using var world = new TickWorld(mobs: 0, players: 2, firstPlayerId: 7);
        var (leader, attacker) = (world.Players[0], world.Players[1]);
        // the passives are given when the skills are loaded from the database, which this world has not
        typeof(Pallasite.Game.Skills.PlayerSkills).GetMethod("AssignDefaultPassiveSkills", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(leader.Skills, null);
        leader.Skills.SetLevel(ESkill.LEADERSHIP, ESkillLevel.MASTER_M1);
        attacker.PositionX = leader.PositionX;
        attacker.PositionY = leader.PositionY;
        var party = new PartyData
        {
            LeaderId = leader.Player.Id,
            Members = [new PartyMember(leader.Player.Id, leader.Name), new PartyMember(attacker.Player.Id, attacker.Name)],
            Roles = [new PartyRoleHolder(attacker.Player.Id, 2)],
        };
        leader.SetParty(party);
        attacker.SetParty(party);
        attacker.PartyBonus.Should().BeGreaterThan(0, $"the set-up works: online {attacker.FindOnline(leader.Player.Id) is not null} sameMap {ReferenceEquals(leader.Map, attacker.Map)} ids {leader.Player.Id},{attacker.Player.Id} skill {leader.Skills[ESkill.LEADERSHIP]?.Level}");
        var connection = world.Connections[1];
        // the first look of each player is within the first 3 seconds, from a start of its own
        for (var i = 0; i < 32; i++) world.Tick(100);
        connection.Log = [];

        // the leader goes in and out of range many times inside one look (3 s) of ticks, ending in range
        for (var i = 0; i < 9; i++)
        {
            leader.PositionX = attacker.PositionX + (i % 2 == 0 ? 6_000 : 0);
            world.Tick(100);
        }

        connection.Log.Count(t => t == typeof(CharacterPoints)).Should().BeLessThanOrEqualTo(1);
        leader.PositionX = attacker.PositionX + 6_000; // the last value is "out"
        for (var i = 0; i < 32; i++) world.Tick(100);
        connection.Log.Count(t => t == typeof(CharacterPoints)).Should().BeLessThanOrEqualTo(2);
        attacker.PartyBonus.Should().Be(0);
        attacker.GetPoint(EPoint.MIN_ATTACK_DAMAGE).Should().Be((uint)attacker.AttackBeforeVictim(attacker.GetMinDamage(), 1), "what the window last got is the value without the bonus");
    }
}
