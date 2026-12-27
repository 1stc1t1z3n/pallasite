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
        public Dictionary<Guid, Fighter> Fighters { get; } = [];

        public bool SignUpOpen { get; set; } = true;

        /// <summary>How many places of the kingdom are taken</summary>
        public int Of(EEmpire kingdom) => Fighters.Values.Count(f => f.Kingdom == kingdom && f.HasPlace);
    }

    /// <summary>One account's fighter. His account stays bound to him until the war ends; his place among the kingdom's, only while he is there</summary>
    internal sealed class Fighter(uint character, EEmpire kingdom)
    {
        public uint Character { get; } = character;

        public EEmpire Kingdom { get; } = kingdom;

        public bool HasPlace { get; set; } = true;

        /// <summary>Since when he is not on the grounds, on the server's monotonic clock; null while he is</summary>
        public long? AwaySince { get; set; }
    }

    private Run? _run;

    /// <summary>Wars that ended and whose players are still going home</summary>
    private readonly List<Run> _ending = [];

    private TimeProvider? _time;

    private TimeProvider Time => _time ??= services.GetRequiredService<TimeProvider>();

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
        if (world.Copies.Any(c => c.ForWar)) return Texts.KingdomWar.StillClosing;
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

    /// <summary>Ends it by force: everybody goes back where he came from, some each tick (<see cref="Update"/>), no bonus</summary>
    internal Text? Stop()
    {
        if (Current is not { } run) return Texts.KingdomWar.NotOpen;
        foreach (var ground in run.Grounds.Values) ((WarGroundRules)ground.Rules!).Ended = true; // nobody logs in there again
        _ending.Add(run);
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
        if (fighter is not null && fighter.Character != id)
        {
            player.SendText(Texts.KingdomWar.OneCharacter);
            return;
        }

        if (!signed && !run.SignUpOpen)
        {
            player.SendText(Texts.KingdomWar.SignUpClosed);
            return;
        }

        if (fighter is not { HasPlace: true } && run.Of(player.Empire) >= Options.Places)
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

        if (fighter is null) run.Fighters[account] = new Fighter(id, player.Empire);
        else (fighter.HasPlace, fighter.AwaySince) = (true, null);
    }

    /// <summary>Once a tick while a copy exists: who is away loses his place in time, and an ended war sends at most 20 home</summary>
    internal void Update()
    {
        if (services.GetRequiredService<IWorld>() is not World.World world) return;
        if (Current is { } run) GivePlacesBack(world, run);
        for (var i = _ending.Count - 1; i >= 0; i--)
        {
            if (SendHome(world, _ending[i])) continue;
            foreach (var ground in _ending[i].Grounds.Values) ground.Closing = true;
            _ending.RemoveAt(i);
        }
    }

    private void GivePlacesBack(World.World world, Run run)
    {
        var limit = TimeSpan.FromMinutes(Options.AwayMinutes);
        foreach (var fighter in run.Fighters.Values)
        {
            if (!fighter.HasPlace) continue;
            var ground = run.Grounds[fighter.Kingdom];
            if (world.GetPlayerByPid(fighter.Character) is PlayerEntity { LeftTheGame: false } player && player.Map == ground)
            {
                fighter.AwaySince = null;
            }
            else if (fighter.AwaySince is not { } since)
            {
                fighter.AwaySince = Time.GetTimestamp();
            }
            else if (Time.GetElapsedTime(since) >= limit)
            {
                fighter.HasPlace = false;
                if (world.PlaceOf(fighter.Character)?.Map == ground) world.RemovePlace(fighter.Character); // his next login is where he came from
            }
        }
    }

    /// <summary>At most 20 of an ended war go back where they came from; false when nobody is left to send</summary>
    private static bool SendHome(World.World world, Run run)
    {
        var (budget, left) = (Quiz.QuizService.MovedPerTick, false);
        foreach (var fighter in run.Fighters.Values)
        {
            var ground = run.Grounds[fighter.Kingdom];
            if (world.PlaceOf(fighter.Character)?.Map != ground) continue;
            var player = world.GetPlayerByPid(fighter.Character) as PlayerEntity;
            if (player is { LeftTheGame: true }) player = null;
            if (player is not null && (budget == 0 || player.WarpTo is not null || player.SpawnedOn != ground))
            {
                left = true; // a later tick
                continue;
            }

            if (player is not null) budget--;
            world.RemovePlace(fighter.Character);
            player?.LeaveToExit();
        }

        return left;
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
