using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite;
using Pallasite.API;
using Pallasite.Features.Arena;
using Pallasite.Features.DailyEvent;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Features;
using Pallasite.Game.Persistence;

// the check of the quest files runs without a host: no database, no keys, nothing written
if (args.Length > 0 && args[0] == Pallasite.Game.Quest.Files.QuestCheck.Option)
{
    return await Pallasite.Game.Quest.Files.QuestCheck.RunAsync(args[1..], Console.Out);
}

var hostBuilder = PallasiteHost.CreateBuilder(args);
hostBuilder.AddServiceDefaults();
hostBuilder.Configuration.AddPallasiteDefaults();
hostBuilder.Services.AddGameServices();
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
await using (var scope = host.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
    var logger = host.Services.GetRequiredService<ILogger<Program>>();
    logger.LogInformation("Migrating database if necessary...");
    await db.LogNamesTheMigrationRenamesAsync(logger);
    await db.Database.MigrateAsync();
    await db.LogAsync(logger);
    await db.RevokeSeedOperatorOutsideDevelopmentAsync();
}

return await FatalLoadException.RunAsync(host);