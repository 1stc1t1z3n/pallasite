using Pallasite.Game.World.Entities;
using CommandLine;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.Commands;

[Command("item", "Puts the given item in the inventory")]
internal class ItemCommand : ICommandHandler<ItemCommandOptions>
{
    private readonly IItemManager _itemManager;
    private readonly IItemRepository _itemRepository;
    private readonly ISkillManager _skillManager;
    private readonly SkillsOptions _skillsOptions;
    private readonly CreationBonuses _creation;

    public ItemCommand(IItemManager itemManager, IItemRepository itemRepository, ISkillManager skillManager,
        IOptions<GameOptions> gameOptions, CreationBonuses creation)
    {
        _creation = creation;
        _itemManager = itemManager;
        _itemRepository = itemRepository;
        _skillManager = skillManager;
        _skillsOptions = gameOptions.Value.Skills;
    }

    public async Task ExecuteAsync(CommandContext<ItemCommandOptions> context)
    {
        var item = _itemManager.GetItem(context.Arguments.ItemId);
        if (item is null)
        {
            context.Player.SendText(Texts.Gm.ItemNotFound);
            return;
        }

        // todo: Move to "instantiation of item" logic ?
        if (item.Id == _skillsOptions.GenericSkillBookId)
        {
            var skillBookId = 0U;
            do
            {
                skillBookId = CoreRandom.GenerateUInt32(1, 112);

                if (!Enum.TryParse<ESkill>(skillBookId.ToString(), out var skillId))
                {
                    continue;
                }

                var skill = _skillManager.GetSkill(skillId);
                if (skill is null)
                {
                    continue;
                }

                break;
            } while (true);

            var bookId = _skillsOptions.SkillBookStartId + skillBookId;

            item = _itemManager.GetItem(bookId);
            if (item is null)
            {
                context.Player.SendText(Texts.Gm.SkillBookNotFound, bookId);
                return;
            }
        }

        var instance = _itemManager.CreateItem(item, context.Arguments.Count);
        _creation.Draw(item, instance);
        instance.PlayerId = context.Player.Player.Id;
        if (!await PlayerEntity.GiveAsync(context.Player, instance))
        {
            context.Player.SendText(Texts.Gm.NoRoom);
            return;
        }

        GmCommandChange.Note($"{context.Player.Name}: given item {item.Id} x{context.Arguments.Count}{CreationBonuses.ForTheLog(instance)}");
    }
}

public class ItemCommandOptions
{
    [Value(0)] public uint ItemId { get; set; }

    [Value(1)] public byte Count { get; set; } = 1;
}