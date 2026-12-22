using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;
using Pallasite.API.PluginTypes;

namespace Pallasite.API.Features;

/// <summary>
/// The one entry point of a feature (ADR-008): a class the executable lists with <c>AddFeature&lt;T&gt;()</c>. A feature
/// of the list does nothing until <c>Features:{Id}:Enabled</c> is true. It runs with all the powers of the server:
/// there is no sandbox.
/// </summary>
public interface IFeature
{
    /// <summary>1 to 32 of <c>a-z 0-9 -</c>; the name of its configuration section and of its metrics. Never reused</summary>
    static abstract string Id { get; }

    /// <summary>Says what the feature brings. Runs once, before the services exist: no I/O and no work here</summary>
    static abstract void Configure(IFeatureBuilder feature);
}

/// <summary>What a feature may bring. A mistake here (a name somebody has already) stops the start</summary>
public interface IFeatureBuilder
{
    /// <summary>
    /// The settings of the feature, from <c>Features:{Id}</c>; validate them on what this returns. They are read, and
    /// a bad value stops the start, only when the feature is on
    /// </summary>
    OptionsBuilder<T> AddOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>() where T : class;

    /// <summary>
    /// One instance for the server, created at the start with its services. It hears every event it has an interface
    /// for (<see cref="IOn{T}"/>, <see cref="IAsk{T}"/>, <see cref="IModify{T}"/>); one that has none is only created
    /// </summary>
    void Add<T>() where T : class;

    /// <summary>A command with its <c>[Command]</c>, a new instance for each use</summary>
    void AddCommand<T>() where T : class;

    /// <summary>A quest with its <c>[Quest]</c>, an instance for each player</summary>
    void AddQuest<T>() where T : class, IQuest;

    /// <summary>
    /// The handler of a packet the core has none for, or only a <see cref="PlaceholderHandlerAttribute"/> one. Any
    /// other packet that has a handler stops the start
    /// </summary>
    void AddPacketHandler<T>() where T : class, IPacketHandler;
}

/// <summary>Work of a feature on the tick, by the clock of the server</summary>
public interface IGameTimers
{
    /// <summary>
    /// Runs <paramref name="work"/> on the tick every <paramref name="period"/> until disposed. It has to be short, as
    /// everything on the tick; one that throws is logged and runs again the next time
    /// </summary>
    IDisposable Every(TimeSpan period, Action work);
}
