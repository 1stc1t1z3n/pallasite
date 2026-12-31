namespace Pallasite.API.PluginTypes;

/// <summary>
/// A handler that only stands in for a feature the server does not have ("not available yet"): the handler of a feature
/// may take its packets. The others belong to the core and nothing replaces them.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class PlaceholderHandlerAttribute : Attribute;
