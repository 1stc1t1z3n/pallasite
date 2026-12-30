using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite;
using Pallasite.API;
using Pallasite.Auth;
using Pallasite.Auth.Extensions;
using Pallasite.Auth.Persistence;
using Pallasite.Game.Persistence.Extensions;
using Pallasite.Extensions;

if (HostArguments.Check(args, Console.Error) is { } refused) return refused;

var hostBuilder = WebApplication.CreateBuilder(args);

if (await ServerStartException.RunAsync(() =>
    {
        hostBuilder.AddLocalSettings();
        hostBuilder.AddServiceDefaults();
        hostBuilder.Services.AddCoreServices(hostBuilder.Configuration); // reads LogFiles
        return Task.CompletedTask;
    }) is var faulty and not 0) return faulty;
hostBuilder.Services.Configure<ConsoleLifetimeOptions>(opts => opts.SuppressStatusMessages = true);
hostBuilder.Services.AddAuthServices();
hostBuilder.Services.AddGameErasure(); // the erasure of an account reaches the game's tables too (same database): the context and the eraser only
hostBuilder.Services.AddHostedService<AuthServer>();
hostBuilder.Services.AddSingleton<IServerBase>(provider =>
    provider.GetServices<IHostedService>().OfType<AuthServer>().Single());

var host = hostBuilder.Build();

host.MapAccountService();

return await ServerStartException.RunAsync(async () =>
{
    ServerStartException.EnsurePortsFree(host.Services, HostingOptions.MODE_AUTH); // before anything is written to the database
    await using (var scope = host.Services.CreateAsyncScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var logger = host.Services.GetRequiredService<ILogger<Program>>();
        logger.LogInformation("Migrating database if necessary...");
        await AccountNames.EnsureNoDuplicatesAsync(db); // names that differ only in case: stop with their ids before anything changes
        await db.Database.MigrateAsync();
        await db.LockSeedAccountOutsideDevelopmentAsync(host.Environment);
    }

    host.MapDefaultEndpoints();

    await host.RunAsync();
});
