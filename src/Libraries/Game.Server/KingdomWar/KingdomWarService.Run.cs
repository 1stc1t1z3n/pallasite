using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.KingdomWar;

// A war, led by staff: open, the kingdoms sign up, close, stop. One state, read and changed only on the tick
internal sealed partial class KingdomWarService
{
    internal sealed class Run(Dictionary<EEmpire, Map> grounds)
    {
        /// <summary>The war, as the log names it</summary>
        public Guid Id { get; } = Guid.NewGuid();

        /// <summary>Each kingdom's copy of its access ground</summary>
        public Dictionary<EEmpire, Map> Grounds { get; } = grounds;

        /// <summary>Who signed up, by account: one character each, kept until the war ends</summary>
        public Dictionary<Guid, (uint Character, EEmpire Kingdom)> Fighters { get; } = [];

        public bool SignUpOpen { get; set; } = true;

        public int Of(EEmpire kingdom) => Fighters.Values.Count(f => f.Kingdom == kingdom);
    }

    private Run? _run;

    internal bool IsOn => Options.Enabled;

    /// <summary>The war that is on, or null: one whose grounds the world closed is over</summary>
    internal Run? Current => _run is { } run && !run.Grounds.Values.Any(m => m.Closing) ? run : null;

    /// <summary>The state of the war, as the log names it</summary>
    internal string State => Current is { } run ? $"{(run.SignUpOpen ? "open" : "closed")}, {run.Fighters.Count} signed up" : "no war";

    internal Text? Announce(int minutes)
    {
        if (Current is not null) return Texts.KingdomWar.AlreadyOpen;
        if (minutes is < 1 or > 1440) return Texts.KingdomWar.Usage;
        Tell(Texts.KingdomWar.Soon, minutes);
        return null;
    }

    /// <summary>Opens a war with a copy of each kingdom's access ground; null when it did, otherwise why not</summary>
    internal Text? Open()
    {
        if (!Options.Enabled || File is not { } file) return Texts.KingdomWar.Off;
        if (Current is not null) return Texts.KingdomWar.AlreadyOpen;
        if (services.GetRequiredService<IWorld>() is not World.World world) return Texts.KingdomWar.NoGround;
        var grounds = new Dictionary<EEmpire, Map>();
        foreach (var (kingdom, _) in Kingdoms(file))
        {
            var ground = Ground(file, kingdom);
            if (world.MakeCopy(ground.Map!, war: true) is not { } copy)
            {
                foreach (var made in grounds.Values) made.Closing = true;
                return Texts.KingdomWar.NoGround;
            }

            copy.IdleLimit = TimeSpan.FromHours(6); // an empty ground waits for its kingdom: staff ends a war
            copy.Rules = new WarGroundRules(Options);
            grounds[kingdom] = copy;
        }

        _run = new Run(grounds);
        Tell(Texts.KingdomWar.Opened);
        return null;
    }

    /// <summary>No more sign-ups. Who signed up may still come back</summary>
    internal Text? Close()
    {
        if (Current is not { } run) return Texts.KingdomWar.NotOpen;
        if (!run.SignUpOpen) return Texts.KingdomWar.ClosedAlready;
        run.SignUpOpen = false;
        Tell(Texts.KingdomWar.SignUpClosed);
        return null;
    }

    /// <summary>Ends it by force: everybody goes back where he came from, no bonus</summary>
    internal Text? Stop()
    {
        if (Current is not { } run) return Texts.KingdomWar.NotOpen;
        foreach (var ground in run.Grounds.Values) ground.Closing = true;
        _run = null;
        Tell(Texts.KingdomWar.Over);
        return null;
    }

    /// <summary>The Battle Administrator: signs him up and takes him to his kingdom's access ground. Check, place and sign-up are one step of the tick</summary>
    internal void Enter(PlayerEntity player)
    {
        if (Current is not { } run || File is not { } file)
        {
            player.SendText(Texts.KingdomWar.NotOpen);
            return;
        }

        if (player.InWar) return;
        if (player.Groups.Count > 0 || !run.Grounds.TryGetValue(player.Empire, out var ground))
        {
            player.SendText(Texts.KingdomWar.NotForStaff);
            return;
        }

        var why = player.WhyNotTravel(afterFight: true);
        if (services.GetRequiredService<IWorld>() is not World.World world || player.Dead || player.CopyPlace is not null || why is not null)
        {
            if (why is { Text: { } text } refused) player.SendText(text, refused.Argument);
            else player.SendText(Texts.KingdomWar.NotNow);
            return;
        }

        var level = player.GetPoint(EPoint.LEVEL);
        if (level < Options.MinLevel || level > Options.MaxLevel)
        {
            player.SendText(Texts.KingdomWar.Level, Options.MinLevel, Options.MaxLevel);
            return;
        }

        var (id, account) = (player.Player.Id, player.Player.AccountId);
        var signed = run.Fighters.TryGetValue(account, out var fighter);
        if (signed && fighter.Character != id)
        {
            player.SendText(Texts.KingdomWar.OneCharacter);
            return;
        }

        if (!signed && !run.SignUpOpen)
        {
            player.SendText(Texts.KingdomWar.SignUpClosed);
            return;
        }

        if (!signed && run.Of(player.Empire) >= Options.Places)
        {
            player.SendText(Texts.KingdomWar.Full);
            return;
        }

        var start = Ground(file, player.Empire).Entry!;
        var spot = DungeonManager.Corner(ground, start.X, start.Y);
        if (world.Enter(id, ground, spot, (player.PositionX, player.PositionY)) is null) return;
        player.EnterCopy(spot.X, spot.Y);
        if (player.WarpTo is null)
        {
            world.RemovePlace(id); // the warp was refused: he stays
            return;
        }

        run.Fighters[account] = (id, player.Empire);
    }

    /// <summary>How many of the kingdom are on its ground now</summary>
    internal int Inside(Run run, EEmpire kingdom)
    {
        var world = services.GetRequiredService<IWorld>();
        return run.Fighters.Values.Count(f => f.Kingdom == kingdom && world.GetPlayerByPid(f.Character)?.Map == run.Grounds[kingdom]);
    }

    private static IEnumerable<(EEmpire, AccessGround)> Kingdoms(KingdomWarFile file) =>
        [(EEmpire.SHINSOO, file.Access!.Shinsoo!), (EEmpire.CHUNJO, file.Access.Chunjo!), (EEmpire.JINNO, file.Access.Jinno!)];

    private static AccessGround Ground(KingdomWarFile file, EEmpire kingdom) => Kingdoms(file).First(k => k.Item1 == kingdom).Item2;

    private void Tell(Text text, params object[] args)
    {
        foreach (var player in services.GetRequiredService<IWorld>().GetPlayers())
        {
            player.Connection.Send(new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Message = text.Format(player.Language, args) });
        }
    }
}
