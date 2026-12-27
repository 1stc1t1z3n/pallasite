using Pallasite.API;
using Pallasite.API.Packets.Quest;

namespace Pallasite.Game.Quest;

/// <summary>The names of the things the marks of a text point at, from the game's data: an item or a monster by its number (the name in the data)</summary>
internal sealed class GameMarkNames(IItemManager? items, IMonsterManager? monsters) : IMarkNames
{
    public string? NameOf(MarkKind kind, string arg)
    {
        if (!uint.TryParse(arg, out var vnum)) return null;
        var name = kind switch
        {
            MarkKind.Item => items?.GetItem(vnum)?.TranslatedName,
            MarkKind.Monster => monsters?.GetMonster(vnum)?.TranslatedName,
            _ => null,
        };
        return string.IsNullOrEmpty(name) ? null : name;
    }

    public uint IdOf(MarkKind kind, string arg) => kind switch
    {
        MarkKind.Item or MarkKind.Monster => uint.TryParse(arg, out var vnum) ? vnum : 0,
        MarkKind.Key => QuestMarks.Keys.GetValueOrDefault(arg),
        _ => 0,
    };
}

/// <summary>The quest window's page (<see cref="QuestPage"/>, 0xEE): what a quest shows in one page, built from the same things that pay and count</summary>
internal static class QuestWindow
{
    /// <summary>The texts of a page's lines in one body, a paragraph between the lines; a text with marks keeps them, any other is plain</summary>
    public static byte[] BodyOf(QuestTexts texts, string quest, IReadOnlyList<string> keys, Language language, IMarkNames names, object?[]? args = null, IReadOnlyList<object?[]>? argsOf = null)
    {
        args ??= [];
        var cleaned = new object?[args.Length];
        for (var i = 0; i < args.Length; i++) cleaned[i] = QuestTexts.Arg(args[i], language);
        var pieces = new List<MarkPiece>();
        for (var k = 0; k < keys.Count; k++)
        {
            var key = keys[k];
            if (pieces.Count > 0) pieces.Add(new MarkPiece(PieceKind.Paragraph));
            var own = argsOf?[k];
            if (texts.Pieces(quest, key, language) is not { } rich) pieces.Add(new MarkPiece(PieceKind.Text, texts.Say(quest, key, language, own ?? args)));
            else if (own is null) pieces.AddRange(rich);
            else
            {
                // the lines of a script each have their own {0}: it becomes a piece of plain text here
                var words = own.Select(a => QuestTexts.Arg(a, language)).ToArray();
                pieces.AddRange(rich.Select(p => p.Kind == PieceKind.Arg ? new MarkPiece(PieceKind.Text, QuestMarks.RenderPlain([p], names, words)) : p));
            }
        }

        return QuestMarks.RenderBody(pieces, names, cleaned);
    }

    /// <summary>
    /// The prizes of the page: the same <see cref="QuestReward"/> that <see cref="Quest.CompleteAsync"/> pays, item for item, so what the window shows is what is given.
    /// An item shown is one this player may take (the reward was already made for his class and path)
    /// </summary>
    public static (uint Experience, uint Yang, QuestPageItem[] Items) PrizesOf(QuestReward? reward, Func<QuestRewardItem, bool>? fits = null)
    {
        if (reward is null) return (0, 0, []);
        // at most 6 (the page's limit, which the reader keeps a file's reward within); the masks are 0: "all", as the record says, the client uses Fits
        var items = (reward.Items ?? []).Take(QuestPage.MaxItems).Select(i => new QuestPageItem(i.Vnum, i.Count, fits?.Invoke(i) ?? true, 0, 0)).ToArray();
        return (reward.Experience, reward.Gold, items);
    }

    public static QuestPage Build(ushort index, QuestPageState state, int page, int pages, string id, int level, string title, string speaker,
        byte[] body, IEnumerable<QuestPageStep> steps, QuestReward? reward, bool choose, Func<QuestRewardItem, bool>? fits = null)
    {
        var (experience, yang, items) = PrizesOf(reward, fits);
        return new QuestPage
        {
            Index = index,
            State = (byte)state,
            Page = (byte)Math.Clamp(page, 1, 255),
            Pages = (byte)Math.Clamp(pages, 1, 255),
            QuestId = id,
            Level = (ushort)Math.Clamp(level, 0, ushort.MaxValue),
            Title = title,
            Speaker = speaker,
            Body = body,
            Steps = steps.Take(QuestPage.MaxSteps).ToArray(),
            Experience = experience,
            Yang = yang,
            Choose = choose && items.Length > 1,
            Items = items,
        };
    }
}

/// <summary>Where the quest stands for the page</summary>
public enum QuestPageState : byte
{
    Offered = 0,
    Running = 1,
    Ready = 2,
}
