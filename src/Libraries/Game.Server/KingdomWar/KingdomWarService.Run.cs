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
    internal sealed class Run(Map land, long openedAt)
    {
        /// <summary>The war, as the log names it</summary>
        public Guid Id { get; } = Guid.NewGuid();

        /// <summary>Each kingdom's copy of its access ground, once it is open</summary>
        public Dictionary<EEmpire, KingdomGround> Grounds { get; } = [];

        /// <summary>The grounds still to open, one each tick, in the order of the kingdoms: a ground full of monsters costs a tick tens of milliseconds</summary>
        public Queue<(EEmpire Kingdom, AccessGround File)> Pending { get; } = [];

        /// <summary>The copy of the Holy Land</summary>
        public Map Land { get; } = land;

        /// <summary>On the server's monotonic clock: the access time counts from here</summary>
        public long OpenedAt { get; } = openedAt;

        /// <summary>Who signed up, by account: one character each, kept until the war ends</summary>
        public Dictionary<Guid, Fighter> Fighters { get; } = [];

        public bool SignUpOpen { get; set; } = true;

        /// <summary><see cref="Waiting"/> until the fighting begins, then the rounds in their order</summary>
        public int Round { get; set; }

        public List<LandMonster> LandMonsters { get; } = [];

        /// <summary>The last boss, once the winner is known</summary>
        public MonsterEntity? Boss { get; set; }

        /// <summary>The kingdom that reached the points of round two first</summary>
        public EEmpire? Reached { get; set; }

        public long RoundStartedAt { get; set; }

        public Dictionary<EEmpire, KingdomScore> Scores { get; } = [];

        /// <summary>When a killer's kill of a victim last counted</summary>
        public Dictionary<(uint Killer, uint Victim), long> Counted { get; } = [];

        public bool ScoreChanged { get; set; }

        public long? ScoreToldAt { get; set; }

        /// <summary>How many places of the kingdom are taken</summary>
        public int Of(EEmpire kingdom) => Fighters.Values.Count(f => f.Kingdom == kingdom && f.HasPlace);

        /// <summary>False when the world has closed one of the copies</summary>
        public bool Whole
        {
            get
            {
                foreach (var map in Maps)
                {
                    if (map.Closing) return false;
                }

                return true;
            }
        }

        /// <summary>The copies of the war that are open: the Holy Land and the grounds. A list, read every tick</summary>
        public List<Map> Maps { get; } = [land];
    }

    /// <summary>One account's fighter. His account stays bound to him until the war ends; his place among the kingdom's, only while he is there</summary>
    internal sealed class Fighter(uint character, EEmpire kingdom)
    {
        public uint Character { get; } = character;

        public EEmpire Kingdom { get; } = kingdom;

        /// <summary>The level he signed up with, which he counts as until the war ends</summary>
        public int Level { get; init; }

        public bool HasPlace { get; set; } = true;

        /// <summary>His falls on the Holy Land in this war: a place lost and won back gives none back</summary>
        public int Falls { get; set; }

        /// <summary>He has been moved to the Holy Land: with a place lost, he comes back there though his kingdom's gate is open</summary>
        public bool ReachedLand { get; set; }

        /// <summary>Since when he is not on the grounds, on the server's monotonic clock; null while he is</summary>
        public long? AwaySince { get; set; }
    }

    private Run? _run;

    /// <summary>Wars that ended and whose players are still going home</summary>
    private readonly List<Run> _ending = [];

    private TimeProvider? _time;

    internal TimeProvider Time => _time ??= services.GetRequiredService<TimeProvider>();

    internal bool IsOn => Options.Enabled;

    /// <summary>He is a fighter of the running war, on one of its maps</summary>
    internal bool Fights(PlayerEntity player) => _run is { } run && player.Map is Map map && run.Maps.Contains(map) &&
                                                run.Fighters.TryGetValue(player.Player.AccountId, out var fighter) && fighter.Character == player.Player.Id;

    /// <summary>The war that is on, or null: one whose grounds the world closed is over</summary>
    internal Run? Current => _run is { Whole: true } run ? run : null;

    internal bool IsOut(EEmpire kingdom) => Current is { } run && run.Grounds.TryGetValue(kingdom, out var ground) && ground.Out;

    /// <summary>The state of the war, as the log names it</summary>
    internal string State => Current is { } run
        ? $"{(run.SignUpOpen ? "open" : "closed")}, {run.Fighters.Count} signed up{(run.Round > 0 ? $", round {run.Round}: {ScoreLine(run, Language.En)}" : "")}"
        : "no war";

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
        if (Copy(world, file.HolyLand!.Map!) is not { } land) return Texts.KingdomWar.NoGround;
        land.Rules = new HolyLandRules(this, Options);
        var run = new Run(land, Time.GetTimestamp());
        foreach (var ground in Kingdoms(file)) run.Pending.Enqueue(ground);
        if (!OpenNext(world, run))
        {
            land.Closing = true;
            return Texts.KingdomWar.NoGround;
        }

        _run = run;
        Tell(Texts.KingdomWar.Opened);
        return null;
    }

    private static Map? Copy(World.World world, string map)
    {
        if (world.MakeCopy(map, war: true) is not { } copy) return null;
        copy.IdleLimit = TimeSpan.FromHours(6); // an empty ground waits for its kingdom: the war ends by itself or by staff
        return copy;
    }

    /// <summary>Opens the next access ground; false when it could not be opened</summary>
    private bool OpenNext(World.World world, Run run)
    {
        var (kingdom, access) = run.Pending.Dequeue();
        if (world.GetMapByName(access.Map!) is not Map original || Copy(world, access.Map!) is not { } copy) return false;
        var ground = new KingdomGround(kingdom, copy, access, this, Options);
        copy.Rules = ground;
        if (!ground.Fill(original))
        {
            copy.Closing = true;
            return false;
        }

        run.Grounds[kingdom] = ground;
        run.Maps.Add(copy);
        return true;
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
        LogTotals(run);
        foreach (var map in run.Maps) ((WarGroundRules)map.Rules!).Ended = true; // nobody logs in there again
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
        if (player.Groups.Count > 0 || player.Empire == EEmpire.NEUTRAL)
        {
            player.SendText(Texts.KingdomWar.NotForStaff);
            return;
        }

        if (!run.Grounds.TryGetValue(player.Empire, out var ground))
        {
            player.SendText(Texts.KingdomWar.StillOpening);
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

        if (fighter is not null && fighter.Falls >= Options.Falls)
        {
            player.SendText(Texts.KingdomWar.OutByFalls, fighter.Falls);
            return;
        }

        var toLand = fighter is { ReachedLand: true } && !ground.Out;
        if (!toLand && !ground.Shut)
        {
            player.SendText(ground.Out ? Texts.KingdomWar.KingdomOut : Texts.KingdomWar.GateOpened);
            return;
        }

        if (fighter is not { HasPlace: true } && run.Of(player.Empire) >= Options.Places)
        {
            player.SendText(Texts.KingdomWar.Full);
            return;
        }

        var map = toLand ? run.Land : ground.Copy;
        var start = toLand ? Start(file, player.Empire) : Ground(file, player.Empire).Entry!;
        var spot = DungeonManager.Corner(map, start.X, start.Y);
        if (world.Enter(id, map, spot, (player.PositionX, player.PositionY)) is not { } place) return;
        if (!toLand) // on the Holy Land each fall says how he stands up (FellOnLand)
        {
            var restart = gameOptions.Value.Restart;
            place.Restart = new RestartRule(TimeSpan.FromSeconds(restart.HereSeconds), TimeSpan.FromSeconds(restart.TownSeconds), HereAllowed: false);
        }

        player.EnterCopy(spot.X, spot.Y);
        if (player.WarpTo is null)
        {
            world.RemovePlace(id); // the warp was refused: he stays
            return;
        }

        if (fighter is null) run.Fighters[account] = new Fighter(id, player.Empire) { Level = (int)level };
        else (fighter.HasPlace, fighter.AwaySince) = (true, null);
    }

    private void GivePlacesBack(World.World world, Run run)
    {
        var limit = TimeSpan.FromMinutes(Options.AwayMinutes);
        foreach (var fighter in run.Fighters.Values)
        {
            if (!fighter.HasPlace) continue;
            if (world.GetPlayerByPid(fighter.Character) is PlayerEntity { LeftTheGame: false, Map: Map on } && run.Maps.Contains(on))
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
                if (world.PlaceOf(fighter.Character) is { } place && run.Maps.Contains(place.Map))
                    world.RemovePlace(fighter.Character); // his next login is where he came from
            }
        }
    }

    /// <summary>At most 20 of an ended war go back where they came from, the ones who are away among them; false when nobody is left to send</summary>
    private static bool SendHome(World.World world, Run run)
    {
        var (budget, left) = (Quiz.QuizService.MovedPerTick, false);
        foreach (var fighter in run.Fighters.Values)
        {
            if (world.PlaceOf(fighter.Character)?.Map is not { } ground || !run.Maps.Contains(ground)) continue;
            var player = world.GetPlayerByPid(fighter.Character) as PlayerEntity;
            if (player is { LeftTheGame: true }) player = null;
            if (budget == 0 || (player is not null && (player.WarpTo is not null || player.SpawnedOn != ground)))
            {
                left = true; // a later tick
                continue;
            }

            budget--;
            world.RemovePlace(fighter.Character);
            if (player is { Dead: true }) player.Revive(false);
            player?.LeaveToExit();
        }

        return left;
    }

    /// <summary>How many of the kingdom are on its ground now</summary>
    internal int Inside(Run run, EEmpire kingdom)
    {
        var world = services.GetRequiredService<IWorld>();
        var ground = run.Grounds.GetValueOrDefault(kingdom)?.Copy;
        var inside = 0;
        foreach (var fighter in run.Fighters.Values)
        {
            if (fighter.Kingdom == kingdom && world.GetPlayerByPid(fighter.Character)?.Map is { } map && (map == run.Land || map == ground)) inside++;
        }

        return inside;
    }

    private static IEnumerable<(EEmpire, AccessGround)> Kingdoms(KingdomWarFile file) =>
        [(EEmpire.SHINSOO, file.Access!.Shinsoo!), (EEmpire.CHUNJO, file.Access.Chunjo!), (EEmpire.JINNO, file.Access.Jinno!)];

    private static AccessGround Ground(KingdomWarFile file, EEmpire kingdom) => Kingdoms(file).First(k => k.Item1 == kingdom).Item2;

    // an argument that reads differently in each language (a kingdom's colour) is a Func<Language, string>
    private void Tell(Text text, params object[] args)
    {
        foreach (var player in services.GetRequiredService<IWorld>().GetPlayers())
        {
            player.Connection.Send(new ChatOutcoming { MessageType = ChatMessageType.NOTICE, Message = text.Format(player.Language,
                Array.ConvertAll(args, a => a is Func<Language, string> said ? said(player.Language) : a)) });
        }
    }
}
