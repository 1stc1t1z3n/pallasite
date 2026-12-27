using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;

namespace Pallasite.Game.Quiz;

/// <summary>The quiz event (docs/design/quiz-event.md). It reads and checks the operator's files at the start; the run is in the other part</summary>
public sealed partial class QuizService(ILogger<QuizService> logger, IOptions<GameOptions> gameOptions, IFileProvider files, IServiceProvider services,
    TimeProvider time) : ILoadable
{
    private QuizOptions Options => gameOptions.Value.Quiz;

    private ServerFlags Flags => services.GetRequiredService<ServerFlags>();

    internal QuizFile File { get; private set; } = new();

    public async Task LoadAsync(CancellationToken token = default)
    {
        if (!Options.Enabled) return;
        var info = files.GetFileInfo("quiz.json");
        if (!info.Exists) throw new FatalLoadException("Game:Quiz is enabled and there is no quiz.json in the data folder");
        QuizFile file;
        try
        {
            await using var stream = info.CreateReadStream();
            using var reader = new StreamReader(stream);
            if (!QuizFile.TryParse(await reader.ReadToEndAsync(token), out file, out var error)) throw new FatalLoadException($"quiz.json: {error}");
        }
        catch (Exception e) when (e is not (FatalLoadException or OperationCanceledException))
        {
            throw new FatalLoadException($"quiz.json: the file cannot be read: {e.Message}");
        }

        File = file;
        logger.LogInformation("Quiz: {Questions} questions", file.Questions.Count);
    }

    /// <summary>What only the loaded world can say: the map is there, the ground is inside it and the entry can be stood on</summary>
    internal void Validate(IWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!Options.Enabled) return;
        if (world.GetMapByName(Options.Map) is not Map map) throw new FatalLoadException($"Game:Quiz:Map: this server has no map {Options.Map}");
        foreach (var area in Options.Stands.Append(Options.AreaO).Append(Options.AreaX))
        {
            var (x, y) = DungeonManager.Corner(map, area.X, area.Y);
            var (farX, farY) = DungeonManager.Corner(map, area.X + area.Width, area.Y + area.Height);
            if (!map.IsPositionInside(x, y) || !map.IsPositionInside(farX - 1, farY - 1))
                throw new FatalLoadException($"Game:Quiz: an area at {area.X},{area.Y} goes outside the map {map.Name}");
        }

        var (entryX, entryY) = DungeonManager.Corner(map, Options.Entry.X, Options.Entry.Y);
        if (!map.IsPositionInside(entryX, entryY) || map.IsAttr(new Coordinates((uint)entryX, (uint)entryY), EMapAttributes.BLOCK | EMapAttributes.OBJECT))
            throw new FatalLoadException("Game:Quiz:Entry is outside the map or on ground that cannot be walked");
        if (Options.EntryNpc == 0) logger.LogWarning("Game:Quiz:EntryNpc is not set: nobody can enter the quiz");
        if (!gameOptions.Value.Maps.Closed.Contains(map.Name, StringComparer.OrdinalIgnoreCase))
            logger.LogWarning("Game:Quiz:Map {Map} is not in Game:Maps:Closed: players can walk or warp into it", map.Name);
    }
}
