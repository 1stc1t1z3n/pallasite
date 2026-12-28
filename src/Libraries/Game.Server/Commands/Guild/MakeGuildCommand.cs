using CommandLine;
using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.API.Game.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Commands.Guild;

[Command("makeguild", "Create guild")]
public class GuildCreateCommand : ICommandHandler<GuildCreateCommandOptions>
{
    private readonly IGuildManager _guildManager;

    public GuildCreateCommand(IGuildManager guildManager)
    {
        _guildManager = guildManager;
    }

    public async Task ExecuteAsync(CommandContext<GuildCreateCommandOptions> context)
    {
        if (!Names.IsValid(context.Arguments.Name, 2, 12))
        {
            context.Player.SendText(Texts.Guild.InvalidName);
            return;
        }

        var penalty = await _guildManager.GetJoinPenaltyAsync(context.Player.Player.Id);
        if (penalty.DisbandDays > 0)
        {
            context.Player.SendText(Texts.Guild.CreateAfterDisband, penalty.DisbandDays);
            return;
        }

        if (penalty.WithdrawDays > 0)
        {
            context.Player.SendText(Texts.Guild.CreateAfterLeave, penalty.WithdrawDays);
            return;
        }

        if (await _guildManager.GetGuildByNameAsync(context.Arguments.Name) is not null)
        {
            context.Player.SendText(Texts.Guild.NameInUse);
            return;
        }

        if (context.Player.Player.GuildId is not null)
        {
            context.Player.SendText(Texts.Guild.AlreadyInAGuild);
            return;
        }

        var player = context.Player.Player;
        GuildData guild;
        try
        {
            guild = await _guildManager.CreateGuildAsync(context.Arguments.Name, player.Id, context.Player.Language);
        }
        catch (NameInUseException)
        {
            // the same answer as the name check: another create took it in between (the database decided)
            context.Player.SendText(Texts.Guild.NameInUse);
            return;
        }

        GmCommandChange.Note($"guild {guild.Name} (#{guild.Id}) made, its master is {context.Player.Name}");

        foreach (var nearbyPlayer in context.Player.NearbyPlayers)
        {
            nearbyPlayer.Connection.Send(new GuildName { Id = guild.Id, Name = guild.Name });
        }

        await context.Player.RefreshGuildAsync();
    }
}

public class GuildCreateCommandOptions
{
    [Value(0)] public string? Name { get; set; }
}