using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("dance1", "Emote: Dance")]
public sealed class Dance1Command() : EmoteCommand("dance1");

[Command("dance2", "Emote: Dance")]
public sealed class Dance2Command() : EmoteCommand("dance2");

[Command("dance3", "Emote: Dance")]
public sealed class Dance3Command() : EmoteCommand("dance3");

[Command("dance4", "Emote: Dance")]
public sealed class Dance4Command() : EmoteCommand("dance4");

[Command("dance5", "Emote: Dance")]
public sealed class Dance5Command() : EmoteCommand("dance5");

[Command("dance6", "Emote: Dance")]
public sealed class Dance6Command() : EmoteCommand("dance6");

[Command("clap", "Emote: Clap")]
public sealed class ClapCommand() : EmoteCommand("clap");

[Command("cheer1", "Emote: Cheer1")]
public sealed class Cheer1Command() : EmoteCommand("cheer1");

[Command("cheer2", "Emote: Cheer2")]
public sealed class Cheer2Command() : EmoteCommand("cheer2");

[Command("congratulation", "Emote: Congratulation")]
public sealed class CongratulationCommand() : EmoteCommand("congratulation");

[Command("forgive", "Emote: Forgive")]
public sealed class ForgiveCommand() : EmoteCommand("forgive");

[Command("angry", "Emote: Angry")]
public sealed class AngryCommand() : EmoteCommand("angry");

[Command("attractive", "Emote: Attractive")]
public sealed class AttractiveCommand() : EmoteCommand("attractive");

[Command("sad", "Emote: Sad")]
public sealed class SadCommand() : EmoteCommand("sad");

[Command("shy", "Emote: Shy")]
public sealed class ShyCommand() : EmoteCommand("shy");

[Command("cheerup", "Emote: Cheerup")]
public sealed class CheerupCommand() : EmoteCommand("cheerup");

[Command("banter", "Emote: Banter")]
public sealed class BanterCommand() : EmoteCommand("banter");

[Command("joy", "Emote: Joy")]
public sealed class JoyCommand() : EmoteCommand("joy");

[Command("kiss", "Emote: Kiss")]
public sealed class KissCommand() : EmoteCommand("kiss", true, true);

[Command("french_kiss", "Emote: French Kiss")]
public sealed class FrenchKissCommand() : EmoteCommand("french_kiss", true, true);

[Command("slap", "Emote: Slap")]
public sealed class SlapCommand() : EmoteCommand("slap", true);

[CommandNoPermission] // every emote is for players: the subclasses inherit it
public abstract class EmoteCommand(string command, bool forTwo = false, bool otherSex = false) : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        (context.Player as PlayerEntity)?.Emote(command, forTwo, otherSex);
        return Task.CompletedTask;
    }
}

[Command("emotion_allow", "Take the emotions of a player near without being asked")]
[CommandNoPermission]
public sealed class EmotionAllowCommand : ICommandHandler<EmotionAllowOptions>
{
    public Task ExecuteAsync(CommandContext<EmotionAllowOptions> context)
    {
        (context.Player as PlayerEntity)?.AllowEmotesOf(context.Arguments.Vid);
        return Task.CompletedTask;
    }
}

public class EmotionAllowOptions
{
    [Value(0, Required = true)] public uint Vid { get; set; }
}

[Command("emotion_block", "Take no emotions for two (on), or take them again (off); without a word it switches")]
[CommandNoPermission]
public sealed class EmotionBlockCommand : ICommandHandler<EmotionBlockOptions>
{
    public Task ExecuteAsync(CommandContext<EmotionBlockOptions> context)
    {
        if (context.Player is not PlayerEntity player) return Task.CompletedTask;
        player.RefusesEmotes = context.Arguments.State?.ToLowerInvariant() switch
        {
            "on" => true,
            "off" => false,
            _ => !player.RefusesEmotes,
        };
        player.SendText(player.RefusesEmotes ? Texts.Emotes.BlockOn : Texts.Emotes.BlockOff);
        return Task.CompletedTask;
    }
}

public class EmotionBlockOptions
{
    [Value(0, Required = false)] public string? State { get; set; }
}
