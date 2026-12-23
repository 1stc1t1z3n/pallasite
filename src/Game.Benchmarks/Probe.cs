using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using BenchmarkDotNet.Attributes;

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
/// The benchmarks of this project, measured to compare two builds (docs/docs/Guides/benchmarks.md): in instructions, where the machine
/// counts them, and in the CPU time of the thread, so what other processes do hardly counts. Many short runs in turns, by
/// <c>.github/bench/measure.py</c>, say more than one long run. For the time and the memory of one build use BenchmarkDotNet.
/// <code>
/// probe list                          every case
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
    }

    public static int Run(string[] args)
    {
        switch (args)
        {
            case ["list"]:
                foreach (var one in Cases()) Console.WriteLine(one.Name);
                return 0;

            case ["plan", var file, .. { Length: > 0 } wanted]:
                var chosen = new List<Case>();
                foreach (var part in wanted)
                {
                    var found = Cases().Where(x => x.Name.Contains(part, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (found.Count == 0)
                    {
                        Console.Error.WriteLine($"No case has '{part}' in its name. The cases:\n{string.Join('\n', Cases().Select(x => x.Name))}");
                        return 1;
                    }

                    chosen.AddRange(found.Where(x => chosen.All(y => y.Name != x.Name)));
                }

                File.WriteAllLines(file, chosen.Select(Plan));
                return 0;

            case ["run", var plan, var results]:
                OpenCounter();
                var cases = Cases().ToDictionary(x => x.Name);
                var lines = new List<string>();
                foreach (var line in File.ReadLines(plan))
                {
                    var parts = line.Split(';');
                    if (cases.TryGetValue(parts[0], out var one))
                    {
                        lines.Add(Measure(one, int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture)));
                    }
                }

                File.WriteAllLines(results, lines); // not the output: the log of the server is in it
                return 0;

            default:
                Console.Error.WriteLine("probe list | probe plan <file> <part of a name>... | probe run <plan> <results>");
                return 2;
        }
    }

    /// <summary>Every benchmark, with each value of its parameters. Not the asynchronous ones: they work on other threads too</summary>
    private static IEnumerable<Case> Cases()
    {
        foreach (var type in typeof(Probe).Assembly.GetTypes().OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            var methods = type.GetMethods().Where(x => x.IsDefined(typeof(BenchmarkAttribute))).ToArray();
            if (methods.Length == 0 || type.GetMethods().Any(x => x.IsDefined(typeof(GlobalSetupAttribute)) && ReturnsATask(x))) continue;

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
    private static (object Instance, Action Call) Prepare(Case one)
    {
        var instance = Activator.CreateInstance(one.Type)!;
        foreach (var (member, value) in one.Parameters)
        {
            if (member is FieldInfo field) field.SetValue(instance, value);
            else ((PropertyInfo)member).SetValue(instance, value);
        }

        foreach (var setup in one.Type.GetMethods().Where(x => x.IsDefined(typeof(GlobalSetupAttribute)))) setup.Invoke(instance, null);
        if (one.Method.ReturnType == typeof(void)) return (instance, one.Method.CreateDelegate<Action>(instance));
        return (instance, (Action)typeof(Probe).GetMethod(nameof(Drop), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(one.Method.ReturnType).Invoke(null, [one.Method.CreateDelegate(typeof(Func<>).MakeGenericType(one.Method.ReturnType), instance)])!);
    }

    private static Action Drop<T>(Func<T> call) => () => GC.KeepAlive(call());

    private static void End(object instance)
    {
        foreach (var cleanup in instance.GetType().GetMethods().Where(x => x.IsDefined(typeof(GlobalCleanupAttribute)))) cleanup.Invoke(instance, null);
        (instance as IDisposable)?.Dispose();
    }

    private static string Plan(Case one)
    {
        var (instance, call) = Prepare(one);
        for (var until = Stopwatch.StartNew(); until.ElapsedMilliseconds < 300;) call();

        var (batch, took) = (one.Period, 0d);
        for (;;)
        {
            var before = Cpu();
            for (var i = 0; i < batch; i++) call();
            took = Cpu() - before;
            if (took >= BatchNanoseconds || batch >= 10_000_000) break;
            batch *= 2;
        }

        End(instance);
        return string.Create(CultureInfo.InvariantCulture, $"{one.Name};{batch};{(int)Math.Clamp(CaseNanoseconds / took, 20, 200)}");
    }

    /// <summary>The median batch, for one call</summary>
    private static string Measure(Case one, int batch, int batches)
    {
        var (instance, call) = Prepare(one);
        for (var pass = 0; pass < 3; pass++)
        {
            for (var i = 0; i < batch * Math.Max(10, batches / 6); i++) call();
            Thread.Sleep(250); // the compiler puts the final code in place
        }

        var (cpu, instructions) = (new double[batches], new double[batches]);
        for (var b = 0; b < batches; b++)
        {
            var (time, count) = (Cpu(), Instructions());
            for (var i = 0; i < batch; i++) call();
            instructions[b] = (Instructions() - count) / (double)batch;
            cpu[b] = (Cpu() - time) / (double)batch;
        }

        End(instance);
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

    /// <summary>The counter of instructions of the processor, for this thread, without the kernel. Many virtual machines have none</summary>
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
        if (Instructions() - before < 100_000) _counter = -1; // it opened, and does not count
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
    [DllImport("kernel32")] private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
    [DllImport("kernel32")] private static extern nint GetCurrentThread();
#pragma warning restore CA5392, SYSLIB1054, IDE1006
}
