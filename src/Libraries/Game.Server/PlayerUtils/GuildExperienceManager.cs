using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Guild;

namespace Pallasite.Game.PlayerUtils;

public class GuildExperienceManager : IGuildExperienceManager, ILoadable
{
    private readonly ILogger<GuildExperienceManager> _logger;
    private readonly IFileProvider _files;
    private readonly List<uint> _experienceTable = [];

    public byte MaxLevel => (byte) _experienceTable.Count;

    public GuildExperienceManager(ILogger<GuildExperienceManager> logger, IFileProvider files)
    {
        _logger = logger;
        _files = files;
    }

    public uint GetNeededExperience(byte level)
    {
        return level > MaxLevel
            ? 0
            : _experienceTable[level - 1];
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        _logger.LogInformation("Loading exp_guild.csv");
        _experienceTable.Clear();
        var file = _files.GetFileInfo("exp_guild.csv");
        if (!file.Exists)
        {
            _logger.LogWarning("No guild experience table (exp_guild.csv): guilds cannot go up a level");
            return;
        }

        const char DELIMITER = ';';
        await using var stream = file.CreateReadStream();
        using var reader = new StreamReader(stream);
        for (var i = 0; await reader.ReadLineAsync(token) is { } line; i++)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                break;
            }

            var parts = line.Split(DELIMITER);

            if (!uint.TryParse(parts[0], out var experience))
            {
                _logger.LogError("Failed to parse experience table!. Invalid value on line {Line}: {Value}", i + 1,
                    parts[0]);
                _experienceTable.Clear();
                return;
            }

            // a second column (the number of members, in older files) is not read: the limit is GuildConstants.MaxMembers
            _experienceTable.Add(experience);
        }
    }
}
