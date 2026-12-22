using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

public record struct CommandContext<T>(IPlayerEntity Player, T Arguments);

public record struct CommandContext(IPlayerEntity Player);
