using System.Collections.Immutable;
using Pallasite.API.Core.Models;

namespace Pallasite.API;

public interface IMonsterManager
{
    /// <summary>
    /// Try to load mob_proto file
    /// </summary>
    Task LoadAsync(CancellationToken token = default);

    MonsterData? GetMonster(uint id);
    ImmutableArray<MonsterData> GetMonsters();
}
