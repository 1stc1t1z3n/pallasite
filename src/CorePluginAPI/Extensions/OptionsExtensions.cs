using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Pallasite.API.Extensions;

/// <summary>
/// The configuration binder adds the configured items of a list to its default items instead of replacing them: a
/// list of 3 defaults configured with 2 items ends up with 5, and a list read by position never reads the configured
/// ones. Here a list (array, list, set) that is configured is emptied before the binding, and one that is not keeps
/// its defaults. A dictionary is left to the binder: a configured key replaces its default and the other keys stay.
/// </summary>
public static partial class OptionsExtensions
{
    /// <summary><see cref="OptionsBuilderConfigurationExtensions.BindConfiguration{TOptions}"/>, with a configured list
    /// replacing its default</summary>
    public static OptionsBuilder<T> BindOptions<T>(this OptionsBuilder<T> builder, string configSectionPath)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configSectionPath);
        // what BindConfiguration does, through the binding below; and the class is one of those read before the start
        builder.Configure<IConfiguration>((o, cfg) => Section(cfg, configSectionPath).BindOptions(o));
        builder.Services.AddSingleton<IOptionsChangeTokenSource<T>>(provider =>
            new ConfigurationChangeTokenSource<T>(builder.Name, Section(provider.GetRequiredService<IConfiguration>(), configSectionPath)));
        builder.Services.AddSingleton(new BoundSettings(provider => provider.GetRequiredService<IOptionsFactory<T>>().Create(builder.Name)));
        return builder;
    }

    // an empty path is the root: the settings that sit beside the sections
    private static IConfiguration Section(IConfiguration configuration, string path) => path.Length == 0 ? configuration : configuration.GetSection(path);

    /// <summary><see cref="ConfigurationBinder.Bind(IConfiguration, object)"/>, with a configured list replacing its default</summary>
    public static void BindOptions(this IConfiguration section, object target)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(target);
        ClearConfiguredLists(section, target);
        Read(section, target.GetType(), () =>
        {
            section.Bind(target);
            return target;
        });
    }

    /// <summary><see cref="ConfigurationBinder.Get{T}(IConfiguration)"/>, refusing a value that cannot be read as
    /// <see cref="BindOptions(IConfiguration, object)"/> does</summary>
    public static T? GetSettings<T>(this IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(section);
        return Read(section, typeof(T), section.Get<T>);
    }

    private static TResult Read<TResult>(IConfiguration section, Type target, Func<TResult> read)
    {
        try
        {
            return read();
        }
        catch (InvalidOperationException e)
        {
            // without what was thrown: it, and what it wraps, may say the value, which may be a secret, and this gets logged. A message of
            // another wording names no key: then the section, or the class at the root
            var key = UnreadKey().Match(e.Message) is { Success: true } unread ? unread.Groups[1].Value
                : (section as IConfigurationSection)?.Path ?? target.Name;
            throw new UnreadSettingException(key, target);
        }
    }

    // the end of the binder's message: "... at 'Section:Key' to type 'System.Int32'."
    [GeneratedRegex(@" at '([^']*)' to type '[^']*'\.?$")]
    private static partial Regex UnreadKey();

    /// <summary>
    /// Reads every settings class bound with <see cref="BindOptions{T}"/>, and refuses those with a value that cannot be read as its type, one
    /// failure for each. What their validations say is left to whoever reads them
    /// </summary>
    public static void ReadBoundSettings(IServiceProvider services)
    {
        var faults = new List<string>();
        foreach (var settings in services.GetServices<BoundSettings>())
        {
            try
            {
                settings.Read(services);
            }
            catch (UnreadSettingException e)
            {
                faults.AddRange(e.Failures);
            }
            catch (OptionsValidationException)
            {
                // ValidateOnStart, or the first use
            }
        }

        if (faults.Count > 0) throw new OptionsValidationException("", typeof(object), faults.Distinct());
    }

    private sealed record BoundSettings(Action<IServiceProvider> Read);

    private sealed class UnreadSettingException(string key, Type options)
        : OptionsValidationException("", options, [$"the value at {key} cannot be read"]);

    /// <summary>Empties every list of <paramref name="target"/> (and of the objects in it) that <paramref name="section"/>
    /// configures</summary>
    public static void ClearConfiguredLists(IConfiguration section, object target)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(target);
        foreach (var property in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || !property.CanRead) continue;
            var type = property.PropertyType;
            if (type == typeof(string) || !type.IsClass && !type.IsInterface) continue;
            var child = section.GetSection(property.Name);
            if (!child.Exists() || property.GetValue(target) is not { } value) continue;

            if (IsDictionary(type)) continue;
            if (value is IEnumerable)
            {
                if (property.CanWrite && property.SetMethod!.IsPublic) property.SetValue(target, Empty(type, value));
                else if (value is IList { IsReadOnly: false, IsFixedSize: false } list) list.Clear();
                else value.GetType().GetMethod("Clear", Type.EmptyTypes)?.Invoke(value, null);
            }
            else
            {
                ClearConfiguredLists(child, value); // a section of options inside the options
            }
        }
    }

    /// <summary>A dictionary, or an interface of one: the binder sets its keys</summary>
    public static bool IsDictionary(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return typeof(IDictionary).IsAssignableFrom(type) || type.GetInterfaces().Append(type).Any(static i =>
            i.IsGenericType && (i.GetGenericTypeDefinition() == typeof(IDictionary<,>) ||
                                i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)));
    }

    /// <summary>An empty collection the property takes: its own type, or a list or set for an interface</summary>
    private static object Empty(Type type, object current)
    {
        if (type.IsArray) return Array.CreateInstance(type.GetElementType()!, 0);
        if (!type.IsInterface && !type.IsAbstract) return Activator.CreateInstance(type)!;
        if (type.IsGenericType)
        {
            var args = type.GetGenericArguments();
            var concrete = type.GetGenericTypeDefinition() == typeof(ISet<>) || type.GetGenericTypeDefinition() == typeof(IReadOnlySet<>)
                    ? typeof(HashSet<>).MakeGenericType(args)
                    : typeof(List<>).MakeGenericType(args);
            if (type.IsAssignableFrom(concrete)) return Activator.CreateInstance(concrete)!;
        }

        return Activator.CreateInstance(current.GetType())!;
    }
}
