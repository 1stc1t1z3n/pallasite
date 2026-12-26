using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The Old Lady (<see cref="MarriageOptions.OldLadyNpcs"/>): she engages two characters (docs/design/marriage.md, part M3). The conditions are read three
/// times: at the first look (so nobody is asked for nothing), at the partner's answer, and in the unit itself, which only runs if the second look
/// found everything as it must be and has no await between the look and the change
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
        foreach (var npc in _options.OldLadyNpcs) RegisterNpcClickEvent("Marriage", npc, TalkAsync);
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

        Say(Texts.Marriage.Hello);
        if (await ChoiceAsync(false, Texts.Marriage.ChoiceEngage.Format(Player.Language), Texts.Marriage.ChoiceClose.Format(Player.Language)) != 0)
        {
            Done(true);
            return;
        }

        Say(Texts.Marriage.AskName);
        var name = await InputAsync();
        var partner = service.Find(name);
        if (partner is null || ReferenceEquals(partner, asker))
        {
            Say(partner is null ? Texts.Marriage.NoSuchPlayer : Texts.Marriage.SameCharacter, name.Trim());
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
                Refuse(first, asker, partner);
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
                Refuse(last, asker, partner);
                return;
            }

            var outcome = await PlayerEntity.EngageAsync(asker, partner, _options, DateTime.UtcNow);
            if (outcome == PlayerEntity.PairOutcome.Done)
            {
                await service.EnterAsync(asker); // the row is written: each has his view of the pair
                await service.EnterAsync(partner);
            }

            Tell(outcome, asker, partner);
        }
        finally
        {
            service.Release(npcVid, asker.Player.Id);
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
    private void Refuse(MarriageVerdict verdict, PlayerEntity asker, PlayerEntity partner)
    {
        var who = verdict.ThePartner ? partner : asker;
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
            MarriageRefusal.NoRing => Texts.Marriage.NoRing,
            MarriageRefusal.NoOutfit => Texts.Marriage.NoOutfit,
            MarriageRefusal.NoYang => Texts.Marriage.NoYang,
            MarriageRefusal.ServedAlready => Texts.Marriage.ServedAlready,
            _ => Texts.Marriage.NotDone,
        };
        foreach (var p in new[] { asker, partner })
        {
            if (p.LeftTheGame) continue;
            switch (verdict.Reason)
            {
                case MarriageRefusal.Level: p.SendText(text, name, _options.MinLevel); break;
                case MarriageRefusal.LevelGap: p.SendText(text, _options.MaxLevelGap); break;
                case MarriageRefusal.NoYang: p.SendText(text, _options.EngageYang, name); break;
                case MarriageRefusal.Closed or MarriageRefusal.Kingdom or MarriageRefusal.Sex or MarriageRefusal.ServedAlready or MarriageRefusal.SameCharacter or MarriageRefusal.NotPaired or MarriageRefusal.TooSoon:
                    p.SendText(text);
                    break;
                default: p.SendText(text, name); break;
            }
        }
    }
}
