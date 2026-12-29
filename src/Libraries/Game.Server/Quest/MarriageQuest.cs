using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The Old Lady (<see cref="MarriageOptions.OldLadyNpcs"/>) and the village guardian (<see cref="MarriageOptions.GuardianNpcs"/>): she engages two characters (docs/design/marriage.md, part M3). The conditions are read three
/// times: at the first look (so nobody is asked for nothing), at the partner's answer, and in the unit itself, which only runs if the second look
/// found everything as it must be and has no await between the look and the change. The guardian ends a pair, together or alone (part M4), and takes a leftover
/// Wedding Ring
/// </summary>
[Quest]
public class MarriageQuest : Quest
{
    private readonly MarriageOptions _options;

    public MarriageQuest(QuestState state, IPlayerEntity player, IOptions<GameOptions> options) : base(state, player)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Marriage;
    }

    public override void Init()
    {
        foreach (var npc in _options.OldLadyNpcs) RegisterNpcClickEvent("Marriage", npc, TalkAsync, label: Texts.Quests.MarriageButton);
        foreach (var npc in _options.GuardianNpcs) RegisterNpcClickEvent("Marriage", npc, GuardianAsync, label: Texts.Quests.MarriageButton);
        if (_options.PlannerNpc != 0) RegisterNpcClickEvent("Marriage", _options.PlannerNpc, PlannerAsync, label: Texts.Quests.MarriageButton);
    }

    private void Say(Text text, params object[] args)
    {
        var language = Player.Language;
        var line = args.Length switch
        {
            0 => text.Format(language),
            1 => text.Format(language, QuestTexts.Arg(args[0], language)),
            _ => text.Format(language, QuestTexts.Arg(args[0], language), QuestTexts.Arg(args[1], language)),
        };
        foreach (var part in line.Split('\n')) Text(part);
    }

    private async Task TalkAsync(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity asker) return;
        var service = asker.Services.GetRequiredService<MarriageService>();
        if (!_options.IsOpen)
        {
            Say(Texts.Marriage.Closed);
            Done();
            return;
        }

        if (!asker.MarriageRead)
        {
            Say(Texts.Marriage.NotReadYet);
            Done();
            return;
        }

        await service.SettleAsync(asker); // what a lost ceremony still owes him
        if (asker.Marriage is { } pair && (pair.State == MarriageState.Engaged || service.WeddingOf(pair.RowId) is not null))
        {
            Say(Texts.Marriage.EngagedHello);
            var go = await ChoiceAsync(false, Texts.Marriage.ChoiceWedding.Format(Player.Language), Texts.Marriage.ChoiceClose.Format(Player.Language)) == 0;
            Done(true);
            if (go) await service.GoToWeddingAsync(asker, npcVid);
            return;
        }

        Say(Texts.Marriage.Hello);
        var weddings = service.OpenWeddings(asker);
        var choice = weddings.Count == 0
            ? await ChoiceAsync(false, Texts.Marriage.ChoiceEngage.Format(Player.Language), Texts.Marriage.ChoiceClose.Format(Player.Language))
            : await ChoiceAsync(false, Texts.Marriage.ChoiceEngage.Format(Player.Language), Texts.Marriage.ChoiceClose.Format(Player.Language),
                Texts.Marriage.ChoiceAttend.Format(Player.Language));
        if (choice == 2)
        {
            await AttendAsync(asker, service, weddings);
            return;
        }

        if (choice != 0)
        {
            Done(true);
            return;
        }

        Say(Texts.Marriage.AskName);
        var name = await InputAsync();
        if (asker.RefuseWatching()) return; // a proposal would name him
        var partner = service.Find(name);
        if (partner is null || ReferenceEquals(partner, asker))
        {
            Say(partner is null ? Texts.Marriage.NoSuchPlayer : Texts.Marriage.SameCharacter, name.Trim());
            Done();
            return;
        }

        if (!partner.MarriageRead)
        {
            Say(Texts.Marriage.NotReadYet);
            Done();
            return;
        }

        if (!service.TryServe(npcVid, asker.Player.Id))
        {
            Say(Texts.Marriage.ServedAlready);
            Done();
            return;
        }

        try
        {
            // the first look: before anybody is asked
            var first = MarriageRules.Engage(asker.AsSpouse(_options, npcVid, ownDialog: true), partner.AsSpouse(_options, npcVid, ownDialog: false), _options, npcServesAnother: false);
            if (!first.Allowed)
            {
                Done(true);
                Refuse(first, asker, partner, _options.EngageYang, Texts.Marriage.NoRing);
                return;
            }

            if (!service.TryNoteAsk(partner.Player.Id))
            {
                Done(true);
                asker.SendText(Texts.Marriage.AskedJustNow, partner.Player.Name);
                return;
            }

            Say(Texts.Marriage.Waiting, partner.Player.Name);
            Done(true);
            var yes = await service.AskAsync(partner, Texts.Marriage.Question.Format(partner.Language, asker.Player.Name), Texts.Marriage.Yes.Format(partner.Language),
                Texts.Marriage.No.Format(partner.Language));
            if (!yes)
            {
                if (!asker.LeftTheGame) asker.SendText(Texts.Marriage.PartnerSaidNo, partner.Player.Name);
                return;
            }

            // the last look, at the answer: both read again, no dialog of either is open now, and nothing is awaited between it and the unit
            var last = MarriageRules.Engage(asker.AsSpouse(_options, npcVid, ownDialog: false), partner.AsSpouse(_options, npcVid, ownDialog: false), _options, npcServesAnother: false);
            if (!last.Allowed)
            {
                Refuse(last, asker, partner, _options.EngageYang, Texts.Marriage.NoRing);
                return;
            }

            var outcome = await PlayerEntity.EngageAsync(asker, partner, _options, service.Now);
            if (outcome == PlayerEntity.PairOutcome.Done) service.NotePairChanged();
            if (outcome is not PlayerEntity.PairOutcome.Unknown)
            {
                asker.MarriageRead = partner.MarriageRead = false; // what is in memory is not the table's any more
                await service.EnterAsync(asker); // the row is written, or refused because the table moved: each reads his pair again
                await service.EnterAsync(partner);
            }

            Tell(outcome, asker, partner);
            if (outcome == PlayerEntity.PairOutcome.Done) await service.StartWeddingAsync(asker, partner); // nothing when weddings are closed
        }
        finally
        {
            service.Release(npcVid, asker.Player.Id);
        }
    }


    /// <summary>The list of the weddings going on: the one picked takes the guest in</summary>
    private async Task AttendAsync(PlayerEntity asker, MarriageService service, List<(MarriageService.Wedding Wedding, string Couple)> weddings)
    {
        // ponytail: the first 20 only, a dialog has no pages; page it if a server raises MaxWeddings past that
        var shown = weddings.Take(20).ToList();
        var picked = await ChoiceAsync(false, [.. shown.Select(x => x.Couple), Texts.Marriage.ChoiceClose.Format(Player.Language)]);
        Done(true);
        if (picked < shown.Count) service.Attend(asker, shown[picked].Wedding);
    }

    /// <summary>The Wedding Planner, in the copy of a ceremony: he marries the pair (the partner says yes), and ends the wedding when either of the two says so</summary>
    private async Task PlannerAsync(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity asker) return;
        var service = asker.Services.GetRequiredService<MarriageService>();
        if (!asker.MarriageRead)
        {
            Say(Texts.Marriage.NotReadYet);
            Done();
            return;
        }

        Say(Texts.Marriage.PlannerHello);
        if (asker.Marriage is not { } view || service.WeddingOf(view.RowId) is not { } wedding || asker.Map != wedding.Copy)
        {
            Done();
            return;
        }

        var married = view.State == MarriageState.Married;
        var action = married ? Texts.Marriage.ChoiceEndWedding : Texts.Marriage.ChoiceMarry;
        // the two, married or about to be, also set the hall's music (when the server has a file for it), night and snow: free, on and off
        var mood = wedding.Copy.Mood;
        List<(WeddingMood Mood, Text Label)> moods =
        [
            (WeddingMood.Night, (mood & WeddingMood.Night) != 0 ? Texts.Marriage.ChoiceDay : Texts.Marriage.ChoiceNight),
            (WeddingMood.Snow, (mood & WeddingMood.Snow) != 0 ? Texts.Marriage.ChoiceStopSnow : Texts.Marriage.ChoiceSnow),
        ];
        if (_options.WeddingMusic.Length > 0) moods.Insert(0, (WeddingMood.Music, (mood & WeddingMood.Music) != 0 ? Texts.Marriage.ChoiceStopMusic : Texts.Marriage.ChoiceMusic));
        var picked = await ChoiceAsync(false, [.. moods.Select(x => x.Label).Prepend(action).Append(Texts.Marriage.ChoiceClose).Select(x => x.Format(Player.Language))]);
        if (picked != 0)
        {
            Done(true);
            if (picked <= moods.Count && service.WeddingOf(view.RowId) == wedding && asker.Map == wedding.Copy)
            {
                // to what the label said, not turned round: the other of the two may have switched it while this dialog was open
                var chosen = moods[picked - 1].Mood;
                wedding.Copy.Mood = (mood & chosen) != 0 ? wedding.Copy.Mood & ~chosen : wedding.Copy.Mood | chosen;
            }
            return;
        }

        if (married)
        {
            // either of the two ends it, with no question to the other (the public pages)
            Done(true);
            if (service.WeddingOf(view.RowId) != wedding || !service.TryEndByPlanner(wedding)) return;
            asker.SendText(Texts.Marriage.WeddingEnds);
            if (service.OnlinePartnerOf(asker) is { LeftTheGame: false } other) other.SendText(Texts.Marriage.WeddingEnds);
            return;
        }

        Say(Texts.Marriage.AskName);
        var name = await InputAsync();
        if (!string.Equals(name.Trim(), view.PartnerName, StringComparison.OrdinalIgnoreCase))
        {
            Say(Texts.Marriage.WrongName);
            Done();
            return;
        }

        if (service.OnlinePartnerOf(asker) is { MarriageRead: false })
        {
            Say(Texts.Marriage.NotReadYet);
            Done();
            return;
        }

        if (service.OnlinePartnerOf(asker) is not { LeftTheGame: false } partner || partner.Map != wedding.Copy)
        {
            Say(Texts.Marriage.NotHere, view.PartnerName);
            Done();
            return;
        }

        if (!service.TryServe(npcVid, asker.Player.Id))
        {
            Say(Texts.Marriage.ServedAlready);
            Done();
            return;
        }

        try
        {
            MarriageVerdict Look(bool ownDialog) => MarriageRules.Marry(view.ToRow(asker.Player.Id), asker.AsSpouse(_options, npcVid, ownDialog), partner.AsSpouse(_options, npcVid, ownDialog: false));

            var first = Look(ownDialog: true);
            if (!first.Allowed)
            {
                Done(true);
                Refuse(first, asker, partner, 0, Texts.Marriage.NoWeddingRing);
                return;
            }

            if (!service.TryNoteAsk(partner.Player.Id))
            {
                Done(true);
                asker.SendText(Texts.Marriage.AskedJustNow, partner.Player.Name);
                return;
            }

            Say(Texts.Marriage.Waiting, partner.Player.Name);
            Done(true);
            var yes = await service.AskAsync(partner, Texts.Marriage.MarryQuestion.Format(partner.Language, asker.Player.Name), Texts.Marriage.Yes.Format(partner.Language),
                Texts.Marriage.No.Format(partner.Language));
            if (!yes)
            {
                if (!asker.LeftTheGame) asker.SendText(Texts.Marriage.PartnerSaidNo, partner.Player.Name);
                return;
            }

            // read again: the hour may have ended, one may have left, and a divorce may have gone through
            if (service.WeddingOf(view.RowId) != wedding || asker.Marriage?.RowId != view.RowId || partner.Marriage?.RowId != view.RowId ||
                asker.Map != wedding.Copy || partner.Map != wedding.Copy) return;
            if (asker.Marriage.State != MarriageState.Engaged) return;
            var last = Look(ownDialog: false);
            if (!last.Allowed)
            {
                Refuse(last, asker, partner, 0, Texts.Marriage.NoWeddingRing);
                return;
            }

            var outcome = await PlayerEntity.PairUnitAsync(asker, default, partner, default, PairChangeKind.Marry, service.Now);
            if (outcome == PlayerEntity.PairOutcome.Done)
            {
                service.NotePairChanged();
                service.SayVows(wedding);
                foreach (var one in new[] { asker, partner })
                {
                    if (one.Marriage is not { } now || now.RowId != view.RowId) continue;
                    (now.State, now.CeremonyUntil, now.MarriedAt) = (MarriageState.Married, null, service.Now);
                }

                asker.SendText(Texts.Marriage.Married, partner.Player.Name);
                partner.SendText(Texts.Marriage.Married, asker.Player.Name);
            }
            else if (outcome != PlayerEntity.PairOutcome.Unknown)
            {
                asker.SendText(Texts.Marriage.NotDone);
                partner.SendText(Texts.Marriage.NotDone);
                await service.EnterAsync(asker); // the row moved or is gone: each reads again, and is paid what is owed
                await service.EnterAsync(partner);
            }
        }
        finally
        {
            service.Release(npcVid, asker.Player.Id);
        }
    }

    private async Task GuardianAsync(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity asker) return;
        var service = asker.Services.GetRequiredService<MarriageService>();
        if (!_options.Enabled)
        {
            Say(Texts.Marriage.Closed);
            Done();
            return;
        }

        if (!asker.MarriageRead)
        {
            Say(Texts.Marriage.NotReadYet);
            Done();
            return;
        }

        var label = (Text text) => text.Format(Player.Language);
        if (asker.Marriage is not { } view)
        {
            // no pair: a Wedding Ring left from a pair the other ended is taken for nothing
            if (asker.RingOf(_options.WeddingRing) is null)
            {
                Say(Texts.Marriage.NoPair);
                Done();
                return;
            }

            Say(Texts.Marriage.LeftoverHello);
            if (await ChoiceAsync(false, label(Texts.Marriage.ChoiceHandIn), label(Texts.Marriage.ChoiceClose)) != 0)
            {
                Done(true);
                return;
            }

            Done(true);
            var handed = await asker.HandInRingAsync(_options, service.Now);
            if (handed == PlayerEntity.PairOutcome.Done) asker.SendText(Texts.Marriage.RingTaken);
            else if (handed != PlayerEntity.PairOutcome.Unknown) asker.SendText(Texts.Marriage.NotDone);
            return;
        }

        Say(Texts.Marriage.LovePoints, service.PointsOf(asker));
        Say(Texts.Marriage.GuardianHello, _options.DivorceAfterHours);
        var choice = await ChoiceAsync(false, label(Texts.Marriage.ChoiceTogether), label(Texts.Marriage.ChoiceAlone), label(Texts.Marriage.ChoiceClose));
        if (choice > 1)
        {
            Done(true);
            return;
        }

        var partnerId = view.PartnerId;
        var partner = service.OnlinePartnerOf(asker);
        if (choice == 0 && partner is { MarriageRead: false })
        {
            Say(Texts.Marriage.NotReadYet);
            Done();
            return;
        }

        if (choice == 0 && partner is null)
        {
            Say(Texts.Marriage.NotHere, view.PartnerName);
            Done();
            return;
        }

        if (!service.TryServe(npcVid, asker.Player.Id))
        {
            Say(Texts.Marriage.ServedAlready);
            Done();
            return;
        }

        try
        {
            var now = service.Now;
            var row = view.ToRow(asker.Player.Id);
            if (choice == 0)
            {
                await DivorceTogetherAsync(service, asker, partner!, row, npcVid);
                return;
            }

            // alone: the cost is told and asked again, the partner may be anywhere
            var first = MarriageRules.DivorceAlone(row, asker.AsSpouse(_options, npcVid, ownDialog: true), now, _options);
            if (!first.Allowed)
            {
                Done(true);
                Refuse(first, asker, null, _options.DivorceAloneYang, Texts.Marriage.NoWeddingRing);
                return;
            }

            Say(Texts.Marriage.ConfirmAlone, _options.DivorceAloneYang);
            if (await ChoiceAsync(false, label(Texts.Marriage.Yes), label(Texts.Marriage.No)) != 0)
            {
                Done(true);
                return;
            }

            Done(true);
            var last = MarriageRules.DivorceAlone(asker.Marriage?.ToRow(asker.Player.Id) ?? row, asker.AsSpouse(_options, npcVid, ownDialog: false), now, _options);
            if (!last.Allowed || asker.Marriage?.PartnerId != partnerId)
            {
                Refuse(last.Allowed ? new MarriageVerdict(MarriageRefusal.NotPaired, false) : last, asker, null, _options.DivorceAloneYang, Texts.Marriage.NoWeddingRing);
                return;
            }

            var outcome = await asker.DivorceAloneAsync(_options, now);
            if (outcome == PlayerEntity.PairOutcome.Done)
            {
                service.NotePairChanged();
                service.CloseWedding(view.RowId);
                asker.Marriage = null;
                asker.SendText(Texts.Marriage.Divorced);
                if (service.OnlinePartnerOf(partnerId) is { } other && other.Marriage?.PartnerId == asker.Player.Id)
                {
                    other.Marriage = null; // he is told; one who is offline reads no row at his next login
                    other.SendText(Texts.Marriage.DivorcedYou, asker.Player.Name);
                }
            }
            else if (outcome != PlayerEntity.PairOutcome.Unknown)
            {
                asker.SendText(Texts.Marriage.NotDone);
                await service.EnterAsync(asker); // refused because his row is gone (or moved): his pair is read again
            }
        }
        finally
        {
            service.Release(npcVid, asker.Player.Id);
        }
    }

    private async Task DivorceTogetherAsync(MarriageService service, PlayerEntity asker, PlayerEntity partner, Marriage row, uint npcVid)
    {
        var now = service.Now;
        var first = MarriageRules.DivorceTogether(row, asker.AsSpouse(_options, npcVid, ownDialog: true), partner.AsSpouse(_options, npcVid, ownDialog: false), now, _options);
        if (!first.Allowed)
        {
            Done(true);
            Refuse(first, asker, partner, _options.DivorceTogetherYang, Texts.Marriage.NoWeddingRing);
            return;
        }

        Say(Texts.Marriage.Waiting, partner.Player.Name);
        Done(true);
        var yes = await service.AskAsync(partner, Texts.Marriage.DivorceQuestion.Format(partner.Language, asker.Player.Name, _options.DivorceTogetherYang),
            Texts.Marriage.Yes.Format(partner.Language), Texts.Marriage.No.Format(partner.Language));
        if (!yes)
        {
            if (!asker.LeftTheGame) asker.SendText(Texts.Marriage.PartnerSaidNo, partner.Player.Name);
            return;
        }

        var stillPaired = asker.Marriage?.PartnerId == partner.Player.Id && partner.Marriage?.PartnerId == asker.Player.Id;
        var last = stillPaired
            ? MarriageRules.DivorceTogether(row, asker.AsSpouse(_options, npcVid, ownDialog: false), partner.AsSpouse(_options, npcVid, ownDialog: false), now, _options)
            : new MarriageVerdict(MarriageRefusal.NotPaired, false);
        if (!last.Allowed)
        {
            Refuse(last, asker, partner, _options.DivorceTogetherYang, Texts.Marriage.NoWeddingRing);
            return;
        }

        var outcome = await PlayerEntity.DivorceTogetherAsync(asker, partner, _options, now);
        if (outcome == PlayerEntity.PairOutcome.Done)
        {
            service.NotePairChanged();
            service.CloseWedding(row.Id);
            asker.Marriage = null;
            partner.Marriage = null;
            asker.SendText(Texts.Marriage.Divorced);
            partner.SendText(Texts.Marriage.Divorced);
        }
        else if (outcome != PlayerEntity.PairOutcome.Unknown)
        {
            asker.SendText(Texts.Marriage.NotDone);
            partner.SendText(Texts.Marriage.NotDone);
            await service.EnterAsync(asker); // refused because the row is gone (or moved): both read their pair again
            await service.EnterAsync(partner);
        }
    }

    private static void Tell(PlayerEntity.PairOutcome outcome, PlayerEntity asker, PlayerEntity partner)
    {
        switch (outcome)
        {
            case PlayerEntity.PairOutcome.Done:
                asker.SendText(Texts.Marriage.Engaged, partner.Player.Name);
                partner.SendText(Texts.Marriage.Engaged, asker.Player.Name);
                break;
            case PlayerEntity.PairOutcome.NoSpace:
                asker.SendText(Texts.Marriage.NoSpace, asker.Player.Name);
                partner.SendText(Texts.Marriage.NoSpace, asker.Player.Name);
                break;
            case PlayerEntity.PairOutcome.Unknown:
                break; // both sessions end: nobody is there to read a text
            default:
                asker.SendText(Texts.Marriage.NotDone);
                partner.SendText(Texts.Marriage.NotDone);
                break;
        }
    }

    /// <summary>Says why not to both, naming the one the refusal is about</summary>
    private void Refuse(MarriageVerdict verdict, PlayerEntity asker, PlayerEntity? partner, long yang, Text noRing)
    {
        var who = verdict.ThePartner && partner is not null ? partner : asker;
        var name = who.Player.Name;
        var text = verdict.Reason switch
        {
            MarriageRefusal.Closed => Texts.Marriage.Closed,
            MarriageRefusal.SameCharacter => Texts.Marriage.SameCharacter,
            MarriageRefusal.NotHere => Texts.Marriage.NotHere,
            MarriageRefusal.Dead => Texts.Marriage.Dead,
            MarriageRefusal.Busy => Texts.Marriage.Busy,
            MarriageRefusal.TooFar => Texts.Marriage.TooFar,
            MarriageRefusal.Level => Texts.Marriage.Level,
            MarriageRefusal.LevelGap => Texts.Marriage.LevelGap,
            MarriageRefusal.Kingdom => Texts.Marriage.Kingdom,
            MarriageRefusal.Sex => Texts.Marriage.Sex,
            MarriageRefusal.AlreadyPaired => Texts.Marriage.AlreadyPaired,
            MarriageRefusal.ChangingKingdom => Texts.Marriage.ChangingKingdom,
            MarriageRefusal.NoRing => noRing,
            MarriageRefusal.TooSoon => Texts.Marriage.TooSoon,
            MarriageRefusal.NotPaired => Texts.Marriage.NoPair,
            MarriageRefusal.NoOutfit => Texts.Marriage.NoOutfit,
            MarriageRefusal.NoYang => Texts.Marriage.NoYang,
            MarriageRefusal.ServedAlready => Texts.Marriage.ServedAlready,
            _ => Texts.Marriage.NotDone,
        };
        foreach (var p in partner is null ? new[] { asker } : new[] { asker, partner })
        {
            if (p.LeftTheGame) continue;
            switch (verdict.Reason)
            {
                case MarriageRefusal.Level: p.SendText(text, name, _options.MinLevel); break;
                case MarriageRefusal.LevelGap: p.SendText(text, _options.MaxLevelGap); break;
                case MarriageRefusal.NoYang: p.SendText(text, yang, name); break;
                case MarriageRefusal.TooSoon: p.SendText(text, _options.DivorceAfterHours); break;
                case MarriageRefusal.Closed or MarriageRefusal.Kingdom or MarriageRefusal.Sex or MarriageRefusal.ServedAlready or MarriageRefusal.SameCharacter or MarriageRefusal.NotPaired:
                    p.SendText(text);
                    break;
                default: p.SendText(text, name); break;
            }
        }
    }
}
