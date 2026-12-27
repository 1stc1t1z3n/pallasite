using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The honest pace of a blow of each race and weapon, in ms, read at the start from the players' motions in the game data: the average of the
/// DirectInputTime of the first three combo blows (combo_01 to combo_03; the bow's one attack), × 1000 and truncated, a motion that is missing, or has none or 0, counting 1000;
/// and the same in the saddle (the folders named horse_ and the weapon's). The budget of swings (<see cref="PlayerEntity.HitBudgetSize"/>) is filled by it
/// </summary>
internal sealed class ComboSpeeds : ILoadable
{
    /// <summary>What every race and weapon has when the data has no combo motions at all: the fastest step known (a ninja's dagger), so no honest player is refused for the lack of it</summary>
    internal const int Unloaded = 400;

    private const int Races = 8; // EPlayerClassGendered, in the original's race order
    private const int Weapons = 6; // SWORD, DAGGER, BOW, TWO_HANDED, BELL, FAN: the motions the original loads

    private static readonly string[] RaceFolders =
    [
        "pc/warrior", "pc/assassin", "pc/sura", "pc/shaman", "pc2/warrior", "pc2/assassin", "pc2/sura", "pc2/shaman",
    ];

    private static readonly string[] WeaponFolders =
        ["onehand_sword", "dualhand_sword", "bow", "twohand_sword", "bell", "fan"];

    /// <summary>The chains measured for the Combo's levels 0, 1 and 2. No public source: our choice of the chains to measure</summary>
    private static readonly int[][] Chains = [[1, 2, 3, 4], [1, 2, 3, 5, 7], [1, 2, 3, 5, 6, 4]];

    private static readonly int[] DaggerLastChain = [1, 2, 3, 5, 6, 8]; // level 2 with daggers may end on 8

    private static readonly int[] FirstThree = [1, 2, 3];

    private readonly IFileProvider _files;
    private readonly IStructuredFileProvider _structuredFiles;
    private readonly ILogger<ComboSpeeds> _logger;
    private readonly int[] _honest = new int[Races * Weapons], _honestRiding = new int[Races * Weapons]; // 0: the data has none
    private readonly int[] _chain = new int[Races * Weapons * 3]; // on foot, one for each level of the Combo

    public ComboSpeeds(IFileProvider files, IStructuredFileProvider structuredFiles, ILogger<ComboSpeeds> logger)
    {
        _files = files;
        _structuredFiles = structuredFiles;
        _logger = logger;
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        var honest = new int[Races * Weapons];
        var honestRiding = new int[Races * Weapons];
        var chain = new int[Races * Weapons * 3];
        var found = 0;
        for (var race = 0; race < Races; race++)
        {
            for (var weapon = 0; weapon < Weapons; weapon++)
            {
                var bow = weapon == (int)EWeaponType.BOW;
                var (foot, footFound) = await AverageAsync(RaceFolders[race], WeaponFolders[weapon], bow, "", FirstThree);
                var (saddle, _) = await AverageAsync(RaceFolders[race], WeaponFolders[weapon], bow, "horse_", FirstThree);
                for (var level = 0; level < Chains.Length && !bow; level++)
                {
                    (chain[(race * Weapons + weapon) * 3 + level], _) = await AverageAsync(RaceFolders[race], WeaponFolders[weapon], bow, "", Chains[level]);
                }

                if (weapon == (int)EWeaponType.DAGGER && _files.GetFileInfo($"{RaceFolders[race]}/{WeaponFolders[weapon]}/combo_08.msa").Exists)
                {
                    var (other, _) = await AverageAsync(RaceFolders[race], WeaponFolders[weapon], bow, "", DaggerLastChain);
                    ref var level2 = ref chain[(race * Weapons + weapon) * 3 + 2];
                    if (other < level2 || level2 == 0) level2 = other;
                }

                honest[race * Weapons + weapon] = foot;
                honestRiding[race * Weapons + weapon] = saddle;
                found += footFound;
            }
        }

        if (found == 0)
        {
            _logger.LogWarning("No combo motions (pc/<race>/<weapon>/combo_XX.msa) in the game data: the budget of swings counts {Unloaded} ms a blow for every race and weapon", Unloaded);
            return;
        }

        honest.CopyTo(_honest, 0);
        honestRiding.CopyTo(_honestRiding, 0);
        chain.CopyTo(_chain, 0);
        _logger.LogInformation("Loaded the combo speeds from {Count} motions", found);
    }

    /// <summary>The average of these blows of a folder (0 when it has none of them) and how many motions it has</summary>
    private async Task<(int Average, int Found)> AverageAsync(string race, string weapon, bool bow, string prefix, int[] blows)
    {
        var times = new List<int>(blows.Length);
        foreach (var combo in blows)
        {
            var path = bow ? $"{race}/{prefix}bow/attack.msa" : $"{race}/{prefix}{weapon}/combo_{combo:00}.msa";
            if (!_files.GetFileInfo(path).Exists) continue;

            var seconds = (await _structuredFiles.GetAsync(path)).GetFloatValue("DirectInputTime");
            // the original's (int)(strtof(value) * 1000.0): a float, truncated
            var ms = seconds is null ? 0 : (int)(seconds.Value * 1000.0);
            times.Add(ms <= 0 ? 1000 : ms);
        }

        return (times.Count == 0 ? 0 : (int)times.Average(), times.Count);
    }

    /// <summary>
    /// The honest time of one blow at attack speed 100, in ms: the average of the first three blows of the race and weapon (the saddle's
    /// own where the data has them); <see cref="Unloaded"/> without data. A bow's one shot counts as it is. A two-handed sword has its own motions.
    /// On foot, the average of the chain of the Combo level where that is faster than the first three
    /// </summary>
    public int HonestStep(EPlayerClassGendered race, EWeaponType weapon, bool riding = false, int comboLevel = 0)
    {
        var row = (int)race;
        var column = (int)weapon;
        if ((uint)row >= Races || (uint)column >= Weapons) return 1000;
        var step = riding ? _honestRiding[row * Weapons + column] : 0;
        if (step <= 0) step = _honest[row * Weapons + column];
        if (!riding)
        {
            var chain = _chain[(row * Weapons + column) * 3 + Math.Clamp(comboLevel, 0, Chains.Length - 1)];
            if (chain > 0 && chain < step) step = chain;
        }

        return step > 0 ? step : Unloaded; // no data: the fastest known, so no honest player is refused for the lack of it
    }
}
