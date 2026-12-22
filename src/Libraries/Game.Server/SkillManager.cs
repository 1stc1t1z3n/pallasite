using System.Collections.Immutable;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Services;

namespace Pallasite.Game;

/// <summary>
/// Manage all static data related to skills
/// </summary>
public class SkillManager : ISkillManager, ILoadable
{
    private readonly IParserService _parserService;
    private ImmutableArray<SkillData> _skills = ImmutableArray<SkillData>.Empty;

    /// <summary>All of them, for the tools</summary>
    internal ImmutableArray<SkillData> Skills => _skills;

    public SkillManager(IParserService parserService)
    {
        _parserService = parserService;
    }

    public SkillData? GetSkill(ESkill id)
    {
        // a loop, not FirstOrDefault: the lambda would allocate on every hit of every skill
        foreach (var skill in _skills)
        {
            if (skill.Id == id && skill.Number <= byte.MaxValue) return skill;
        }

        return null;
    }

    public SkillData? GetMonsterSkill(int number)
    {
        foreach (var skill in _skills)
        {
            if (skill.Number == number && skill.Number > byte.MaxValue) return skill;
        }

        return null;
    }

    public SkillData? GetSkillByName(ReadOnlySpan<char> name)
    {
        foreach (var dataSkill in _skills)
        {
            if (name.Equals(dataSkill.Name, StringComparison.InvariantCulture))
            {
                return dataSkill;
            }
        }

        return null;
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        if (_skills.Length > 0)
        {
            return;
        }

        _skills = await _parserService.GetSkillsAsync("skilltable.txt", token);
    }

    public Task ReloadAsync(CancellationToken token = default)
    {
        _skills = _skills.Clear();
        return LoadAsync(token);
    }
}
