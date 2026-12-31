using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;

namespace Game.Benchmarks;

/// <summary>
/// The operation repeats itself after this many calls (a crowd that hits every 140 ticks): the probe measures whole periods
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class ProbePeriodAttribute(int calls) : Attribute
{
    public int Calls { get; } = calls;
}

/// <summary>
/// The benchmarks of this project, measured to compare two builds (docs/guide/guides/benchmarks.md): in instructions, where the machine
/// counts them, and in the CPU time of the thread, so what other processes do hardly counts. Many short runs in turns, by
/// <c>.github/bench/measure.py</c>, say more than one long run. For the time and the memory of one build use BenchmarkDotNet.
/// <code>
/// probe list                          every case, and its set-up
/// probe find &lt;part of a name&gt;...         that each part names a case (CI, for the default of the workflow)
/// probe plan &lt;file&gt; &lt;part of a name&gt;...  how many calls each case needs, for every run to do the same
/// probe run &lt;plan&gt; &lt;results&gt;            measures them
/// </code>
/// </summary>
internal static class Probe
{
    private const double BatchNanoseconds = 3_000_000, CaseNanoseconds = 600_000_000;

    private static int _counter = -1;

    private sealed record Case(string Name, Type Type, MethodInfo Method, (MemberInfo Member, object? Value)[] Parameters)
    {
        public int Period => Method.GetCustomAttribute<ProbePeriodAttribute>()?.Calls ?? 1;

        /// <summary>What BenchmarkDotNet says of this case, so that it is set up as there: a set-up with a <c>Target</c> is for that method alone</summary>
        public Descriptor Descriptor { get; } = BenchmarkConverter.TypeToBenchmarks(Type).BenchmarksCases.First(x => x.Descriptor.WorkloadMethod == Method).Descriptor;
    }

    public static async Task<int> RunAsync(string[] args)
    {
        switch (args)
        {
            case ["list"]:
                foreach (var one in Cases()) Console.WriteLine($"{one.Name} {one.Descriptor.GlobalSetupMethod?.Name}".TrimEnd());
                return 0;

            case ["find", .. { Length: > 0 } wanted]:
                return Choose(wanted) is null ? 1 : 0;

            case ["plan", var file, .. { Length: > 0 } wanted]:
                if (Choose(wanted) is not { } chosen) return 1;
                var lines = new List<string>();
                foreach (var one in chosen) lines.Add(await PlanAsync(one));
                await File.WriteAllLinesAsync(file, lines);
                return 0;

            case ["run", var plan, var results]:
                var cases = Cases().ToDictionary(x => x.Name);
                var measured = new List<string>();
                await foreach (var line in File.ReadLinesAsync(plan))
                {
                    var parts = line.Split(';');
                    if (!cases.TryGetValue(parts[0], out var one))
                    {
                        // a case of the plan that this build does not have: never a table without it
                        await Console.Error.WriteLineAsync($"This build has no case '{parts[0]}'");
                        return 1;
                    }

                    measured.Add(await MeasureAsync(one, int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture)));
                }

                await File.WriteAllLinesAsync(results, measured); // not the output: the log of the server is in it
                return 0;

            default:
                await Console.Error.WriteLineAsync("probe list | probe find <part of a name>... | probe plan <file> <part of a name>... | probe run <plan> <results>");
                return 2;
        }
    }

    /// <summary>The cases of every part of a name, once each; null, and every part that names none with the list of the cases, if one does not</summary>
    private static List<Case>? Choose(string[] wanted)
    {
        var all = Cases().ToList();
        var chosen = new List<Case>();
        var missing = new List<string>();
        foreach (var part in wanted)
        {
            var found = all.Where(x => x.Name.Contains(part, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0) missing.Add(part);
            chosen.AddRange(found.Where(x => chosen.All(y => y.Name != x.Name)));
        }

        if (missing.Count == 0) return chosen;
        Console.Error.WriteLine($"No case has {string.Join(", ", missing.Select(x => $"'{x}'"))} in its name. The cases:\n{string.Join('\n', all.Select(x => x.Name))}");
        return null;
    }

    /// <summary>
    /// Every benchmark, with each value of its parameters. Not those that return a task: they work on other threads too (a socket, a
    /// reader), and only this one is measured. A set-up or a clean-up that returns a task is awaited, outside what is measured.
    /// </summary>
    private static IEnumerable<Case> Cases()
    {
        foreach (var type in typeof(Probe).Assembly.GetTypes().OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            var methods = type.GetMethods().Where(x => x.IsDefined(typeof(BenchmarkAttribute))).ToArray();
            if (methods.Length == 0) continue;

            IEnumerable<(MemberInfo Member, object? Value)[]> parameters = [[]];
            foreach (var member in type.GetMembers())
            {
                if (member.GetCustomAttribute<ParamsAttribute>() is { } values)
                {
                    parameters = parameters.SelectMany(x => values.Values.Select(value => ((MemberInfo, object?)[])[.. x, (member, value)])).ToArray();
                }
            }

            foreach (var method in methods.Where(x => !ReturnsATask(x)))
            {
                foreach (var set in parameters)
                {
                    var name = type.Name.Replace("Benchmark", "", StringComparison.Ordinal) + "." + method.Name;
                    if (set.Length > 0)
                    {
                        name += $"({string.Join(',', set.Select(x =>
                            string.Create(CultureInfo.InvariantCulture, $"{x.Member.Name.TrimStart('_')}={x.Value}")))})";
                    }

                    yield return new Case(name, type, method, set);
                }
            }
        }

        static bool ReturnsATask(MethodInfo method) =>
            typeof(Task).IsAssignableFrom(method.ReturnType) || method.ReturnType == typeof(ValueTask) ||
            (method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>));
    }

    /// <summary>The benchmark set up, and a call of it</summary>
    private static async Task<(object Instance, Action Call)> PrepareAsync(Case one)
    {
        var instance = Activator.CreateInstance(one.Type)!;
        foreach (var (member, value) in one.Parameters)
        {
            if (member is FieldInfo field) field.SetValue(instance, value);
            else ((PropertyInfo)member).SetValue(instance, value);
        }

        if (one.Descriptor.GlobalSetupMethod is { } setup) await InvokeAsync(setup, instance);
        if (one.Method.ReturnType == typeof(void)) return (instance, one.Method.CreateDelegate<Action>(instance));
        return (instance, (Action)typeof(Probe).GetMethod(nameof(Drop), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(one.Method.ReturnType).Invoke(null, [one.Method.CreateDelegate(typeof(Func<>).MakeGenericType(one.Method.ReturnType), instance)])!);
    }

    private static Action Drop<T>(Func<T> call) => () => GC.KeepAlive(call());

    private static async Task EndAsync(Case one, object instance)
    {
        if (one.Descriptor.GlobalCleanupMethod is { } cleanup) await InvokeAsync(cleanup, instance);
        (instance as IDisposable)?.Dispose();
    }

    private static async Task InvokeAsync(MethodInfo method, object instance)
    {
        switch (method.Invoke(instance, null))
        {
            case Task task:
                await task;
                break;
            case ValueTask task:
                await task;
                break;
        }
    }

    private static async Task<string> PlanAsync(Case one)
    {
        var (instance, call) = await PrepareAsync(one);
        await WarmAsync(one, call, one.Period);

        var (batch, took) = (one.Period, 0d);
        for (;;)
        {
            var before = Cpu();
            for (var i = 0; i < batch; i++) call();
            took = Cpu() - before;
            if (took >= BatchNanoseconds || batch >= 10_000_000) break;
            batch *= 2;
        }

        await EndAsync(one, instance);
        return string.Create(CultureInfo.InvariantCulture, $"{one.Name};{batch};{(int)Math.Clamp(CaseNanoseconds / took, 20, 200)}");
    }

    /// <summary>
    /// Calls until the compiler has put the final code in place: it does so in the background, after a pause in new code, and the first case of a
    /// type pays for all of them. A fixed number of passes measured the first of two like cases in code that was not final yet, at many times its cost.
    /// A pass without a compiled method may be the one that starts the count of the calls, so two of them end it
    /// </summary>
    private static async Task WarmAsync(Case one, Action call, int calls)
    {
        const int most = 60;
        for (var (pass, quiet) = (0, 0); pass < 3 || quiet < 2; pass++)
        {
            if (pass == most) throw new InvalidOperationException($"{one.Name} still compiles after {most} passes, so what it costs is not known");
            var before = JitInfo.GetCompiledMethodCount();
            for (var i = 0; i < Math.Max(calls, 100); i++) call(); // over the 30 calls that make a method hot
            await Task.Delay(250);
            quiet = JitInfo.GetCompiledMethodCount() == before ? quiet + 1 : 0;
        }
    }

    /// <summary>The median batch, for one call</summary>
    private static async Task<string> MeasureAsync(Case one, int batch, int batches)
    {
        var (instance, call) = await PrepareAsync(one);
        await WarmAsync(one, call, batch * Math.Max(10, batches / 6));

        // from here to the end of the count, no await: one thread, the one whose clock and counter are read
        OpenCounter();

        var (cpu, instructions) = (new double[batches], new double[batches]);
        for (var b = 0; b < batches; b++)
        {
            var (time, count) = (Cpu(), Instructions());
            for (var i = 0; i < batch; i++) call();
            instructions[b] = (Instructions() - count) / (double)batch;
            cpu[b] = (Cpu() - time) / (double)batch;
        }

        CloseCounter();
        await EndAsync(one, instance);
        Array.Sort(cpu);
        Array.Sort(instructions);
        return string.Create(CultureInfo.InvariantCulture, $"{one.Name};{cpu[batches / 2]:F2};{instructions[batches / 2]:F2}");
    }

    // ---- the clocks of the thread

    /// <summary>The CPU time of this thread in nanoseconds; on Windows, whose clock is too coarse, in cycles</summary>
    private static long Cpu()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = QueryThreadCycleTime(GetCurrentThread(), out var cycles);
            return (long)cycles;
        }

        const int threadCpuTime = 3;
        _ = clock_gettime(threadCpuTime, out var now);
        return now.Seconds * 1_000_000_000 + now.Nanoseconds;
    }

    private static long Instructions() => _counter >= 0 && read(_counter, out var count, sizeof(long)) == sizeof(long) ? count : 0;

    /// <summary>
    /// The counter of instructions of the processor, for this thread, without the kernel. Many virtual machines have none. Opened for each
    /// case: after an awaited set-up the case may run on another thread
    /// </summary>
    private static void OpenCounter()
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;
        const int perfEventOpen = 298, size = 128;
        var attributes = new byte[size]; // perf_event_attr: type 0 (hardware), config 1 (instructions)
        BitConverter.TryWriteBytes(attributes.AsSpan(4), size);
        BitConverter.TryWriteBytes(attributes.AsSpan(8), 1UL);
        BitConverter.TryWriteBytes(attributes.AsSpan(40), (1UL << 5) | (1UL << 6)); // exclude_kernel, exclude_hv
        _counter = (int)syscall(perfEventOpen, attributes, 0, -1, -1, 0);
        var before = Instructions();
        for (var i = 0; i < 100_000; i++) GC.KeepAlive(attributes);
        if (Instructions() - before < 100_000) CloseCounter(); // it opened, and does not count
    }

    private static void CloseCounter()
    {
        if (_counter >= 0) _ = close(_counter);
        _counter = -1;
    }

#pragma warning disable CA5392, SYSLIB1054, IDE1006 // system libraries, by their own names
    [StructLayout(LayoutKind.Sequential)]
    private struct TimeSpec
    {
        public long Seconds, Nanoseconds;
    }

    [DllImport("libc")] private static extern int clock_gettime(int clock, out TimeSpec time);
    [DllImport("libc")] private static extern long syscall(long number, byte[] attributes, int process, int cpu, int group, ulong flags);
    [DllImport("libc")] private static extern nint read(int file, out long value, nint size);
    [DllImport("libc")] private static extern int close(int file);
    [DllImport("kernel32")] private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
    [DllImport("kernel32")] private static extern nint GetCurrentThread();
#pragma warning restore CA5392, SYSLIB1054, IDE1006
}
