using CommandLine;
using EnumsNET;
using Pallasite.Game.Persistence;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;

namespace Pallasite.Game.Commands;

[Command("set", "Set a point of a target player")]
public class SetCommand : ICommandHandler<SetCommandOptions>
{
    public Task ExecuteAsync(CommandContext<SetCommandOptions> context)
    {
        var target = context.Player.Map?.World.GetPlayer(context.Arguments.Target);
        if (target is null)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
            return Task.CompletedTask;
        }

        if (!Enums.TryParse<SetCommandType>(context.Arguments.Type, true, out var type))
        {
            context.Player.SendText(Texts.Gm.SetTypeInvalid, string.Join(", ", Enums.GetValues<SetCommandType>()));
            return Task.CompletedTask;
        }

        var value = context.Arguments.Value;
        if (type is not (SetCommandType.ALIGN or SetCommandType.ALIGNMENT) && value is < 0 or > uint.MaxValue)
        {
            context.Player.SendText(Texts.Gm.ValueInvalid);
            return Task.CompletedTask;
        }

        var (yang, experience, alignment) = (target.GetPoint(EPoint.GOLD), target.GetPoint(EPoint.EXPERIENCE), target.Alignment);
        switch (type)
        {
            case SetCommandType.GOLD:
                if (YangLimit.Refuses(target.GetPoint(EPoint.GOLD), value))
                {
                    context.Player.SendText(Texts.Gm.YangTooMuch);
                    return Task.CompletedTask;
                }

                target.SetPoint(EPoint.GOLD, (uint)value);
                break;
            case SetCommandType.EXP:
                target.SetPoint(EPoint.EXPERIENCE, (uint)value);
                break;
            case SetCommandType.ALIGN:
            case SetCommandType.ALIGNMENT:
                // like the original's /set <name> align <value>: the internal value, within the limits
                target.AddAlignment((int)(AlignmentRules.Clamp(value) - (long)target.Alignment));
                break;
        }

        target.SendPoints();
        GmCommandChange.Note(type switch
        {
            SetCommandType.GOLD => $"{target.Name}: yang {yang} -> {target.GetPoint(EPoint.GOLD)}",
            SetCommandType.EXP => $"{target.Name}: exp {experience} -> {target.GetPoint(EPoint.EXPERIENCE)}",
            SetCommandType.ALIGN or SetCommandType.ALIGNMENT => $"{target.Name}: alignment {alignment} -> {target.Alignment}",
            _ => $"{target.Name}: nothing changed",
        });

        return Task.CompletedTask;
    }
}

public class SetCommandOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
    [Value(1, Required = true)] public string Type { get; set; } = "";
    [Value(2, Required = true)] public long Value { get; set; }
}

public enum SetCommandType
{
    UNKNOWN = 0,
    GOLD = 1,
    EXP = 2,
    ALIGN = 3,
    ALIGNMENT = 4 // the original takes both names
}