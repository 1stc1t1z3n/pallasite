using CommandLine;
using Pallasite.Single;

if (Pallasite.Game.Dungeons.ContentCommands.TryRun(args) is { } checkCode) { Environment.ExitCode = checkCode; return; } // --check-dungeons
if (args.Any(a => a is "--check-quests" or "--format-quests" or "--describe-quests" or "--play-quest")) Console.OutputEncoding = new System.Text.UTF8Encoding(false); // names and texts have accents, also on a console that is not UTF-8
if (await Pallasite.Game.Quest.Files.QuestCheck.RunAsync(args, Console.Out) is { } questCode) { Environment.ExitCode = questCode; return; } // --check-quests, --format-quests, --describe-quests
if (args is [CreateAccountCommand.Name, ..]) { Environment.ExitCode = await CreateAccountCommand.RunAsync(args); return; }

await Parser.Default.ParseArguments<SingleRunArgs>(args)
    .WithParsedAsync(async options =>
    {
        var host = SingleHost.CreateBuilder(args).Build();
        await SingleHost.MigrateAsync(host.Services);
        Environment.ExitCode = await Pallasite.Game.FatalLoadException.RunAsync(host);
    });

internal sealed class SingleRunArgs;
