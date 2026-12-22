using Pallasite.API;

namespace Pallasite.Game;

/// <summary>
/// Every text the core sends to players, in European Portuguese and in English (<see cref="Text"/>), one nested class
/// per feature (one file each, in this folder). A plugin declares its own the same way. <c>TextsTests</c> checks every
/// field, and that no chat line is written outside these classes.
/// </summary>
public static partial class Texts;
