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

    /// <summary>
    /// The name the chat line is read by ("" for none; a command's as it is registered, whatever the case it was typed in), or null when it runs a command that needs a permission, or the help: what a staff member
    /// who watches may type. A manager without an override refuses him every line, also <c>/invisible</c> and leaving by the menu.
    /// </summary>
    string? CommandOfEveryPlayer(string chatline) => chatline;
}