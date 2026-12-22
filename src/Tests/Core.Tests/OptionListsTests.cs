using System.Collections;
using System.Globalization;
using System.Reflection;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite;
using Pallasite.API.Extensions;
using Pallasite.Game.Extensions;
using Xunit;

namespace Core.Tests;

/// <summary>A list an operator configures replaces its default; the binder alone adds it to the default</summary>
public class OptionListsTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) => new ConfigurationBuilder()
        .AddInMemoryCollection(values.Select(x => new KeyValuePair<string, string?>(x.Key, x.Value))).Build();

    private static GameOptions ReadGame(params (string Key, string Value)[] values)
    {
        var services = new ServiceCollection().AddSingleton(Config(values));
        services.AddGameOptions(); // what the game server registers
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<GameOptions>>().Value;
    }

    [Fact]
    public void TheBinderAlone_AddsToTheDefaults()
    {
        var options = new GameOptions();
        Config(("Game:Guild:ManagerNpcs:0", "20000")).GetSection("Game").Bind(options);
        options.Guild.ManagerNpcs.Should().Equal(11000, 11002, 11004, 20000);
    }

    [Fact]
    public void TheGameServer_ReplacesTheConfiguredLists()
    {
        var options = ReadGame(("Game:Guild:ManagerNpcs:0", "20000"), ("Game:Skills:PoisonRateByRank:0", "7"),
            ("Game:Skills:PoisonRateByRank:1", "8"), ("Game:Skills:PoisonLevelChance:0", "60"));

        options.Guild.ManagerNpcs.Should().Equal(20000u);
        options.Skills.PoisonRateByRank.Should().Equal(7, 8);
        options.Skills.PoisonLevelChance.Should().Equal(60);
    }

    [Fact]
    public void ListsNotConfigured_KeepTheirDefaults()
    {
        var options = ReadGame(("Game:Guild:CreateFee", "1"));
        options.Guild.ManagerNpcs.Should().Equal(11000u, 11002u, 11004u);
        options.Skills.PoisonRateByRank.Should().Equal(new GameOptions().Skills.PoisonRateByRank);
    }

    [Fact]
    public void EveryOptionType_ConfiguredListsDoNotGrow()
    {
        var grown = ListsThatGrow(static (section, target) => section.BindOptions(target));
        grown.Should().BeEmpty();
    }

    /// <summary>What the binder alone does to each list with a default: the options that were wrong</summary>
    internal static List<string> ListsThatGrow(Action<IConfiguration, object> bind)
    {
        var grown = new List<string>();
        foreach (var type in OptionTypes())
        {
            foreach (var path in ListsWithDefaults(Activator.CreateInstance(type)!, ""))
            {
                var target = Activator.CreateInstance(type)!;
                var (key, value) = OneItem(path.List, path.Path);
                bind(Config((key, value)), target);
                var count = Count(Follow(target, path.Path));
                if (count != 1) grown.Add($"{type.Name}:{path.Path} has {count} items, 1 configured");
            }
        }

        return grown;
    }

    /// <summary>The classes named ...Options of the server's assemblies that the binder can make. ManagementOptions is
    /// read by hand, key by key.</summary>
    private static List<Type> OptionTypes()
    {
        var assemblies = new[]
        {
            typeof(GameOptions).Assembly, typeof(HostingOptions).Assembly, typeof(OptionsExtensions).Assembly
        }.SelectMany(a => a.GetReferencedAssemblies().Select(Assembly.Load).Append(a))
            .Where(a => a.GetName().Name is { } n && !n.StartsWith("System", StringComparison.Ordinal) &&
                        !n.StartsWith("Microsoft", StringComparison.Ordinal))
            .Distinct();
        var types = assemblies.SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false, IsGenericType: false } &&
                        t.Name.EndsWith("Options", StringComparison.Ordinal) && t.Namespace?.StartsWith("Pallasite", StringComparison.Ordinal) == true &&
                        t.GetConstructor(Type.EmptyTypes) is not null && t.Name != "ManagementOptions")
            .ToList();
        types.Should().Contain([typeof(GameOptions), typeof(HostingOptions)]);
        return types;
    }

    private static IEnumerable<(string Path, Type List)> ListsWithDefaults(object options, string path)
    {
        foreach (var property in options.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var type = property.PropertyType;
            if (property.GetIndexParameters().Length > 0 || type == typeof(string) || !type.IsClass && !type.IsInterface ||
                OptionsExtensions.IsDictionary(type) || property.GetValue(options) is not { } value) continue;
            // a property the binder cannot set, as one that gives the configured list or the original one
            if (property.SetMethod is not { IsPublic: true } && value is not IList { IsReadOnly: false, IsFixedSize: false }) continue;
            var at = path.Length == 0 ? property.Name : path + ":" + property.Name;
            if (value is IEnumerable) { if (Count(value) > 0) yield return (at, property.PropertyType); }
            else
            {
                foreach (var inner in ListsWithDefaults(value, at)) yield return inner;
            }
        }
    }

    private static object Follow(object target, string path)
    {
        foreach (var name in path.Split(':')) target = target.GetType().GetProperty(name)!.GetValue(target)!;
        return target;
    }

    private static int Count(object list) => list is ICollection c ? c.Count : ((IEnumerable)list).Cast<object>().Count();

    /// <summary>One configured item of a list of <paramref name="list"/></summary>
    private static (string Key, string Value) OneItem(Type list, string path)
    {
        var item = list.IsArray ? list.GetElementType()! : list.GetGenericArguments().Last();
        if (Simple(item)) return ($"{path}:0", Sample(item));
        var field = item.GetProperties().First(p => p.CanWrite && Simple(p.PropertyType));
        return ($"{path}:0:{field.Name}", Sample(field.PropertyType));
    }

    private static bool Simple(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(TimeSpan);
    }

    private static string Sample(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t.IsEnum) return Enum.GetNames(t)[^1];
        if (t == typeof(bool)) return "true";
        if (t == typeof(string)) return "configured";
        if (t == typeof(TimeSpan)) return "00:00:01";
        return 1.ToString(CultureInfo.InvariantCulture);
    }
}
