namespace Pallasite.Game.World.Entities;

/// <summary>What the player wants to do. The checks that every one of them shares are written once, in <see cref="PlayerEntity.WhyNot"/></summary>
internal enum Activity
{
    /// <summary>Starting a trade</summary>
    Trade,

    /// <summary>Opening a private shop: what a trade asks, and not inside a copy of a map (a dungeon, an arena), right after a hit nor in a guild war</summary>
    OpenShop,

    /// <summary>Opening the storage at its NPC: the NPC's dialog and the storage itself are what it is doing</summary>
    Storage,

    /// <summary>Any request to the player market</summary>
    Market,

    /// <summary>Sorting the bag</summary>
    Sort,

    /// <summary>Founding a guild</summary>
    Found,

    /// <summary>Visiting the private shop of another player</summary>
    Visit,

    /// <summary>Listing a party in the party finder, or asking to join one</summary>
    FindParty,

    /// <summary>Going into a dungeon, or answering the question of its entry: the list of the trade, nothing of a duel, a hit or a war (the portals and the consent have their own rules for those)</summary>
    Dungeon,

    /// <summary>Being put in an arena match</summary>
    Arena,

    /// <summary>Getting on the horse: nothing of the others may be open (what was opened on foot stays usable otherwise)</summary>
    Mount,

    /// <summary>A click on a line of the quest page: nothing else may be open, as for an NPC's dialog</summary>
    Letter,

    /// <summary>Being engaged, married or divorced: the list of the arena for the fight, no dialog open (it was ended before the last look)</summary>
    Marry,

    /// <summary>Casting a line, and every tick of a line that is out: nothing else may be open, and not in the saddle</summary>
    Fish,

    /// <summary>Starting a dig, and every tick of a dig: nothing else may be open, and not in the saddle</summary>
    Dig,

    /// <summary>An emotion for two (kiss, slap): the list of the trade, the saddle and a duel too</summary>
    Emote,
}

/// <summary>Why not: the order is the order of the checks in <see cref="PlayerEntity.WhyNot"/></summary>
internal enum Reason
{
    /// <summary>Dead: asked first, a dead player gets a text</summary>
    Dead,

    /// <summary>Not on a map, leaving, warping, the session or the connection ends: nobody is there to read a text</summary>
    Gone,

    /// <summary>In an arena match: nothing else is done there</summary>
    Match,

    /// <summary>Hidden (the stealth skill): no trade and no private shop, which would show or need others</summary>
    Hidden,

    /// <summary>In the saddle: asked by the trade, the private shops (own and visited) and the storage; the market is allowed there, and a duel, a war and a cave allow the horse</summary>
    Mounted,

    /// <summary>A market request is in flight</summary>
    MarketBusy,

    /// <summary>A unit of the market that moves yang is in flight (one round trip): everything that moves yang waits</summary>
    YangBusy,

    /// <summary>In a trade</summary>
    Trade,

    /// <summary>A shop of an NPC, his own private shop, or another's he visits, is open</summary>
    Shop,

    /// <summary>The storage is open or opening</summary>
    Storage,

    /// <summary>The sash window is open</summary>
    Sash,

    /// <summary>A dialog of an NPC or a quest is open</summary>
    Dialog,

    /// <summary>A write of a trade is in flight, or the reward of a quest is being given</summary>
    Pending,

    /// <summary>Inside a copy of a map (a dungeon): asked by the arena only, by the code that sees the places</summary>
    Copy,

    /// <summary>In a duel: asked by the arena only</summary>
    Duel,

    /// <summary>A hit was given or taken a few seconds ago (<see cref="Extensions.PortalOptions.FightSeconds"/>): asked by the arena, by the trade and by the opening of a private shop</summary>
    Fight,

    /// <summary>His guild fights a running war: asked by the arena only</summary>
    War,
}

/// <summary>The answer of <see cref="PlayerEntity.WhyNot"/>: the reason, and the number its text may use (none today)</summary>
internal readonly record struct Refusal(Reason Reason, int Argument = 0)
{
    /// <summary>True: no text, the player cannot read it</summary>
    public bool Silent => Reason == Reason.Gone;

    /// <summary>The default text of the reason, or null if it is silent</summary>
    public Pallasite.API.Text? Text => Reason switch
    {
        Reason.Gone => null,
        Reason.Dead => Texts.Refusal.Dead,
        Reason.Match => Texts.Refusal.Match,
        Reason.Hidden => Texts.Refusal.Hidden,
        Reason.Mounted => Texts.Horse.NotInTheSaddle,
        Reason.Trade => Texts.Refusal.Trade,
        Reason.Copy => Texts.Refusal.Copy,
        Reason.Duel => Texts.Refusal.Duel,
        Reason.Fight => Texts.Refusal.Fight,
        Reason.War => Texts.Refusal.War,
        Reason.Pending or Reason.MarketBusy or Reason.YangBusy => Texts.Refusal.Pending,
        _ => Texts.Refusal.Window,
    };
}

public partial class PlayerEntity
{
    /// <summary>
    /// "May this player do this now, and if not, why?" (docs/design/combat/arenas.md, AR-01): one list for the market, the trade and the shops, the
    /// storage, the sorting of the bag, the founding of a guild and the visits to a shop; the portals, the dungeons and the arenas ask the
    /// same. Null: yes. The first reason in the order of <see cref="Reason"/> wins, so the same state gives the same answer everywhere.
    /// A module that has its own wording uses <see cref="Refusal.Reason"/> with its text, and sends <see cref="Refusal.Text"/> when it has none.
    /// </summary>
    /// <param name="ownMarketRequest">The market's own request is the one in flight and is asking again (after its hold): that alone is not a reason</param>
    internal Refusal? WhyNot(Activity what, bool ownMarketRequest = false, bool deadToo = false)
    {
        if (Dead && !deadToo) return new Refusal(Reason.Dead);
        if (Map is null || !SessionGoesOn) return new Refusal(Reason.Gone); // not CanKeepTrade: its YangBusy is a reason with a text
        if (InMatch) return new Refusal(Reason.Match);
        if (Hidden && (Invisible ? what != Activity.Storage : what is Activity.Trade or Activity.OpenShop or Activity.Emote)) return new Refusal(Reason.Hidden);
        if (MountVnum != 0 && what is Activity.Trade or Activity.OpenShop or Activity.Storage or Activity.Visit or Activity.Fish or Activity.Dig or Activity.Emote) return new Refusal(Reason.Mounted);
        if (MarketBusy && !ownMarketRequest) return new Refusal(Reason.MarketBusy);
        if (YangBusy) return new Refusal(Reason.YangBusy);
        if (what is Activity.OpenShop)
        {
            if (CopyPlace is not null) return new Refusal(Reason.Copy);
            if (SecondsLeft(_lastFight, _travel.FightSeconds) > 0) return new Refusal(Reason.Fight, _travel.FightSeconds);
            if (_pvp.InWar(this)) return new Refusal(Reason.War);
        }

        if (Trade is not null) return new Refusal(Reason.Trade);
        // a visit to a shop does not refuse another one: the new visit ends the first (PrivateShop.Visit)
        if (Shop is not null || OwnShop is not null || (Visiting is not null && what != Activity.Visit)) return new Refusal(Reason.Shop);
        // only asked here: a question left unanswered is ended by the one who starts something (EndQuestions), before he asks, never by this
        if (what != Activity.Storage && Storage.IsActive) return new Refusal(Reason.Storage);
        if (SashWindow.IsOpen) return new Refusal(Reason.Sash);
        if (what != Activity.Storage && CurrentQuest is not null) return new Refusal(Reason.Dialog);
        if (PendingTrades != 0 || RewardPending) return new Refusal(Reason.Pending);
        // last for a trade: a player who is in one already is told that, not the fight
        if (what is Activity.Emote && InDuel) return new Refusal(Reason.Duel);
        if (what is Activity.Trade or Activity.Emote && SecondsLeft(_lastFight, _travel.FightSeconds) > 0) return new Refusal(Reason.Fight, _travel.FightSeconds);
        if (what is Activity.Arena or Activity.Marry)
        {
            // what a match asks, and the others do not all ask (a place in a copy is asked by the arena service, which sees the places)
            if (InDuel) return new Refusal(Reason.Duel);
            if (SecondsLeft(_lastFight, _travel.FightSeconds) > 0) return new Refusal(Reason.Fight, _travel.FightSeconds);
            if (_pvp.InWar(this)) return new Refusal(Reason.War);
        }

        return null;
    }
}
