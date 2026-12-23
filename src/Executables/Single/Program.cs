using CommandLine;
using Pallasite.Single;

if (Pallasite.Game.Dungeons.ContentCommands.TryRun(args) is { } checkCode)
{
    Environment.ExitCode = checkCode; // --check-dungeons: the faults as JSON, no server
    return;
}

await Parser.Default.ParseArguments<SingleRunArgs>(args)
    .WithParsedAsync(async options =>
    {
        var host = SingleHost.CreateBuilder(args).Build();
        await SingleHost.MigrateAsync(host.Services);
        Environment.ExitCode = await Pallasite.Game.FatalLoadException.RunAsync(host);
    });

internal sealed class SingleRunArgs;
