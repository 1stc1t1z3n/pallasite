using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The guild manager of each village (<see cref="GuildOptions.ManagerNpcs"/>): founds a guild (the conditions, then the
/// client's name window) and lets the leader disband it, asking before. The work is in <see cref="GuildFounding"/>.
/// </summary>
[Quest]
public class GuildManagerQuest : Quest
{
    private readonly GuildOptions _options;

    public GuildManagerQuest(QuestState state, IPlayerEntity player, IOptions<GameOptions> options) : base(state, player)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Guild;
    }

    public override void Init()
    {
        foreach (var npc in _options.ManagerNpcs) RegisterNpcClickEvent("Guild", npc, TalkAsync, label: Texts.Quests.GuildButton);
    }

    private void Say(Pallasite.API.Text text, params object[] args)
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

    private string Label(Pallasite.API.Text text) => text.Format(Player.Language);

    private async Task TalkAsync(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity p) return;
        Say(Texts.Guild.ManagerHello, _options.CreateMinLevel, _options.CreateFee);
        var choice = await ChoiceAsync(false, Label(Texts.Guild.ChoiceFound), Label(Texts.Guild.ChoiceDisband), Label(Texts.Guild.ChoiceClose));
        if (choice == 0)
        {
            if (await GuildFounding.CheckAsync(p, _options) is { } refusal)
            {
                Done(true);
                GuildFounding.Say(p, refusal);
                return;
            }

            Say(Texts.Guild.FoundAsk, _options.CreateFee);
            if (await ChoiceAsync(false, Label(Texts.Guild.ChoiceContinue), Label(Texts.Guild.ChoiceCancel)) != 0)
            {
                Done(true);
                return;
            }

            Done(true);
            GuildFounding.AskForName(p, _options); // the answer arrives as CG 81 (GuildCreateAnswerHandler)
        }
        else if (choice == 1)
        {
            var guild = await p.Services.GetRequiredService<Pallasite.API.Game.Guild.IGuildManager>().GetGuildForPlayerAsync(p.Player.Id);
            var leader = guild is not null && await p.Services.GetRequiredService<Pallasite.API.Game.Guild.IGuildManager>().IsLeaderAsync(p.Player.Id);
            if (!leader)
            {
                Say(guild is null ? Texts.Guild.DisbandNoGuild : Texts.Guild.DisbandNotLeader);
                Done();
                return;
            }

            Say(Texts.Guild.DisbandAsk, guild!.Name, Math.Max(_options.DisbandDelayDays, _options.WithdrawDelayDays));
            if (await ChoiceAsync(false, Label(Texts.Guild.ChoiceDisbandYes), Label(Texts.Guild.ChoiceCancel)) != 0)
            {
                Done(true);
                return;
            }

            Done(true);
            await GuildFounding.DisbandAsync(p);
        }
        else
        {
            Done(true);
        }
    }
}
