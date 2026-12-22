using Pallasite.API;

namespace Pallasite.Game.Commands;

/// <summary>The command manager's own answers (this library is below Game.Server's Texts)</summary>
public static class CommandTexts
{
    public static readonly Text HelpHeader = new("commands.help-header",
        "Comandos disponíveis:",
        "Available commands:");

    public static readonly Text NoPermission = new("commands.no-permission",
        "Não tens permissão para usar este comando.",
        "You are not allowed to use this command.");

    public static readonly Text InvalidArguments = new("commands.invalid-arguments",
        "Argumentos inválidos:",
        "Invalid arguments:");

    /// <summary>{0}: the command</summary>
    public static readonly Text Failed = new("commands.failed",
        "Não foi possível executar o comando {0}.",
        "The command {0} could not be run.");

    /// <summary>{0}: the command</summary>
    public static readonly Text Unknown = new("commands.unknown",
        "Comando desconhecido: {0}",
        "Unknown command: {0}");
}
