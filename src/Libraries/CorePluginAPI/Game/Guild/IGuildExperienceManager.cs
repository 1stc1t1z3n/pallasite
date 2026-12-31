namespace Pallasite.API;

public interface IGuildExperienceManager
{
    byte MaxLevel { get; }
    uint GetNeededExperience(byte level);
    Task LoadAsync(CancellationToken token = default);
}