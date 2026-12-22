using System.Reflection;
using Pallasite.API.Game;
using Pallasite.API.Game.World;

namespace Pallasite.API;

public interface ICommandManager
{
    void Register(string ns, Assembly? assembly = null);

    /// <summary>One command class with its <c>[Command]</c>; throws when another command has the name</summary>
    void Register(Type command);
    Task ReloadAsync(CancellationToken token = default);
    bool HavePerm(Guid group, string cmd);
    bool CanUseCommand(IPlayerEntity player, string cmd);
    Task HandleAsync(IGameConnection connection, string chatline);
    Dictionary<Guid, PermissionGroup> Groups { get; }
}