namespace Pallasite.Game;

/// <summary>
/// A loadable that cannot do without its data (the experience table): <see cref="GameServer"/> does not swallow it like the
/// other loading errors, so the server stops at the start and the message says what is wrong
/// </summary>
public sealed class FatalLoadException(string message) : ServerStartException(message);
