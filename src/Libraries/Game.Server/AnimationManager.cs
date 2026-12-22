using System.Globalization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Microsoft.Extensions.Options;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

internal sealed class AnimationManager : IAnimationManager, ILoadable
{
    private readonly Dictionary<uint, Dictionary<AnimationType, Dictionary<AnimationSubType, Animation>>>
        _animations = new();

    private readonly Dictionary<(uint Monster, int Slot), TimeSpan> _blows = new();
    private readonly IMonsterManager _monsterManager;
    private readonly ILogger<AnimationManager> _logger;
    private readonly IStructuredFileProvider _structuredFileProvider;
    private readonly IFileProvider _fileProvider;
    private readonly MonsterSkillsOptions _skills;
    private int _withoutSpeed; // movement motions found but with no usable speed, said once at the end of the load
    private int _withoutAttack; // monsters with no usable attack motion: they hit every 2 s, said once too
    private int _attackClamped; // monsters whose time between hits was out of bounds, said once too

    public AnimationManager(IMonsterManager monsterManager, ILogger<AnimationManager> logger,
        IStructuredFileProvider structuredFileProvider, IFileProvider fileProvider, IOptions<GameOptions> options)
    {
        _skills = options.Value.MonsterSkills;
        _monsterManager = monsterManager;
        _logger = logger;
        _structuredFileProvider = structuredFileProvider;
        _fileProvider = fileProvider;
    }

    /// <summary>
    /// Load all the animation data for all characters and monsters.
    /// So the server can calculate movement duration.
    /// </summary>
    public async Task LoadAsync(CancellationToken token = default)
    {
        _logger.LogInformation("Loading animation data");
        _withoutSpeed = 0;
        _withoutAttack = 0;
        _attackClamped = 0;

        // Load character animations first
        var characterClasses = new[]
        {
            "warrior",
            "assassin",
            "sura",
            "shaman"
        };
        for (uint i = 0; i < characterClasses.Length; i++)
        {
            var characterClass = characterClasses[i];
            var pc1 = Path.Join("pc", characterClass);
            var pc2 = Path.Join("pc2", characterClass);

            await LoadAnimationAsync(i, AnimationType.WALK, AnimationSubType.GENERAL,
                Path.Join(pc1, "general", "walk.msa"));
            await LoadAnimationAsync(i, AnimationType.RUN, AnimationSubType.GENERAL,
                Path.Join(pc1, "general", "run.msa"));
            await LoadAnimationAsync(i + 4, AnimationType.WALK, AnimationSubType.GENERAL,
                Path.Join(pc2, "general", "walk.msa"));
            await LoadAnimationAsync(i + 4, AnimationType.RUN, AnimationSubType.GENERAL,
                Path.Join(pc2, "general", "run.msa"));
        }

        // Make sure mob data was loaded before proceeding
        await _monsterManager.LoadAsync(token);
        // Load monster animations
        foreach (var monster in _monsterManager.GetMonsters())
        {
            // The animation could be in monster or monster2
            var folder = monster.Folder.Trim('\0');
            if (folder.Length == 0) continue;

            var monster1 = Path.Join("monster", folder);
            var monster2 = Path.Join("monster2", folder);

            if (_fileProvider.GetDirectoryContents(monster1).Exists)
            {
                await LoadMonsterAnimationAsync(monster, monster1);
            }
            else if (_fileProvider.GetDirectoryContents(monster2).Exists)
            {
                await LoadMonsterAnimationAsync(monster, monster2);
            }
            else
            {
                _logger.LogWarning(
                    "Failed to find animation folder of monster {Name}({Id}) {Folder}", monster.TranslatedName,
                    monster.Id, monster.Folder);
            }
        }

        if (_withoutSpeed > 0)
        {
            // they move at no speed or jump from place to place: one line, the files are at debug level
            _logger.LogWarning(
                "{Count} movement motions came without a usable speed (no MotionDuration, or an Accumulation that is " +
                "missing, not three numbers or not forward); their monsters and characters move without one",
                _withoutSpeed);
        }

        if (_withoutAttack > 0)
        {
            _logger.LogWarning(
                "{Count} monsters came without a usable attack motion (no NORMAL_ATTACK in the motion list, no " +
                "MotionDuration, or no weight); they hit every 2 s", _withoutAttack);
        }

        if (_attackClamped > 0)
        {
            _logger.LogWarning(
                "{Count} monsters had a time between hits (attack motion x 100 / attack speed) out of {Min} to {Max} s; " +
                "it was kept at the nearest bound", _attackClamped, MonsterEntity.MinAttackInterval.TotalSeconds,
                MonsterEntity.MaxAttackInterval.TotalSeconds);
        }
    }

    private async Task LoadMonsterAnimationAsync(MonsterData monster, string folder)
    {
        var file = _fileProvider.GetFileInfo(Path.Combine(folder, "motlist.txt"));
        if (!file.Exists)
        {
            _logger.LogWarning("No motlist.txt in monster folder {Folder}", folder);
            return;
        }

        await using var fs = file.CreateReadStream();
        using var sr = new StreamReader(fs);
        // the attack motions (NORMAL_ATTACK, NORMAL_ATTACK1, ...): the client plays one of them, picked by the weight of
        // the 4th column, at the attack speed; the server hits at their weighted mean length
        double attackSum = 0, attackWeight = 0;
        while (await sr.ReadLineAsync() is { } line)
        {
            var parts = line.Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries); // any run of both
            if (parts.Length != 4) continue;
            if (!parts[0].Equals("general", StringComparison.InvariantCultureIgnoreCase)) continue;

            // the blow of a skill: only with the skills on and for the monsters that use one (no other motion file is read, so a bad one stops nothing)
            if (_skills.Enabled && _skills.Monsters.ContainsKey(monster.Id) && monster.Skills.Any(skill => skill.Id > 0) && Skills.MotionEvents.SlotOf(parts[1]) is var slot and >= 0)
            {
                await LoadSpecialBlowAsync(monster.Id, slot, Path.Join(folder, parts[2]));
            }

            if (parts[1].Equals("run", StringComparison.InvariantCultureIgnoreCase))
            {
                await LoadAnimationAsync(monster.Id, AnimationType.RUN, AnimationSubType.GENERAL,
                    Path.Join(folder, parts[2]));
            }
            else if (parts[1].Equals("walk", StringComparison.InvariantCultureIgnoreCase))
            {
                await LoadAnimationAsync(monster.Id, AnimationType.WALK, AnimationSubType.GENERAL,
                    Path.Join(folder, parts[2]));
            }
            else if (parts[1].StartsWith("normal_attack", StringComparison.InvariantCultureIgnoreCase) &&
                     float.TryParse(parts[3], CultureInfo.InvariantCulture, out var weight) && weight > 0 &&
                     await ReadDurationAsync(Path.Join(folder, parts[2])) is { } duration)
            {
                attackSum += duration * weight;
                attackWeight += weight;
            }
        }

        if (attackWeight > 0)
        {
            var attack = new Animation((float)(attackSum / attackWeight), 0, 0, 0);
            PutAnimation(monster.Id, AnimationType.ATTACK, AnimationSubType.GENERAL, attack);
            MonsterEntity.AttackIntervalOf(attack, monster.AttackSpeed, out var clamped);
            if (clamped) _attackClamped++;
        }
        else if (monster.Type == EEntityType.MONSTER)
        {
            _withoutAttack++;
        }
    }

    /// <summary>The MotionDuration of a motion file, if it is there and above zero</summary>
    private async Task<float?> ReadDurationAsync(string path)
    {
        if (!_fileProvider.GetFileInfo(path).Exists) return null;
        var duration = (await _structuredFileProvider.GetAsync(path)).GetFloatValue("MotionDuration");
        return duration is > 0 && float.IsFinite(duration.Value) ? duration : null;
    }

    public TimeSpan? GetSpecialBlow(uint monsterId, int slot) => _blows.TryGetValue((monsterId, slot), out var at) ? at : null;

    private async Task LoadSpecialBlowAsync(uint monster, int slot, string path)
    {
        var file = _fileProvider.GetFileInfo(path);
        if (!file.Exists) return;

        var lines = new List<string>();
        try
        {
            await using var fs = file.CreateReadStream();
            using var sr = new StreamReader(fs);
            while (await sr.ReadLineAsync() is { } line) lines.Add(line);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "The motion {Path} of the skill of monster {Monster} cannot be read: the skill takes its fallback time", path, monster);
            return;
        }

        if (Skills.MotionEvents.FirstBlowSeconds(lines) is { } seconds) _blows.TryAdd((monster, slot), TimeSpan.FromSeconds(Math.Min(seconds, 3600))); // an absurd time would throw here; the caster bounds it to 10 s anyway
    }

    /// <summary>
    /// Get animation for specific entity type id
    /// </summary>
    /// <param name="id">Player Class or Monster ID</param>
    /// <param name="type">The main animation type</param>
    /// <param name="subType">The sub animation type</param>
    /// <returns>The animation or null if the animation doesn't exists</returns>
    public Animation? GetAnimation(uint id, AnimationType type, AnimationSubType subType)
    {
        if (_animations.TryGetValue(id, out var value) &&
            value.TryGetValue(type, out var val) &&
            val.TryGetValue(subType, out var output))
        {
            return output;
        }

        return null;
    }

    /// <summary>
    /// Load and parse the given animation
    /// </summary>
    /// <param name="id">The entity id (character type or monster id)</param>
    /// <param name="type">The main animation type</param>
    /// <param name="subType">The sub animation type</param>
    /// <param name="path">The path to the msa file</param>
    /// <returns>True if the animation was loaded successfully</returns>
    private async Task<bool> LoadAnimationAsync(uint id, AnimationType type, AnimationSubType subType, string path)
    {
        var file = _fileProvider.GetFileInfo(path);
        if (!file.Exists) return false;

        _logger.LogDebug("Loading animation file {Path} ({Id} {Type} {SubType})", path, id, type, subType);

        var msa = await _structuredFileProvider.GetAsync(path);

        var scriptType = msa.GetValue("ScriptType");
        if (scriptType != "MotionData")
        {
            _logger.LogWarning(
                "Invalid msa file found under {Path}. Expected ScriptType 'MotionData' but got '{ScriptType}'",
                path, scriptType);
            return false;
        }

        var duration = msa.GetFloatValue("MotionDuration");
        if (duration is null)
        {
            _withoutSpeed++;
            _logger.LogDebug("Missing MotionDuration in msa file {Path}", path);
            return false;
        }

        var accuX = msa.GetFloatValue("Accumulation", 0);
        var accuY = msa.GetFloatValue("Accumulation", 1);
        var accuZ = msa.GetFloatValue("Accumulation", 2);
        if (accuX is null || accuY is null || accuZ is null)
        {
            _withoutSpeed++;
            _logger.LogDebug("Invalid Accumulation found in msa file {Path}", path);
            return false;
        }

        // the speed is -Y / duration (Entity.Goto): zero, backwards or not a number moves nothing right
        var speed = -accuY.Value / duration.Value;
        if (!float.IsFinite(speed) || speed <= 0)
        {
            _withoutSpeed++;
            _logger.LogDebug("No forward speed in msa file {Path} (Accumulation Y {Y}, MotionDuration {Duration})",
                path, accuY.Value, duration.Value);
        }

        var animation = new Animation(duration.Value, accuX.Value, accuY.Value, accuZ.Value);
        PutAnimation(id, type, subType, animation);

        return true;
    }

    private void PutAnimation(uint id, AnimationType type, AnimationSubType subType, Animation animation)
    {
        if (!_animations.ContainsKey(id))
            _animations[id] = new Dictionary<AnimationType, Dictionary<AnimationSubType, Animation>>();
        if (!_animations[id].ContainsKey(type))
            _animations[id][type] = new Dictionary<AnimationSubType, Animation>();

        _animations[id][type][subType] = animation;
    }
}