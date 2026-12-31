using System.Reflection;
using AwesomeAssertions;
using Pallasite.API.Game;
using Pallasite.Game.Commands;
using Xunit;

namespace Game.Tests;

/// <summary>
/// Every command is either for every player ([CommandNoPermission]) or on the list of those that need a group. A new command
/// that is neither fails here, so one meant for players cannot be forgotten and answer "no permission" to everybody
/// </summary>
public class CommandPermissionTests
{
    private static readonly HashSet<string> NeedsAGroup =
    [
        "getqf", "setqf", "delqf",
        "stun", "slow", "affect_remove",
        "socketitem", "set_socket", "add_socket", "add_attr", "change_attr", "polyitem",
        "eclipse", "xmas_snow", "notice_map", "cooltime",
        "duel_list", "end_duel", "end_all_duel", "gwlist", "gwstop", "gwcancel",
        "a", "advance", "affect", "aggregate", "all_skills_master", "attract_ranger", "b", "ban", "con+", "dc", "debug_damage",
        "deleteguild", "dex+", "event", "eventflag", "exp", "forgetme", "full_set", "give", "gold", "goto", "group", "grrandom", "gstate", "horse", "hp",
        "int+", "invisible", "ip", "ipurge", "kick", "m", "mob", "notice", "pull", "r", "weak", "item", "kill", "kingdomwar", "level", "lift", "makeguild", "market_review", "mm", "mob_ld", "motion", "mspd", "mute", "name_change",
        "polymorph", "pull_monster", "purge", "quiz", "reload_perms", "reset", "ride", "set", "set_maxhp", "set_maxsp", "setjob", "setskill", "setskillother",
        "sp", "spawn", "state", "stat_reset", "stat_reset_full", "str+", "suspend", "tp", "tphere", "user", "view_equip", "war_watchers", "weaken", "who",
    ];

    [Fact]
    public void EveryCommandIsForPlayersOrIsOnTheListThatNeedsAGroup()
    {
        var assemblies = new[] { typeof(SpawnCommand).Assembly, typeof(Pallasite.Features.Arena.Arena).Assembly, typeof(Pallasite.Features.DailyEvent.DailyEvent).Assembly };
        var forPlayers = new List<string>();
        var needGroup = new List<string>();
        foreach (var type in assemblies.SelectMany(a => a.GetTypes()).Where(t => t.IsClass && !t.IsAbstract))
        {
            foreach (var command in type.GetCustomAttributes<CommandAttribute>(inherit: false))
                (type.GetCustomAttribute<CommandNoPermissionAttribute>() is null ? needGroup : forPlayers).Add(command.Name);
        }

        forPlayers.Should().Contain(["arena", "dance1", "slap", "leave_copy", "market_sell", "pvp", "restart_town"]);
        needGroup.Except(NeedsAGroup).Should().BeEmpty("a command for players needs [CommandNoPermission]; a staff one goes on the list");
        NeedsAGroup.Except(needGroup).Should().BeEmpty("the list names only commands that exist and need a group");
    }
}
