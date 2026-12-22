using System.Reflection;
using Pallasite.Networking;

namespace Pallasite;

/// <summary>
/// This will be registered as a keyed service.
/// Used to define where to load packet types and handlers from
/// </summary>
public interface IPacketLocationProvider
{
    /// <summary>Assemblies with the packet handlers</summary>
    IReadOnlyCollection<Assembly> GetPacketAssemblies();

    /// <summary>
    /// Handlers of the features that are on (ADR-008), besides the ones of the assemblies. They are already checked: none
    /// takes a packet that another handles
    /// </summary>
    IReadOnlyCollection<Type> GetFeatureHandlers() => [];

    /// <summary>The packets of this server that are read in <paramref name="direction"/> (see
    /// <see cref="ProtocolPackets"/>)</summary>
    IReadOnlyCollection<Type> GetPacketTypes(EDirection direction);
}
