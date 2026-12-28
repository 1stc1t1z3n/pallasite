using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

// the client's "ask to join the party" button and the leader's two answers, by the vid each one was shown

[Command("party_request", "Asks to join a player's party: /party_request vid")]
[CommandNoPermission]
internal sealed class PartyRequestCommand(PartyRequests requests) : ICommandHandler<PartyRequestOptions>
{
    public Task ExecuteAsync(CommandContext<PartyRequestOptions> context)
    {
        if (context.Player is PlayerEntity player) requests.Ask(player, context.Arguments.Vid);
        return Task.CompletedTask;
    }
}

[Command("party_request_accept", "Takes a player who asked into the party: /party_request_accept vid")]
[CommandNoPermission]
internal sealed class PartyRequestAcceptCommand(PartyRequests requests) : ICommandHandler<PartyRequestOptions>
{
    public Task ExecuteAsync(CommandContext<PartyRequestOptions> context)
    {
        if (context.Player is PlayerEntity player) requests.Answer(player, context.Arguments.Vid, yes: true);
        return Task.CompletedTask;
    }
}

[Command("party_request_deny", "Refuses a player who asked to join: /party_request_deny vid")]
[CommandNoPermission]
internal sealed class PartyRequestDenyCommand(PartyRequests requests) : ICommandHandler<PartyRequestOptions>
{
    public Task ExecuteAsync(CommandContext<PartyRequestOptions> context)
    {
        if (context.Player is PlayerEntity player) requests.Answer(player, context.Arguments.Vid, yes: false);
        return Task.CompletedTask;
    }
}

public class PartyRequestOptions
{
    [Value(0, Required = true)] public uint Vid { get; set; }
}
