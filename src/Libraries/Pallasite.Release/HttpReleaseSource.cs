using System.Net;
using System.Net.Http.Headers;

namespace Pallasite.Release;

/// <summary>
/// A release over HTTP: <c>Range</c> requests, no redirects (a mirror cannot send the patcher somewhere else), no proxy and no automatic
/// decompression (the bytes are the bytes). The base address must be HTTPS; plain HTTP is accepted only for a loopback address, for tests and
/// local servers. Trust does not rest on the channel (ADR-006): HTTPS keeps the downloads private, the signature and the hashes keep them honest.
/// </summary>
public sealed class HttpReleaseSource : IReleaseSource, IDisposable
{
    private readonly HttpClient _http;
    private readonly Uri _base;

    public HttpReleaseSource(Uri baseAddress, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        if (!baseAddress.IsAbsoluteUri || !(baseAddress.Scheme == Uri.UriSchemeHttps || (baseAddress.Scheme == Uri.UriSchemeHttp && baseAddress.IsLoopback)))
            throw new ArgumentException("The address must be https (http only for a loopback address)", nameof(baseAddress));
        _base = baseAddress.AbsoluteUri.EndsWith('/') ? baseAddress : new Uri(baseAddress.AbsoluteUri + "/");
#pragma warning disable CA2000 // the client owns the handler and disposes it
        _http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.None })
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(60),
        };
#pragma warning restore CA2000
    }

    public async Task<byte[]> GetAsync(string name, long maxBytes, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(new Uri(_base, name), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException($"{name}: HTTP {(int)response.StatusCode}", null, response.StatusCode);
        if (response.Content.Headers.ContentLength > maxBytes) throw new ReleaseFormatException(name + ": too large");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var all = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await all.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            if (all.Length > maxBytes) throw new ReleaseFormatException(name + ": too large");
        }

        return all.ToArray();
    }

    public async Task<Stream> OpenRangeAsync(string name, long first, long last, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_base, name)) { Headers = { Range = new RangeHeaderValue(first, last) } };
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        try
        {
            // a 200 would be the whole file: not what was asked for
            if (response.StatusCode != HttpStatusCode.PartialContent) throw new HttpRequestException($"{name}: HTTP {(int)response.StatusCode}", null, response.StatusCode);
            if (response.Content.Headers.ContentLength != last - first + 1) throw new HttpRequestException(name + ": wrong length");
            // the answer must say it is these bytes of a file that reaches at least as far: a range past the end of the pack is refused
            if (response.Content.Headers.ContentRange is not { Unit: "bytes", From: { } from, To: { } to, Length: { } length } || from != first || to != last || length <= last)
                throw new HttpRequestException(name + ": the range answered is not the range asked for");
            return new ResponseStream(response, await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false));
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public void Dispose() => _http.Dispose();

    private sealed class ResponseStream(HttpResponseMessage response, Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
