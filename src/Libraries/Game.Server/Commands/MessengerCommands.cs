using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.Friends;

namespace Pallasite.Game.Commands;

/// <summary>The answer to a friend request, as the client's question sends it: <c>/messenger_auth y|n name</c></summary>
[Command("messenger_auth", "Answers a friend request: /messenger_auth y|n name")]
[CommandNoPermission]
internal sealed class MessengerAuthCommand(FriendsManager friends) : ICommandHandler<MessengerAuthOptions>
{
    public Task ExecuteAsync(CommandContext<MessengerAuthOptions> context)
    {
        var answer = context.Arguments.Answer;
        if (!answer.Equals("y", StringComparison.OrdinalIgnoreCase) && !answer.Equals("n", StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        return friends.AnswerAsync(context.Player, answer.Equals("y", StringComparison.OrdinalIgnoreCase),
            context.Arguments.Name);
    }
}

public class MessengerAuthOptions
{
    [Value(0, Required = true)] public string Answer { get; set; } = "";
    [Value(1, Required = true)] public string Name { get; set; } = "";
}

/// <summary>What the player refuses (the options window): <c>/setblockmode mask</c>, saved with the character</summary>
[Command("setblockmode", "Sets what you refuse: /setblockmode mask")]
[CommandNoPermission]
internal sealed class SetBlockModeCommand : ICommandHandler<SetBlockModeOptions>
{
    public Task ExecuteAsync(CommandContext<SetBlockModeOptions> context)
    {
        var mode = (byte)(context.Arguments.Mask & (int)BlockMode.All);
        context.Player.Player.BlockMode = mode;
        context.Player.SendChatCommand("setblockmode " + mode); // the window shows what the server kept
        return Task.CompletedTask;
    }
}

public class SetBlockModeOptions
{
    [Value(0, Required = true)] public int Mask { get; set; }
}
