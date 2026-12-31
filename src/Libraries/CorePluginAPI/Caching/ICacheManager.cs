namespace Pallasite.API;

public interface ICacheManager : IRedisStore
{
    public IRedisStore Shared { get; }
    public IRedisStore Server { get; }
}
