using System.Collections;
using System.Reflection;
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
public static class OptionsExtensions
{
    /// <summary><see cref="OptionsBuilderConfigurationExtensions.BindConfiguration{TOptions}"/>, with a configured list
    /// replacing its default</summary>
    public static OptionsBuilder<T> BindOptions<T>(this OptionsBuilder<T> builder, string configSectionPath)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configSectionPath);
        // the Configure actions run in their order: this one empties the lists before the binding fills them
        return builder
            .Configure<IConfiguration>((o, cfg) => ClearConfiguredLists(cfg.GetSection(configSectionPath), o))
            .BindConfiguration(configSectionPath);
    }

    /// <summary><see cref="ConfigurationBinder.Bind(IConfiguration, object)"/>, with a configured list replacing its default</summary>
    public static void BindOptions(this IConfiguration section, object target)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(target);
        ClearConfiguredLists(section, target);
        section.Bind(target);
    }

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
