using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PlayerUtils;

public class JobManager : IJobManager
{
    private readonly List<Job> _jobs = new();

    public JobManager(ILogger<JobManager> logger, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var jobs = configuration.GetSection("job").GetSettings<Job[]>();

        if (jobs is null || jobs.Length == 0)
        {
            logger.LogWarning("No jobs found. This may cause issues later on");
            return;
        }

        // One entry per job without gender, indexed by EPlayerClass
        var jobCount = Enum.GetValues<EPlayerClass>().Length;
        if (jobs.Length != (int)EPlayerClass.LYCAN && jobs.Length != jobCount)
        {
            throw new InvalidOperationException(
                $"Configuration section 'job' has {jobs.Length} entries, expected {(int)EPlayerClass.LYCAN} or {jobCount} " +
                "(warrior, ninja, sura, shaman and, last, lycan; both genders share one entry)");
        }

        _jobs.AddRange(jobs);
        // a list of the four classes only: the Lycan's entry is the built-in one, so that a character of his that exists (made
        // while the option was on) never finds no job
        if (_jobs.Count == (int)EPlayerClass.LYCAN)
        {
            _jobs.Add(new ConfigurationBuilder().AddPallasiteDefaults().Build().GetSection($"job:{(int)EPlayerClass.LYCAN}").Get<Job>()!);
        }
    }

    public Job Get(EPlayerClassGendered playerClass)
    {
        var job = (int)playerClass.GetClass();
        if (job >= _jobs.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(playerClass),
                $"No job configured for player class {playerClass}");
        }

        return _jobs[job];
    }
}