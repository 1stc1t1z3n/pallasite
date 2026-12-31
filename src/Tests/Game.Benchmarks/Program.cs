using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;

if (args is ["gcprobe", ..]) return await Game.Benchmarks.GcProbe.RunAsync(args[1..]); // the collector's settings, a minute at 100 Hz: docs/guide/guides/benchmarks.md
if (args is ["probe", .. var rest]) return await Game.Benchmarks.Probe.RunAsync(rest); // to compare two builds: docs/guide/guides/benchmarks.md
if (args is ["dungeonprobe", ..]) return Game.Benchmarks.DungeonProbe.Run(args[1..]); // 20 dungeon runs at once, and their memory back

if (args is ["ceiling", .. var ceiling]) return Game.Benchmarks.CeilingProbe.Run(ceiling); // the classic respawn at its ceiling: docs/guide/guides/benchmarks.md

// BenchmarkDotNet 0.15 does not recognise .NET 11 (its out-of-process toolchain throws on the SDK check), so every
// job runs in process. ponytail: drop the mutator once a BenchmarkDotNet release knows net11.
var config = DefaultConfig.Instance
    .AddJob(Job.Default.WithToolchain(InProcessEmitToolchain.Instance).AsMutator());
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
return 0;
