using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Lands;

/// <summary>
/// A guild's smith as one customer meets him (docs/design/guilds/guild-land.md): the town's refine with ten points more of chance, at 90 % of the fee for
/// a member, 100 % for a stranger of the map's kingdom and 300 % for one of another; a stranger's fee gives the guild a tenth
/// </summary>
internal sealed class GuildSmith(PlayerEntity customer, IEntity npc, string kind, uint guild, Func<bool> stands, bool abroad, uint most, DateTime now)
    : ISmithTerms
{
    public const int ChancePoints = 10, MemberPercent = 90, StrangerPercent = 100, AbroadPercent = 300, SharePercent = 10;

    private bool Member => customer.Player.GuildId == guild;

    public IEntity Npc => npc;

    public Text Asks => Member ? Texts.Lands.SmithAsksMember : Texts.Lands.SmithAsks;

    public Text? Left => stands() ? null : Texts.Lands.SmithGone;

    public Text? Refuses(uint character, ItemData proto) => ISmithTerms.Takes(kind, proto) ? null : Texts.Lands.SmithNotHisKind;

    public static uint Fee(uint town, bool member, bool abroad) =>
        (uint)Math.Min((long)town * (member ? MemberPercent : abroad ? AbroadPercent : StrangerPercent) / 100, int.MaxValue);

    public static long ShareOf(uint fee) => (long)fee * SharePercent / 100;

    public RefineRow Terms(RefineRow row) =>
        new(Fee(row.Cost, Member, abroad), Math.Min(100, row.Probability + ChancePoints), row.Materials);

    public GuildMoney? Share(uint fee) =>
        Member || ShareOf(fee) is var share && share == 0 ? null : new GuildMoney(Guid.NewGuid(), guild, share, most, now, Share: true);
}
