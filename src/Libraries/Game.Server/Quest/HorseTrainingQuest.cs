using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Horse;
using Pallasite.Game.World.Entities;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.Quest;

/// <summary>
/// The Stable Boy's training for the horse's levels 2 to 21 (docs/design/horse.md, "The levels"). A normal step (the level the horse gets: 2 to 10 and 12 to 20)
/// is a ride to some places or a hunt, from the operator's <c>horse_tests.json</c>, done in the saddle (a map change ends a ride, a hunt goes on); he reports to the Stable Boy and a roll of 50 % pays
/// the medal and the level. A big step (11 and 21) takes the medal at the start, runs 30 real minutes by the server's clock, counts the party's kills, and
/// pays yang and the old seal after a wait of 8 to 16 hours.
/// </summary>
/// <remarks>
/// The states: none, <c>ride</c> and <c>hunt</c> (flags <c>route</c>, <c>got</c>, <c>monster</c>, <c>need</c>, <c>kills</c>), <c>back</c> (the test is done, the roll waits),
/// <c>big</c> (<c>kills</c>, <c>need</c>, <c>until</c>), <c>bigdone</c> (passed, to be reported), <c>bigwait</c> (<c>ready</c>). The flag <c>wait</c> is the next test's earliest
/// time. The times are seconds since 2026-01-01.
/// </remarks>
[Quest("horse_training")]
internal sealed class HorseTrainingQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private IDisposable? _timer;

    private PlayerEntity P => (PlayerEntity)Player;

    private HorseTestsFile File => P.Services.GetRequiredService<HorseTestsService>().File;

    private int Now => (int)(P.UtcNow - Epoch).TotalSeconds;

    public override void Init()
    {
        if (Player is not PlayerEntity p) return;
        RegisterNpcClickEvent(Say(Texts.Horse.TrainName), p.HorseOptions.StableBoyVnum, TalkAsync, _ => HasOffer());
        RegisterEvent(QuestEventKind.Kill, e => KillAsync(e), e => !e.Called &&
            (State.Name == "hunt" ? e.Own && P.MountVnum != 0 && e.Id == (uint)State.GetFlag("monster") : State.Name == "big" && File.BigTestOf(State.GetFlag("target")).Monsters.Contains(e.Id)));
        // a warp is neither getting off nor giving up for a hunt: he arrives in the saddle. A ride's places are on one map, so it ends
        RegisterEvent(QuestEventKind.Dismount, _ => DismountAsync(), _ => State.Name == "ride" || State.Name == "hunt" && P.WarpTo is null);
        RegisterEvent(QuestEventKind.Logout, _ => { Reset(true); return Task.CompletedTask; }, _ => State.Name == "ride" || State.Name == "hunt" && P.WarpTo is null);
        RegisterEvent(QuestEventKind.Placed, _ => PlacedAsync(), _ => State.Name == "ride"); // a place counts only when ridden to
        var rides = File.Rides;
        for (var i = 0; i < rides.Count; i++)
        {
            var (ride, index) = (rides[i], i);
            for (var j = 0; j < ride.Points.Count; j++)
            {
                var point = j;
                RegisterArrival((uint)(i * HorseTestsFile.MaxPoints + j + 1), ride.Map, ride.Points[j].X, ride.Points[j].Y, ride.Radius,
                    () => ArrivedAsync(index, point), () => State.Name == "ride" && State.GetFlag("route") == index + 1, notByPush: true);
            }
        }

        // a test that was open when he left: a ride cannot go on, the big test goes on by the clock, a hunt goes on only if this entry
        // ends a warp (a login, and a warp that never completed, are on foot: the test is over)
        if (State.Name == "ride" || State.Name == "hunt" && !p.ArrivedByWarp) Reset(true); // the wait of a test that was open stays
        else if (State.Name == "big") ArmTimer(quiet: true);
    }

    protected override IReadOnlyList<QuestStep>? Steps
    {
        get
        {
            if (Player is not PlayerEntity p) return null;
            switch (State.Name)
            {
                case "ride":
                    var points = File.Rides[State.GetFlag("route") - 1].Points.Count;
                    return [new(QuestStepKind.Place, "ride.step", Math.Min(Done(), points), points)];
                case "hunt" or "big":
                    var need = State.GetFlag("need");
                    var id = State.Name == "hunt" ? (uint)State.GetFlag("monster") : File.BigTestOf(State.GetFlag("target")).Monsters[0];
                    var name = p.Services.GetService<IMonsterManager>()?.GetMonster(id)?.TranslatedName;
                    return [new(QuestStepKind.Monster, State.Name == "hunt" ? "hunt.step" : "big.step", Math.Min(State.GetFlag("kills"), need), need, string.IsNullOrEmpty(name) ? "?" : name)];
                default:
                    return null;
            }
        }
    }

    /// <summary>How many places are done: the count of an ordered ride, the bits of a free one</summary>
    private int Done() => File.Rides[State.GetFlag("route") - 1] is { Ordered: true } ? State.GetFlag("got") : BitOperations.PopCount((uint)State.GetFlag("got"));

    // ---- the talk

    /// <summary>Something to say to him: a test is open, or the next level of his horse has one he can start (a click that offers nothing shows no button)</summary>
    private bool HasOffer()
    {
        var level = P.Player.HorseLevel;
        if (level == 0) return false;
        if (!string.IsNullOrEmpty(State.Name)) return true;
        var target = level + 1;
        return target is 11 or 21 || (HorseTestsFile.IsNormalLevel(target) && File.HasTestFor(target));
    }

    private async Task TalkAsync(IPlayerEntity player, uint vid)
    {
        if (player is not PlayerEntity p || p.Map?.GetEntity(vid) is not { } npc || !p.IsNear(npc)) return;
        var target = p.Player.HorseLevel + 1;
        var actions = new List<(string Label, Func<PlayerEntity, Task> Run)>();
        switch (State.Name)
        {
            case "ride" or "hunt" or "big":
                actions.Add((Say(Texts.Horse.TrainProgress), ProgressAsync));
                actions.Add((Say(Texts.Horse.TrainGiveUp), GiveUpAsync));
                break;
            case "back" or "bigdone" or "bigwait":
                actions.Add((Say(State.Name == "bigwait" ? Texts.Horse.TrainTake : Texts.Horse.TrainReport), ReportAsync));
                break;
            default:
                if (p.Player.HorseLevel is > 0 and < HorseRules.MaxLevel && target is 11 or 21) actions.Add((Say(Texts.Horse.TrainBigStart), StartBigAsync));
                else if (p.Player.HorseLevel > 0 && HorseTestsFile.IsNormalLevel(target) && File.HasTestFor(target)) actions.Add((Say(Texts.Horse.TrainStart), StartAsync));
                break;
        }

        if (actions.Count == 0)
        {
            p.SendText(Texts.Horse.TrainNoTest);
            return;
        }

        var choice = await ChoiceAsync(false, [.. actions.Select(a => a.Label), Say(Texts.Horse.TrainClose)]);
        Done(true);
        if (choice >= actions.Count) return;
        if (p.Map?.GetEntity(vid) is not { } still || !p.IsNear(still)) return; // the answer took time: near, and everything is asked again
        await actions[choice].Run(p);
    }

    private Task ProgressAsync(PlayerEntity p)
    {
        if (State.Name == "big")
        {
            var left = Math.Max(0, State.GetFlag("until") - Now);
            p.SendText(Texts.Horse.TrainBigProgress, State.GetFlag("kills"), State.GetFlag("need"), (left + 59) / 60);
        }
        else
        {
            p.SendText(Texts.Horse.TrainStep, State.Name == "ride" ? Math.Min(Done(), File.Rides[State.GetFlag("route") - 1].Points.Count) : State.GetFlag("kills"),
                State.Name == "ride" ? File.Rides[State.GetFlag("route") - 1].Points.Count : State.GetFlag("need"));
        }

        return Task.CompletedTask;
    }

    private Task GiveUpAsync(PlayerEntity p)
    {
        if (State.Name == "big") Lose(p, Texts.Horse.TrainBigGaveUp);
        else if (State.Name is "ride" or "hunt") Fail(p);
        return Task.CompletedTask;
    }

    /// <summary>The arrows to the places of the ride that are still to be ridden to (the first 15: a quest has 15 arrows): all of a free ride, the next of an ordered one</summary>
    private void ShowPlaceArrows()
    {
        if (State.Name != "ride") return;
        var ride = File.Rides[State.GetFlag("route") - 1];
        var got = State.GetFlag("got");
        for (var j = 0; j < Math.Min(ride.Points.Count, 15); j++)
        {
            var done = ride.Ordered ? j < got : (got & (1 << j)) != 0;
            if (done || ride.Ordered && j != got) HideArrow(j + 1);
            else ShowArrow(j + 1, Say(Texts.Horse.TrainPlace, j + 1), ride.Points[j].X, ride.Points[j].Y);
        }
    }

    private void HideArrows()
    {
        for (var slot = 1; slot <= 15; slot++) HideArrow(slot);
    }

    private void Reset(bool keepWait)
    {
        HideArrows();
        _timer?.Dispose();
        _timer = null;
        var wait = State.GetFlag("wait");
        foreach (var flag in new[] { "route", "got", "monster", "need", "kills", "until", "ready", "target" }) State.SetFlag(flag, 0);
        State.SetFlag("wait", keepWait ? wait : 0);
        State.SetName("");
    }

    // ---- a normal step

    private static ItemInstance? Bag(PlayerEntity p, uint item) => p.Inventory.Items.OfNumber(item).FirstOrDefault();

    private Task StartAsync(PlayerEntity p)
    {
        var target = p.Player.HorseLevel + 1;
        var o = p.HorseOptions;
        if (!string.IsNullOrEmpty(State.Name) || !HorseTestsFile.IsNormalLevel(target) || !File.HasTestFor(target)) p.SendText(Texts.Horse.TrainNoTest);
        else if (p.MountVnum == 0) p.SendText(Texts.Horse.TrainNeedRide);
        else if (target <= 10 && RidesHere(p, target).Count == 0) p.SendText(Texts.Horse.TrainNoRideHere);
        else if (HorseRules.Health(p.Player, p.UtcNow.UtcDateTime, o) * 100 <= HorseRules.MaxHealth(p.Player.HorseLevel) * 10 ||
                 HorseRules.Stamina(p.Player, p.UtcNow.UtcDateTime, true, o) * 100 <= HorseRules.Full * 10) p.SendText(Texts.Horse.TrainTired);
        else if (Bag(p, o.MedalItem) is null) p.SendText(Texts.Horse.TrainNeedMedal);
        else if (Now < State.GetFlag("wait")) p.SendText(Texts.Horse.TrainWait, (State.GetFlag("wait") - Now + 3599) / 3600);
        else
        {
            var (low, high) = target <= 10 ? (12, 24) : (16, 32); // the first kind and the second kind: whole hours
            using (p.BeginWriteUnit())
            {
                State.SetFlag("wait", Now + p.RollInclusive(low, high) * 3600); // the next wait starts at once
                State.SetFlag("target", target);
                State.SetFlag("kills", 0);
                State.SetFlag("got", 0);
                if (target <= 10)
                {
                    var routes = RidesHere(p, target);
                    var route = routes[p.RollInclusive(0, routes.Count - 1)];
                    State.SetFlag("route", route + 1);
                    State.SetName("ride");
                    ShowPlaceArrows();
                    p.SendText(Texts.Horse.TrainRideStarted, File.Rides[route].Points.Count);
                    if (File.Rides[route].Ordered) p.SendText(Texts.Horse.TrainRideOrdered);
                }
                else
                {
                    var hunt = File.Hunts.First(h => h.Level == target);
                    State.SetFlag("monster", (int)hunt.Monster);
                    State.SetFlag("need", hunt.Count);
                    State.SetName("hunt");
                    var name = p.Services.GetService<IMonsterManager>()?.GetMonster(hunt.Monster)?.TranslatedName ?? "?";
                    p.SendText(Texts.Horse.TrainHuntStarted, hunt.Count, name);
                }

                p.SavePlayerSnapshot();
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>The rides of this level on the map he stands on: a ride of another map would send him away (every kingdom has its Stable Boy)</summary>
    private List<int> RidesHere(PlayerEntity p, int target) => [.. File.RideIndexesFor(target).Where(i => File.Rides[i].Map == p.Map?.Name)];

    private Task ArrivedAsync(int ride, int point)
    {
        var p = P;
        var def = File.Rides[ride];
        if (p.MountVnum == 0) return Task.CompletedTask;
        var got = State.GetFlag("got");
        if (def.Ordered)
        {
            if (point != got) return Task.CompletedTask; // out of order: it does not count
            State.SetFlag("got", got + 1);
        }
        else
        {
            if ((got & (1 << point)) != 0) return Task.CompletedTask;
            State.SetFlag("got", got | (1 << point));
        }

        var done = Done();
        if (done >= def.Points.Count) TestDone(p);
        else
        {
            ShowPlaceArrows();
            p.SendText(Texts.Horse.TrainStep, done, def.Points.Count);
        }

        return Task.CompletedTask;
    }

    private Task KillAsync(QuestEventArgs e)
    {
        var p = P;
        if (State.Name == "hunt")
        {
            var kills = State.AddFlag("kills", 1);
            if (kills >= State.GetFlag("need")) TestDone(p);
            else p.SendText(Texts.Horse.TrainStep, kills, State.GetFlag("need"));
        }
        else if (State.Name == "big")
        {
            if (Now > State.GetFlag("until"))
            {
                Lose(p, Texts.Horse.TrainBigLate); // the time is out before the timer ran: the kill does not count
                return Task.CompletedTask;
            }

            var kills = State.AddFlag("kills", 1);
            if (kills == State.GetFlag("need"))
            {
                _timer?.Dispose();
                _timer = null;
                State.SetName("bigdone");
                p.SendText(Texts.Horse.TrainBigPassed);
            }
        }

        return Task.CompletedTask;
    }

    private void TestDone(PlayerEntity p)
    {
        HideArrows();
        State.SetName("back");
        p.SendText(Texts.Horse.TrainBack);
    }

    private Task DismountAsync()
    {
        Fail(P);
        return Task.CompletedTask;
    }

    /// <summary>The server put him somewhere (a call, a staff move): the ride is over like getting off, nothing lost and the wait stays</summary>
    private Task PlacedAsync()
    {
        Reset(true);
        P.SendText(Texts.Horse.TrainMoved);
        return Task.CompletedTask;
    }

    private (string Name, KeyValuePair<string, int>[] Flags) SaveState() => (State.Name, [.. State.Flags]);

    private void RestoreState((string Name, KeyValuePair<string, int>[] Flags) saved)
    {
        foreach (var flag in State.Flags.Keys.ToArray()) State.SetFlag(flag, 0);
        foreach (var (flag, value) in saved.Flags) State.SetFlag(flag, value);
        State.SetName(saved.Name);
    }

    private static (byte, int, int, DateTime?, DateTime?, int) SaveHorse(PlayerEntity p) =>
        (p.Player.HorseLevel, p.Player.HorseHealth, p.Player.HorseStamina, p.Player.HorseOutSince, p.Player.HorseStaminaAt, p.Player.HorseOutMs);

    private static void RestoreHorse(PlayerEntity p, (byte, int, int, DateTime?, DateTime?, int) saved) =>
        (p.Player.HorseLevel, p.Player.HorseHealth, p.Player.HorseStamina, p.Player.HorseOutSince, p.Player.HorseStaminaAt, p.Player.HorseOutMs) = saved;

    /// <summary>A failed test: the medal stays, the wait stays</summary>
    private void Fail(PlayerEntity p)
    {
        Reset(true);
        p.SendText(Texts.Horse.TrainFailed);
    }

    /// <summary>The roll of 50 %: a win takes the medal and gives the level, full bars; a loss takes nothing and clears the wait. At 10 and 20 the wait is cleared</summary>
    internal async Task ReportAsync(PlayerEntity p)
    {
        if (State.Name == "bigdone") StartBigWait(p);
        else if (State.Name == "bigwait") await TakeBigAsync(p);
        else if (State.Name == "back") await RollAsync(p);
    }

    private async Task RollAsync(PlayerEntity p)
    {
        var o = p.HorseOptions;
        var target = State.GetFlag("target");
        if (Bag(p, o.MedalItem) is not { } medal)
        {
            p.SendText(Texts.Horse.TrainNeedMedal); // nothing lost: the roll is made when he has it
            return;
        }

        if (p.RollInclusive(1, 100) > 50)
        {
            Reset(false);
            p.SendText(Texts.Horse.TrainLost);
            return;
        }

        var (state, horse) = (SaveState(), SaveHorse(p));
        using var move = MoveScope.Begin(MoveReason.Quest);
        var granted = await p.GrantAsync(new PlayerEntity.Grant([], Spend: medal, InUnit: () =>
        {
            Reset(target is not (10 or 20));
            p.SetHorseData((byte)target); // the dismount and its packets come after the write
        }, Undo: () =>
        {
            RestoreHorse(p, horse);
            RestoreState(state);
        }));
        if (!granted.Done) return;
        p.GiveHorse((byte)target);
        p.SendText(Texts.Horse.TrainWon, target);
    }

    // ---- a big step

    private async Task StartBigAsync(PlayerEntity p)
    {
        var o = p.HorseOptions;
        var target = p.Player.HorseLevel + 1;
        var big = File.BigTestOf(target);
        var seal = HorseRules.SealOf((byte)p.Player.HorseLevel); // the Picture for 11, the Armed Horse Book for 21
        if (!string.IsNullOrEmpty(State.Name) || target is not (11 or 21)) p.SendText(Texts.Horse.TrainNoTest);
        else if (p.GetPoint(EPoint.LEVEL) < big.RiderLevel) p.SendText(Texts.Horse.TrainNeedLevel, big.RiderLevel);
        else if (HorseRules.Health(p.Player, p.UtcNow.UtcDateTime, o) <= 0) p.SendText(Texts.Horse.TrainNeedHorse, p.Player.HorseLevel);
        else if (Bag(p, seal) is null) p.SendText(Texts.Horse.TrainNeedItem, seal);
        else if (Bag(p, o.MedalItem) is not { } medal) p.SendText(Texts.Horse.TrainNeedMedal);
        else
        {
            // the medal is taken now and one unit holds it with the state, the clock and the count
            var end = Now + big.Minutes * 60;
            await StartBigUnitAsync(p, medal, target, big, end);
        }
    }

    private async Task StartBigUnitAsync(PlayerEntity p, ItemInstance medal, int target, BigTest big, int end)
    {
        var saved = SaveState();
        using var move = MoveScope.Begin(MoveReason.Quest);
        var granted = await p.GrantAsync(new PlayerEntity.Grant([], Spend: medal, InUnit: () =>
        {
            State.SetFlag("target", target);
            State.SetFlag("need", big.Count);
            State.SetFlag("kills", 0);
            State.SetFlag("until", end);
            State.SetName("big");
        }, Undo: () => RestoreState(saved)));
        if (!granted.Done) return;
        ArmTimer();
        p.SendText(Texts.Horse.TrainBigStarted, big.Count, big.Minutes);
    }

    /// <summary>The 30 minutes end by themselves, by the server's clock, whatever he does; at a login the rest is armed again (the time runs offline too)</summary>
    private void ArmTimer(bool quiet = false)
    {
        _timer?.Dispose();
        var left = State.GetFlag("until") - Now;
        if (left <= 0)
        {
            if (quiet) Reset(true); // at the login the world is not shown yet: it reads the result when he talks to the Stable Boy
            else Lose(P, Texts.Horse.TrainBigLate);
            return;
        }

        _timer = After(TimeSpan.FromSeconds(left), () =>
        {
            if (State.Name == "big") Lose(P, Texts.Horse.TrainBigLate);
        });
    }

    private void Lose(PlayerEntity p, Text why)
    {
        Reset(true);
        p.SendText(why); // the medal went when the test began: nothing else is lost
    }

    private void StartBigWait(PlayerEntity p)
    {
        var hours = p.RollInclusive(8, 16);
        State.SetFlag("ready", Now + hours * 3600);
        State.SetName("bigwait");
        p.SendText(Texts.Horse.TrainBigReported, hours);
    }

    private async Task TakeBigAsync(PlayerEntity p)
    {
        var left = State.GetFlag("ready") - Now;
        if (left > 0)
        {
            p.SendText(Texts.Horse.TrainBigWaiting, (left + 3599) / 3600);
            return;
        }

        var o = p.HorseOptions;
        var target = State.GetFlag("target");
        var big = File.BigTestOf(target);
        var seal = HorseRules.SealOf((byte)(target - 1));
        if (p.Player.Gold < big.Price || Bag(p, seal) is not { } old)
        {
            p.SendText(Texts.Horse.TrainBigPay, big.Price, seal);
            return;
        }

        var items = new List<ItemInstance> { p.ItemManager.CreateItem(p.ItemManager.GetItem(HorseRules.SealOf((byte)target))!, 1) };
        if (target == 21) items.Add(p.ItemManager.CreateItem(p.ItemManager.GetItem(o.ManualItem) ?? throw new InvalidOperationException($"Game:Horse:ManualItem {o.ManualItem} is not an item of the table"), 1));
        var (state, horse, paid) = (SaveState(), SaveHorse(p), false);
        using var move = MoveScope.Begin(MoveReason.Quest);
        var granted = await p.GrantAsync(new PlayerEntity.Grant(items, Spend: old, InUnit: () =>
        {
            if (big.Price > 0)
            {
                p.ChangeYang(-big.Price);
                paid = true;
            }

            Reset(false);
            p.SetHorseData((byte)target); // the dismount and its packets come after the write
        }, Undo: () =>
        {
            if (paid) p.ChangeYang(big.Price);
            RestoreHorse(p, horse);
            RestoreState(state);
        }));
        if (granted.Done) p.GiveHorse((byte)target);
        p.SendText(granted.Outcome switch
        {
            PlayerEntity.GrantOutcome.Granted => Texts.Horse.TrainWon,
            PlayerEntity.GrantOutcome.NoSpace => Texts.Horse.TrainNoRoom,
            _ => Texts.Horse.TrainFailed,
        }, target);
    }
}
