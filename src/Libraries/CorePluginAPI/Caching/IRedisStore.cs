namespace Pallasite.API;

public interface IRedisStore
{
    IRedisListWrapper<T> CreateList<T>(string name);
    ValueTask<long> DelAsync(string key);
    ValueTask<string> SetAsync(string key, object item);

    /// <summary>SET with its TTL in one command: a key never outlives a crash between the SET and the EXPIRE</summary>
    ValueTask<string> SetAsync(string key, object item, TimeSpan expiry);

    /// <summary>SET only while the key does not exist, with its TTL, in one step (a lock): true if it was set</summary>
    ValueTask<bool> SetIfAbsentAsync(string key, object item, TimeSpan expiry);
    ValueTask<T> GetAsync<T>(string key);
    ValueTask<long> ExistsAsync(string key);

    /// <summary>What is left of the life of the key; null when it has none, is not there, or the store does not say</summary>
    ValueTask<TimeSpan?> TimeToLiveAsync(string key) => ValueTask.FromResult<TimeSpan?>(null);
    ValueTask<long> ExpireAsync(string key, TimeSpan seconds);
    ValueTask<bool> PingAsync();
    ValueTask<long> PublishAsync(string key, object obj);
    IRedisSubscriber Subscribe();
    ValueTask<string[]> KeysAsync(string key);
    ValueTask<long> PersistAsync(string key);
    ValueTask<string> FlushAllAsync();
    ValueTask DelAllAsync(string pattern);
    ValueTask<long> IncrAsync(string key);

    /// <summary>INCR, and the TTL set to <paramref name="expiry"/> again, in one step: a counter never outlives a
    /// crash between the INCR and the EXPIRE. The new value. Not a limit per hour or per day by itself: in steady use the
    /// key never expires (Core's CountWindow is)</summary>
    ValueTask<long> IncrAsync(string key, TimeSpan expiry);

    /// <summary>EXPIRE only while the key holds <paramref name="value"/> (compared as SetAsync stores it), in one
    /// step: 1 if it was set</summary>
    ValueTask<long> ExpireIfEqualsAsync(string key, object value, TimeSpan expiry);

    /// <summary>In one step: the key holds <paramref name="value"/> (compared as SetAsync stores it): its expiry is renewed, 1; the key is gone:
    /// it is set to <paramref name="value"/> with that expiry, 2; it holds another value: nothing changes, 0. Only when the answer is not 0,
    /// <paramref name="dependentKey"/> gets the same treatment with <paramref name="dependentValue"/> (a dependent key that holds another value is left alone)</summary>
    ValueTask<long> RenewOrRestoreAsync(string key, object value, TimeSpan expiry, string dependentKey, object dependentValue);

    /// <summary>DEL only while the key holds <paramref name="value"/> (compared as SetAsync stores it), in one
    /// step: 1 if it was deleted</summary>
    ValueTask<long> DelIfEqualsAsync(string key, object value);

    /// <summary>In one step, only while <paramref name="key"/> holds <paramref name="value"/>: deletes it, and
    /// <paramref name="dependentKey"/> too if it holds <paramref name="dependentValue"/>. 0 if the first did not
    /// match, 1 if only it was deleted, 2 if both were</summary>
    ValueTask<long> DelIfEqualsAsync(string key, object value, string dependentKey, object dependentValue);
}