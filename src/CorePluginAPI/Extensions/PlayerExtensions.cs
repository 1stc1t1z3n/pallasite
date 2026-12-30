using System.Diagnostics;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;

// ReSharper disable once CheckNamespace
namespace Pallasite.Game;

public static class PlayerExtensions
{
    /// <summary>
    /// Sends one notice (the frame 0xEF of our client) to a player whose client asked for them: false, and nothing sent, for any other.
    /// The feature fills the payload of its kind (<see cref="Notice"/>); an old client never sees one
    /// </summary>
    public static bool SendNotice(this IPlayerEntity player, Notice notice)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(notice);
        if (!player.NoticesAsked) return false;
        player.Connection.Send(notice);
        return true;
    }

    private const uint SASH_PART_BASE = 85000; // the client adds it back

    /// <summary>The sash's look (F2-04): vnum − 85000, + 1000 from 19 % (the bigger effect); 0 without a sash</summary>
    public static ushort SashPart(ItemInstance? sash) => sash is { ItemId: > SASH_PART_BASE and < SASH_PART_BASE + 1000 }
        ? (ushort)(sash.ItemId - SASH_PART_BASE + (Math.Min(sash.Sockets[0], 20) >= 19 ? 1000 : 0))
        : (ushort)0;

    public static EPlayerClass GetClass(this EPlayerClassGendered playerClass)
    {
        return playerClass switch
        {
            EPlayerClassGendered.WARRIOR_MALE => EPlayerClass.WARRIOR,
            EPlayerClassGendered.NINJA_FEMALE => EPlayerClass.NINJA,
            EPlayerClassGendered.SURA_MALE => EPlayerClass.SURA,
            EPlayerClassGendered.SHAMAN_FEMALE => EPlayerClass.SHAMAN,
            EPlayerClassGendered.WARRIOR_FEMALE => EPlayerClass.WARRIOR,
            EPlayerClassGendered.NINJA_MALE => EPlayerClass.NINJA,
            EPlayerClassGendered.SURA_FEMALE => EPlayerClass.SURA,
            EPlayerClassGendered.SHAMAN_MALE => EPlayerClass.SHAMAN,
            EPlayerClassGendered.LYCAN_MALE => EPlayerClass.LYCAN,
            _ => throw new ArgumentOutOfRangeException(nameof(playerClass), playerClass, null)
        };
    }

    public static EPlayerGender GetGender(this EPlayerClassGendered playerClass)
    {
        return playerClass switch
        {
            EPlayerClassGendered.WARRIOR_MALE => EPlayerGender.MALE,
            EPlayerClassGendered.NINJA_FEMALE => EPlayerGender.FEMALE,
            EPlayerClassGendered.SURA_MALE => EPlayerGender.MALE,
            EPlayerClassGendered.SHAMAN_FEMALE => EPlayerGender.FEMALE,
            EPlayerClassGendered.WARRIOR_FEMALE => EPlayerGender.FEMALE,
            EPlayerClassGendered.NINJA_MALE => EPlayerGender.MALE,
            EPlayerClassGendered.SURA_FEMALE => EPlayerGender.FEMALE,
            EPlayerClassGendered.SHAMAN_MALE => EPlayerGender.MALE,
            EPlayerClassGendered.LYCAN_MALE => EPlayerGender.MALE,
            _ => throw new ArgumentOutOfRangeException(nameof(playerClass), playerClass, null)
        };
    }

    extension(IPlayerEntity player)
    {
        public void SendBasicData()
        {
            var details = new CharacterDetails
            {
                Vid = player.Vid,
                Name = player.Name,
                Class = player.Player.PlayerClass,
                PositionX = player.PositionX,
                PositionY = player.PositionY,
                Empire = player.Empire,
                SkillGroup = player.Player.SkillGroup
            };
            player.Connection.Send(details);
        }

        public void SendPoints()
        {
            var points = new CharacterPoints();
            for (var i = 0; i < points.Points.Length; i++)
            {
                points.Points[i] = player.GetPoint((EPoint)i);
            }

            player.Connection.Send(points);
        }

        /// <summary>
        /// One point that changed by <paramref name="amount"/>, its new value from <c>GetPoint</c>: a 17-byte packet
        /// in place of all the points (1 KB) when only this one moved
        /// </summary>
        public void SendPointChange(EPoint point, long amount)
        {
            player.Connection.Send(new CharacterPointChange
            {
                Vid = player.Vid, Type = (byte)point, Amount = (int)amount, Value = (int)player.GetPoint(point)
            });
        }

        public void SendInventory()
        {
            foreach (var item in player.Inventory.Items)
            {
                player.SendItem(item);
            }

            player.Inventory.EquipmentWindow.Send(player);
        }

        public void SendItem(ItemInstance item)
        {
            ArgumentNullException.ThrowIfNull(item);
            Debug.Assert(item.PlayerId == player.Player.Id);

            var (window, position) = player.ToClientItemPosition(item.Window, item.Position);
            var p = new SetItem
            {
                Window = window, Position = position, ItemId = item.ItemId, Count = item.Count,
                AntiFlags = item.AntiFlagsOnTheWire(player.ItemManager.GetItem(item.ItemId)),
            };
            item.Sockets.AsSpan(0, ItemInstance.SOCKET_COUNT).CopyTo(p.Sockets);
            for (var i = 0; i < ItemInstance.ATTRIBUTE_COUNT; i++)
            {
                p.Bonuses[i].BonusId = item.Attributes[i].Type;
                p.Bonuses[i].Value = item.Attributes[i].Value;
            }

            player.Connection.Send(p);
        }

        public void SendRemoveItem(WindowType window, ushort position)
        {
            var (internalWindow, internalPosition) = player.ToInternalItemPosition(window, position);
            var (clientWindow, clientPosition) = player.ToClientItemPosition(internalWindow, internalPosition);
            player.Connection.Send(new SetItem
            {
                Window = clientWindow, Position = clientPosition, ItemId = 0, Count = 0
            });
        }

        public void SendCharacter(IConnection connection)
        {
            ArgumentNullException.ThrowIfNull(connection);
            connection.Send(new SpawnCharacter
            {
                Vid = player.Vid,
                Level = 0, // players: level is sent in CharacterInfo, not here
                AiFlag = 0,
                CharacterType = EEntityType.PLAYER, // type 6 with a race of 8 or more is a form for the client, and his own name stays over the head
                Angle = player.Rotation, // the way he looks: a copy's entry and floors turn him toward what the floor puts (Place.Look)
                PositionX = player.PositionX,
                PositionY = player.PositionY,
                Class = player.PolymorphVnum != 0 ? (ushort)player.PolymorphVnum : (ushort)player.Player.PlayerClass, // in a form the race is the monster's
                MoveSpeed = player.MovementSpeed,
                AttackSpeed = player.AttackSpeed,
                // who comes into view while he lies dead sees him lie (a corpse is shown on a view update, a warp, a login beside it)
                State = player.SpawnState() | (player.Dead ? ESpawnStateFlags.DEAD : 0),
                Affects = player.AffectFlags // who comes later sees the effects already on
            });
        }

        /// <summary>
        /// The look the others see (the five parts of the appearance), as the original does: the body and weapon costumes over the armour
        /// and the weapon, the hair costume's shape (VALUE3 of its proto, kept in <see cref="PlayerData.HairPart"/>),
        /// the sash as vnum − 85000, + 1000 from 19 % absorption (the bigger effect; socket 0, capped at 20 %)
        /// </summary>
        public ushort[] Parts()
        {
            var equipment = player.Inventory.EquipmentWindow;
            return
            [
                (ushort)((equipment.Costume ?? equipment.Body)?.ItemId ?? player.Player.Shape), // without one, the shape chosen at the create
                (ushort)((equipment.CostumeWeapon ?? equipment.Weapon)?.ItemId ?? 0), 0,
                (ushort)player.Player.HairPart,
                SashPart(equipment.Sash)
            ];
        }

        /// <summary>The alignment the original's packets carry: a tenth of the alignment (±20000 fits a short)</summary>
        public short ShownAlignment() => player.RankHidden ? (short)0 : (short)(player.Player.Alignment / 10);

        public void SendCharacterAdditional(IConnection connection)
        {
            ArgumentNullException.ThrowIfNull(connection);
            connection.Send(new CharacterInfo
            {
                Vid = player.Vid,
                Name = player.Player.Name,
                Empire = player.Player.Empire,
                Level = player.Player.Level,
                GuildId = player.Player.GuildId ?? 0,
                RankPoints = player.ShownAlignment(),
                PvpMode = player.PvpMode,
                Parts = player.Parts(),
                MountVnum = player.MountVnum
            });
        }

        /// <summary>The bits of the state byte that both the spawn and the update carry</summary>
        private ESpawnStateFlags SpawnState() =>
            (player.Marked ? ESpawnStateFlags.HOSTILE_PV_P : 0) | (player.Party is not null ? ESpawnStateFlags.IN_GROUP : 0);

        public void SendCharacterUpdate()
        {
            var packet = new CharacterUpdate
            {
                Vid = player.Vid,
                Parts = player.Parts(),
                MoveSpeed = player.MovementSpeed,
                AttackSpeed = player.AttackSpeed,
                Affects = player.AffectFlags,
                GuildId = player.Player.GuildId ?? 0,
                RankPoints = player.ShownAlignment(),
                State = player.SpawnState(),
                PvpMode = player.PvpMode,
                Level = player.Player.Level,
                MountVnum = player.MountVnum
            };

            player.Connection.Send(packet);

            foreach (var entity in player.NearbyEntities)
            {
                if (entity is IPlayerEntity p && !player.IsHiddenFrom(p))
                {
                    p.Connection.Send(packet);
                }
            }
        }

        public void SendChatMessage(string message)
        {
            var chat = new ChatOutcoming
            {
                MessageType = ChatMessageType.NORMAL, Vid = player.Vid, Empire = player.Empire, Message = message
            };
            player.Connection.Send(chat);
        }

        public void SendChatCommand(string message)
        {
            var chat = new ChatOutcoming
            {
                MessageType = ChatMessageType.COMMAND, Vid = 0, Empire = player.Empire, Message = message
            };
            player.Connection.Send(chat);
        }

        /// <summary>A line on the notice strip of the client (the announcement of an event), where <see cref="SendChatInfo"/> is a line of the chat</summary>
        public void SendChatNotice(string message)
        {
            var chat = new ChatOutcoming
            {
                MessageType = ChatMessageType.NOTICE, Vid = 0, Empire = player.Empire, Message = message
            };
            player.Connection.Send(chat);
        }

        public void SendChatInfo(string message)
        {
            var chat = new ChatOutcoming
            {
                MessageType = ChatMessageType.INFO, Vid = 0, Empire = player.Empire, Message = message
            };
            player.Connection.Send(chat);
        }

        /// <summary>The language the player reads the server's texts in (its account's)</summary>
        public Language Language => Languages.Of(player.Connection);

        /// <summary>A <see cref="Text"/> in the player's language, as a chat info line</summary>
        public void SendText(Text text)
        {
            ArgumentNullException.ThrowIfNull(text);
            if (ReferenceEquals(text, Text.None)) return;
            player.SendChatInfo(text.Format(player.Language));
        }

        /// <summary>The arguments of the text as an array (a <c>params object[]</c> passed on): never taken for one argument</summary>
        public void SendText(Text text, object?[] args)
        {
            ArgumentNullException.ThrowIfNull(text);
            player.SendChatInfo(text.Format(player.Language, args));
        }

        public void SendText<T0>(Text text, T0 arg0)
        {
            ArgumentNullException.ThrowIfNull(text);
            player.SendChatInfo(text.Format(player.Language, arg0));
        }

        public void SendText<T0, T1>(Text text, T0 arg0, T1 arg1)
        {
            ArgumentNullException.ThrowIfNull(text);
            player.SendChatInfo(text.Format(player.Language, arg0, arg1));
        }

        public void SendText<T0, T1, T2>(Text text, T0 arg0, T1 arg1, T2 arg2)
        {
            ArgumentNullException.ThrowIfNull(text);
            player.SendChatInfo(text.Format(player.Language, arg0, arg1, arg2));
        }

        /// <summary>A text already formatted in every language (<see cref="Text.Line()"/>): for many players</summary>
        public void SendText(in TextLine line) => player.SendChatInfo(line.For(player.Language));

        public void SendTarget()
        {
            // An empty SetTarget (vid 0) clears the target bar on the client, so always send it
            var packet = new SetTarget();
            if (player.Target is not null)
            {
                packet.TargetVid = player.Target.Vid;
                packet.Percentage = player.Target.HealthPercentage;
                packet.MinHp = (int)player.Target.Health;
                packet.MaxHp = (int)player.Target.GetPoint(EPoint.MAX_HP);
            }

            player.Connection.Send(packet);
        }
    }
}