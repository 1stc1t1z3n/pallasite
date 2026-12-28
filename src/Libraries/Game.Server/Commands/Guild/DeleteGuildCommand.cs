using System.ComponentModel.DataAnnotations;
using Pallasite.Game.Persistence;
using CommandLine;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game;
using Pallasite.API.Game.Guild;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Commands.Guild;

[Command("deleteguild", "Delete guild")]
public class GuildDeleteCommand : ICommandHandler<GuildDeleteCommandOptions>
{
    private readonly IGuildManager _guildManager;
    private readonly IServiceProvider _services;

    public GuildDeleteCommand(IGuildManager guildManager, IServiceProvider services)
    {
        _guildManager = guildManager;
        _services = services;
    }

    public async Task ExecuteAsync(CommandContext<GuildDeleteCommandOptions> context)
    {
        var guild = await _guildManager.GetGuildByNameAsync(context.Arguments.GuildName);
        if (guild is null)
        {
            context.Player.SendText(Texts.Guild.NotFound);
            return;
        }

        var onlineMembers = context.Player.Map?.World
            .GetGuildMembers(guild.Id)
            .ToList();

        var yang = guild.Gold;
        await _guildManager.RemoveGuildAsync(guild.Id);
        GmCommandChange.Note($"guild {guild.Name} (#{guild.Id}) removed, {yang} yang in its vault");
        await _services.GetRequiredService<GuildSync>().AnnounceRemovedAsync(guild.Id);
        _services.GetService<GuildWars.GuildWarManager>()?.GuildGone(guild.Id, guild.Name); // its wars go with it

        if (onlineMembers is not null)
            foreach (var member in onlineMembers)
                await member.RefreshGuildAsync();

        await context.Player.RefreshGuildAsync();
    }
}

public class GuildDeleteCommandOptions
{
    [Value(0)] [Required] public string GuildName { get; set; } = "";
}
