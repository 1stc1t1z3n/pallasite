using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite;
using Pallasite.API;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Extensions;
using Pallasite.Features.Arena;
using Pallasite.Features.DailyEvent;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Features;
using Pallasite.Game.Persistence;

if (args.Any(Pallasite.Game.Quest.Files.QuestCheck.Commands.Contains)) Console.OutputEncoding = new UTF8Encoding(false); // names and texts have accents, also on a console that is not UTF-8
if (await Pallasite.Game.Quest.Files.QuestCheck.RunAsync(args, Console.Out) is { } checkedQuests) return checkedQuests; // --check-quests
if (Pallasite.Game.Dungeons.ContentCommands.TryRun(args) is { } checkCode) return checkCode; // --check-dungeons
if (HostArguments.Check(args, Console.Error, [.. Pallasite.Game.Quest.Files.QuestCheck.Commands, "--check-dungeons"]) is { } refused) return refused;

HostApplicationBuilder hostBuilder = null!;
if (await ServerStartException.RunAsync(() => { hostBuilder = PallasiteHost.CreateBuilder(args); return Task.CompletedTask; }) is var faulty and not 0) return faulty;
hostBuilder.AddServiceDefaults();
hostBuilder.Configuration.AddPallasiteDefaults();
hostBuilder.Services.AddGameServices();
hostBuilder.Services.AddAuthDatabase(); // only to see whether the seeded account still has its seeded password
hostBuilder.Services.AddFeature<ArenaFeature>(); // the queue of the arena: off until Features:arena:Enabled
hostBuilder.Services.AddFeature<DailyEventFeature>(); // the features this server has; Features:{id}:Enabled turns each on
hostBuilder.Services.AddHostedService<GameServer>();
hostBuilder.Services.AddSingleton<IGameServer>(provider =>
    provider.GetServices<IHostedService>().OfType<GameServer>().Single());
hostBuilder.Services.AddSingleton<IServerBase>(provider =>
    provider.GetServices<IHostedService>().OfType<GameServer>().Single());

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // register korean locale
hostBuilder.Services.Configure<ServiceProviderOptions>(opts =>
{
    opts.ValidateOnBuild = true;
    opts.ValidateScopes = true;
});
var host = hostBuilder.Build();
return await ServerStartException.RunAsync(async () =>
{
    ServerStartException.EnsurePortsFree(host.Services, HostingOptions.MODE_GAME); // before anything is written to the database
    await using (var scope = host.Services.CreateAsyncScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var logger = host.Services.GetRequiredService<ILogger<Program>>();
        logger.LogInformation("Migrating database if necessary...");
        await db.LogNamesTheMigrationRenamesAsync(logger);
        await db.Database.MigrateAsync();
        await db.LogAsync(logger);
        var accounts = scope.ServiceProvider.GetRequiredService<AuthDbContext>(); // the same database
        await db.RevokeSeedOperatorOutsideDevelopmentAsync(await accounts.HasNobodysPasswordAsync());
    }

    await host.RunAsync();
});
