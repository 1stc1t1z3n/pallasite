using Pallasite;
using Pallasite.Game.Quest.Files;
using Pallasite.Single;

if (Pallasite.Game.Dungeons.ContentCommands.TryRun(args) is { } checkCode) return checkCode; // --check-dungeons
if (args.Any(QuestCheck.Commands.Contains)) Console.OutputEncoding = new System.Text.UTF8Encoding(false); // names and texts have accents, also on a console that is not UTF-8
if (await QuestCheck.RunAsync(args, Console.Out) is { } questCode) return questCode; // --check-quests, --format-quests, --describe-quests, --play-quest
if (args is [CreateAccountCommand.Name, ..]) return await CreateAccountCommand.RunAsync(args);
if (HostArguments.Check(args, Console.Error, [.. QuestCheck.Commands, "--check-dungeons", CreateAccountCommand.Name]) is { } refused) return refused;

var host = SingleHost.CreateBuilder(args).Build();
await SingleHost.MigrateAsync(host.Services);
return await Pallasite.Game.FatalLoadException.RunAsync(host);
