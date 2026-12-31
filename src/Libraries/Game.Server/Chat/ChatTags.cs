using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Game.World.Entities;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game;

/// <summary>
/// The original's text tags in the chat and the whispers for everyone (GMs too):
/// colour (|c) without an item link (|H) is refused, and each link uses up a prism (71113), the message refused
/// without enough of them. Only an item's link of the right shape is taken (the one of the kingdoms' languages, then its
/// name between |h and |h); a message with any other is refused. What the link names is not checked. Not here: the original refuses a link
/// while trading and keeps the prisms on sale in the player's shop, neither of which this server has yet.
/// </summary>
internal static class ChatTags
{
    public const uint Prism = 71113;

    /// <summary>The links (-1: one of them is not of the right shape) and whether there is colour; "||" is an escaped bar</summary>
    public static (int Links, bool Colored) Scan(ReadOnlySpan<char> text)
    {
        var links = 0;
        var colored = false;
        var i = text.IndexOf('|');
        if (i < 0) return (0, false); // no tags: nothing more to read

        while (i < text.Length)
        {
            if (text[i] != '|' || i + 1 >= text.Length)
            {
                i++;
                continue;
            }

            switch (text[i + 1])
            {
                case 'H':
                    // the data, then the name, which holds no code, then |h
                    var data = KingdomLanguage.LinkLength(text[i..]);
                    if (data == 0) return (-1, colored);
                    var name = text[(i + data)..].IndexOf('|');
                    var end = i + data + name;
                    if (name < 0 || end + 1 >= text.Length || text[end + 1] != 'h') return (-1, colored);
                    links++;
                    i = end;
                    break;
                case 'c':
                    colored = true;
                    break;
                case '|' or 'h':
                    break;
                default:
                    i++; // a bar alone
                    continue;
            }

            i += 2;
        }

        return (links, colored);
    }

    /// <summary>
    /// True when the text may be sent: no link of a wrong shape, no colour without a link, and its links paid in prisms, used up (and written)
    /// before it is sent; prisms that expired or are in the sash window do not count. False, with nothing used up,
    /// when it is refused; the caller tells the player.
    /// </summary>
    public static async Task<bool> PayAsync(PlayerEntity player, string text)
    {
        var (links, colored) = Scan(text);
        if (links <= 0) return links == 0 && !colored;

        var prisms = player.Inventory.Items.OfNumber(Prism).Where(x => !player.IsHeld(x)).ToList();
        if (prisms.Sum(x => x.Count) < links) return false;

        // from the stacks in order, as the original takes items of a vnum; all of them in one write unit
        var uses = new List<(ItemInstance, byte)>();
        var left = links;
        foreach (var stack in prisms)
        {
            var take = (byte)Math.Min(left, stack.Count);
            uses.Add((stack, take));
            left -= take;
            if (left == 0) break;
        }

        await player.UseAsync(uses);
        return true;
    }

    /// <summary>The original's "%s needed.", in Portuguese</summary>
    /// <summary>"A prism is needed", by the item's name (the text's name of it when the item is missing)</summary>
    public static string Needed(IItemManager items, Language language)
    {
        var proto = items.GetItem(Prism);
        var name = proto is null ? Texts.Chat.PrismName.Format(language)
            : proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name;
        return Texts.Chat.Needed.Format(language, name);
    }
}
