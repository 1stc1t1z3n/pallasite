using System.Security.Cryptography;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Monsters;

namespace Pallasite.Game.Biologist;

/// <summary>
/// The Biologist's file (docs/design/biologist.md): read once at the start. With no <c>biologist.json</c> there is no Biologist. The quest class
/// (<see cref="Quest.BiologistQuest"/>) asks it for the steps; it holds no state of a player.
/// </summary>
public sealed class BiologistService(ILogger<BiologistService> logger, IFileProvider files, IItemManager items) : ILoadable
{
    private BiologistFile _file = new();

    internal BiologistFile File => _file;

    internal void Set(BiologistFile file) => _file = file;

    /// <summary>The draw of the chance, 1 to 100; tests put theirs here</summary>
    internal Func<int, int, int>? Roller { get; set; }

    internal int Between(int min, int max) => Roller is { } roll ? roll(min, max) : RandomNumberGenerator.GetInt32(min, max);

    public async Task LoadAsync(CancellationToken token = default)
    {
        var info = files.GetFileInfo("biologist.json");
        if (!info.Exists) return;
        string text;
        try
        {
            await using var stream = info.CreateReadStream();
            using var reader = new StreamReader(stream);
            text = await reader.ReadToEndAsync(token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FatalLoadException($"biologist.json: the file cannot be read: {e.Message}");
        }

        if (!BiologistFile.TryParse(text, out var file, out var error)) throw new FatalLoadException($"biologist.json: {error}");
        Set(file);
        logger.LogInformation("Biologist: {Steps} steps", file.Steps.Count);
    }

    internal void Validate(IMonsterManager monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        if (_file.Steps.Count == 0) return;
        foreach (var item in _file.Items())
        {
            if (items.GetItem(item) is null) throw new FatalLoadException($"biologist.json: the item {item} is not an item of the table");
        }

        if (monsters.GetMonster(_file.Npc) is not { } npc) throw new FatalLoadException($"biologist.json: the NPC {_file.Npc} is not a monster of the table");
        if (npc.Type != Pallasite.API.Game.Types.Entities.EEntityType.NPC) throw new FatalLoadException($"biologist.json: the NPC {_file.Npc} must be a monster of the type NPC");
        foreach (var monster in _file.Steps.SelectMany(s => s.From.Concat(s.StoneFrom)).Distinct())
        {
            if (monsters.GetMonster(monster) is null) throw new FatalLoadException($"biologist.json: the monster {monster} is not a monster of the table");
        }

        for (var i = 0; i < _file.Steps.Count; i++)
        {
            var step = _file.Steps[i];
            if (step.From.Count == 0) logger.LogWarning("biologist.json: step {Step} has no monsters in 'from', so its piece drops from nobody", i + 1);
            if (step.Stone != 0 && step.StoneFrom.Count == 0) logger.LogWarning("biologist.json: step {Step} has a stone and no 'stoneFrom', so its stone drops from nobody", i + 1);
        }

        if (_file.Elixir == 0) logger.LogWarning("biologist.json: there is no elixir, so the chance never rises");
    }
}
