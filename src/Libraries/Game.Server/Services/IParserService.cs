using System.Collections.Immutable;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Game.Drops;
using Pallasite.Game.World;

namespace Pallasite.Game.Services;

public interface IParserService
{
    SpawnPoint? GetSpawnFromLine(string line);

    Task<ImmutableArray<CommonDropEntry>> GetCommonDropsAsync(TextReader sr,
        CancellationToken cancellationToken = default);

    Task<ImmutableArray<SkillData>> GetSkillsAsync(string path, CancellationToken token = default);

    Task<ImmutableArray<ParserService.DataFileGroup>> ParseFileGroupsAsync(StreamReader sr,
        CancellationToken token = default);

    MonsterDropContainer? ParseMobGroup(ParserService.DataFileGroup group, IItemManager itemManager);
}