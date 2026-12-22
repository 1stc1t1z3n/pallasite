using CommandLine;
using Pallasite.Single;

await Parser.Default.ParseArguments<SingleRunArgs>(args)
    .WithParsedAsync(async options =>
    {
        var host = SingleHost.CreateBuilder(args).Build();
        await SingleHost.MigrateAsync(host.Services);
        Environment.ExitCode = await Pallasite.Game.FatalLoadException.RunAsync(host);
    });

internal sealed class SingleRunArgs;
