namespace Pallasite.Release;

/// <summary>Where a release is read from: static files, behind HTTPS in practice. Names are relative (<c>manifest.json</c>, <c>packs/&lt;name&gt;.pack</c>)</summary>
public interface IReleaseSource
{
    /// <summary>A whole file, at most <paramref name="maxBytes"/> long (longer is an error, not a truncation)</summary>
    Task<byte[]> GetAsync(string name, long maxBytes, CancellationToken cancellationToken = default);

    /// <summary>The bytes <paramref name="first"/> to <paramref name="last"/> (inclusive) of a file, exactly that many</summary>
    Task<Stream> OpenRangeAsync(string name, long first, long last, CancellationToken cancellationToken = default);
}
