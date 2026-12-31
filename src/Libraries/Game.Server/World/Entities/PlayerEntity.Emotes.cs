using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.World.Entities;

// The emotions (docs/design/social/emotions.md). The ones around see them; the ones for two need the other near, both free and his yes. On the tick
public partial class PlayerEntity
{
    // our choices: the public pages give no number
    internal const int EmoteRange = 300, EmoteAnswerSeconds = 15, EmoteAskAgainSeconds = 30, EmoteAllowedMost = 100;
    private static readonly TimeSpan EmotePace = TimeSpan.FromSeconds(1);

    private TimeSpan? _lastEmoteAt, _lastAllowAt;
    private HashSet<uint>? _emoteAllowed; // player ids this player takes emotions from without being asked (/emotion_allow), for the session
    private Dictionary<uint, TimeSpan>? _emoteAskAgainAt; // asker: player id -> HitClock before which he is not asked again

    /// <summary>Takes no emotion for two from anybody (<c>/emotion_block</c>, or the second answer of the question), for the session</summary>
    internal bool RefusesEmotes { get; set; }

    internal void Emote(string command, bool forTwo, bool otherSex)
    {
        if (!forTwo)
        {
            if (MayEmote() && TakeEmotePace(ref _lastEmoteAt)) PlayEmote(command, Target?.Vid ?? 0, null);
            return;
        }

        if (Target is not PlayerEntity other || other == this || other.IsHiddenFrom(this))
        {
            this.SendText(Texts.Commands.EmoteNeedsTarget);
            return;
        }

        if (!TakeEmotePace(ref _lastEmoteAt) || !MayEmoteWith(other, otherSex)) return;
        if (other._emoteAllowed?.Contains(Player.Id) == true)
        {
            PlayEmote(command, other.Vid, other);
            return;
        }

        if (_emoteAskAgainAt is not null && _emoteAskAgainAt.TryGetValue(other.Player.Id, out var again) && HitClock < again)
        {
            this.SendText(Texts.Emotes.Wait, (int)Math.Ceiling((again - HitClock).TotalSeconds));
            return;
        }

        if (other.GetQuestInstance<Quest.InternalQuest>() is not { } quest) return; // nothing to ask with
        DropExpired(_emoteAskAgainAt ??= [], HitClock);
        _emoteAskAgainAt[other.Player.Id] = HitClock + TimeSpan.FromSeconds(EmoteAskAgainSeconds);
        this.SendText(Texts.Emotes.Asked, other.Name);
        _ = other.AskEmoteAsync(this, quest, command, otherSex);
    }

    /// <summary><c>/emotion_allow</c>: this player takes the emotions of the one with this vid without being asked</summary>
    internal void AllowEmotesOf(uint vid)
    {
        if (NearbyEntities.FirstOrDefault(e => e.Vid == vid) is not PlayerEntity other || other.IsHiddenFrom(this)) return;
        if (!TakeEmotePace(ref _lastAllowAt)) return; // its line reaches another player: a pace of its own
        _emoteAllowed ??= [];
        if (_emoteAllowed.Count >= EmoteAllowedMost || !_emoteAllowed.Add(other.Player.Id)) return; // told once
        this.SendText(Texts.Emotes.YouAllow, other.Name);
        if (!other.TakesNoEmotesFrom(this)) other.SendText(Texts.Emotes.AllowsYou, Name);
    }

    /// <summary>Whether this player may show any emotion now; he is told why not</summary>
    private bool MayEmote()
    {
        if (Dead) this.SendText(Texts.Refusal.Dead);
        else if (IsPolymorphed) this.SendText(Texts.Polymorph.NotNow);
        else if (Map is Pallasite.Game.World.Map { ForWedding: true }) return MayEmoteAtAWedding();
        else if (_special.AsksEmotionMask && !_specialGains.EmotionMask) this.SendText(Texts.Emotes.NeedsMask);
        else return !IsDisabled;
        return false;
    }

    // no mask is asked at a wedding; a guest below the level only watches
    private bool MayEmoteAtAWedding()
    {
        var options = Services.GetRequiredService<MarriageService>().Options;
        if (Marriage is null && GetPoint(EPoint.LEVEL) < options.GuestLevel) this.SendText(MarriageRead ? Texts.Marriage.OnlyWatching : Texts.Marriage.NotReadYet);
        else return !IsDisabled;
        return false;
    }

    private bool MayEmoteWith(PlayerEntity other, bool otherSex)
    {
        if (!MayEmote()) return false;
        // a married pair of one sex may kiss too: the server lets any two marry (docs/design/social/marriage.md)
        var married = Marriage is { State: MarriageState.Married } pair && pair.PartnerId == other.Player.Id;
        if (otherSex && !married && Player.PlayerClass.GetGender() == other.Player.PlayerClass.GetGender()) this.SendText(MarriageRead ? Texts.Emotes.SameSex : Texts.Marriage.NotReadYet);
        else if (WhyNot(Activity.Emote) is { } mine)
        {
            if (mine.Text is { } why) this.SendText(why);
        }
        else if (other.TakesNoEmotesFrom(this)) this.SendText(Texts.Emotes.Refuses, other.Name);
        else if (!ReferenceEquals(Map, other.Map) || this.DistanceTo(other) > EmoteRange) this.SendText(Texts.Emotes.TooFar);
        else if (other.IsPolymorphed || other.IsDisabled || other.WhyNot(Activity.Emote) is not null) this.SendText(Texts.Emotes.OtherBusy, other.Name);
        else return true;
        return false;
    }

    // he refuses them all, or blocks whispers: the client has no box of its own for emotions, and somebody who is not to talk to him asks nothing
    private bool TakesNoEmotesFrom(PlayerEntity asker) => RefusesEmotes || RefusesFrom(asker, Friends.BlockMode.Whisper);

    /// <summary>Takes off the players whose wait is over, so the list of the asked ones holds only the last <see cref="EmoteAskAgainSeconds"/></summary>
    internal static void DropExpired(Dictionary<uint, TimeSpan> until, TimeSpan now)
    {
        foreach (var (player, at) in until)
        {
            if (at <= now) until.Remove(player); // a dictionary may be shrunk while it is walked
        }
    }

    private bool TakeEmotePace(ref TimeSpan? lastAt)
    {
        if (lastAt is { } last && HitClock - last < EmotePace) return false;
        lastAt = HitClock;
        return true;
    }

    // the line the client runs, the same bytes for everybody who sees it: one packet for all. A target the viewer may not know goes as 0 (one
    // more packet, made only then)
    private void PlayEmote(string command, uint targetVid, PlayerEntity? other)
    {
        var hidden = (other ?? Target) is PlayerEntity { Hidden: true } target ? target : null;
        var packet = EmoteLine(command, targetVid);
        ChatOutcoming? untargeted = null;
        Connection.Send(hidden?.IsHiddenFrom(this) == true ? untargeted = EmoteLine(command, 0) : packet);
        foreach (var entity in NearbyEntities)
        {
            if (entity is not PlayerEntity near || IsHiddenFrom(near) || other?.IsHiddenFrom(near) == true) continue;
            near.Connection.Send(hidden?.IsHiddenFrom(near) == true ? untargeted ??= EmoteLine(command, 0) : packet);
        }
    }

    private ChatOutcoming EmoteLine(string command, uint targetVid) =>
        new() { MessageType = ChatMessageType.COMMAND, Vid = 0, Empire = Empire, Message = $"{command} {Vid} {targetVid}" };

    // on the one who is asked
    private async Task AskEmoteAsync(PlayerEntity asker, Quest.InternalQuest quest, string command, bool otherSex)
    {
        var language = ((IPlayerEntity)this).Language;
        long timer = 0;
        timer = _events.EnqueueEvent(() =>
        {
            if (timer == 0) return TimeSpan.Zero;
            timer = 0;
            quest.CloseAsk(); // the time is up: the same as no answer
            return TimeSpan.Zero;
        }, TimeSpan.FromSeconds(EmoteAnswerSeconds));
        try
        {
            var question = command switch
            {
                "kiss" => Texts.Emotes.AskKiss,
                "french_kiss" => Texts.Emotes.AskFrenchKiss,
                _ => Texts.Emotes.AskSlap,
            };
            var answer = await quest.AskAsync([question.Format(language, asker.Name)],
                Texts.Emotes.Yes.Format(language), Texts.Emotes.No.Format(language), never: Texts.Emotes.NoMore.Format(language));
            if (answer is Quest.QuestionAnswer.Yes)
            {
                quest.EndQuest(); // the question is a dialog: it must not count against its own answer
                if (asker.MayEmoteWith(this, otherSex)) asker.PlayEmote(command, Vid, this); // all looked at again: the answer took time
                return;
            }

            if (answer is Quest.QuestionAnswer.Never)
            {
                RefusesEmotes = true;
                this.SendText(Texts.Emotes.BlockOn);
            }

            asker.SendText(Texts.Emotes.SaidNo, Name);
        }
        catch (OperationCanceledException)
        {
            // cancelled by a death, a warp or a logout
        }
        finally
        {
            if (timer != 0) _events.CancelEvent(timer);
            timer = 0;
        }
    }
}
