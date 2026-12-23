#pragma warning disable CA1819, CA1849, CA1062, CA2000, VSTHRD002, VSTHRD103 // test doubles: arrays as properties, small synchronous work, a listener that lives with the test
using System.Net;
using Pallasite.Release;

namespace Release.Tests;

/// <summary>A release read from folders (the manifest from the first; packs and indexes from the first that has them) with faults a test can switch on</summary>
public sealed class DirectorySource(params string[] folders) : IReleaseSource
{
    public long BodyBytes { get; private set; }

    /// <summary>The next range stream fails with an I/O error after this many body bytes in all; then it is off (one cut). -1 is off</summary>
    public long CutAfter { get; set; } = -1;

    public bool CorruptPacks { get; set; }

    /// <summary>Range answers that end this many bytes early (a pack that is shorter than the index says)</summary>
    public int ShortBy { get; set; }

    /// <summary>Range answers that carry this many bytes more than were asked for</summary>
    public int ExtraBytes { get; set; }
    public byte[]? ManifestOverride { get; set; }

    private string Find(string name) =>
        (name.StartsWith("manifest", StringComparison.Ordinal) ? folders.Take(1) : folders).Select(f => Path.Combine(f, name.Replace('/', Path.DirectorySeparatorChar))).FirstOrDefault(File.Exists)
        ?? throw new HttpRequestException(name + ": HTTP 404", null, HttpStatusCode.NotFound);

    public Task<byte[]> GetAsync(string name, long maxBytes, CancellationToken cancellationToken = default)
    {
        var bytes = name == "manifest.json" && ManifestOverride is not null ? ManifestOverride : File.ReadAllBytes(Find(name));
        if (bytes.Length > maxBytes) throw new ReleaseFormatException(name + ": too large");
        return Task.FromResult(bytes);
    }

    public Task<Stream> OpenRangeAsync(string name, long first, long last, CancellationToken cancellationToken = default)
    {
        var bytes = new byte[last - first + 1];
        using (var file = File.OpenRead(Find(name)))
        {
            file.Seek(first, SeekOrigin.Begin);
            file.ReadExactly(bytes);
        }

        if (ShortBy > 0) bytes = bytes[..Math.Max(0, bytes.Length - ShortBy)];
        if (ExtraBytes > 0) bytes = [.. bytes, .. new byte[ExtraBytes]];

        if (CorruptPacks && bytes.Length > 100) bytes[100] ^= 0xFF;
        return Task.FromResult<Stream>(new CuttingStream(this, bytes));
    }

    private sealed class CuttingStream(DirectorySource owner, byte[] bytes) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => bytes.Length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = Math.Min(Math.Min(count, bytes.Length - _position), 16 * 1024);
            if (owner.CutAfter >= 0 && owner.BodyBytes + n > owner.CutAfter)
            {
                owner.CutAfter = -1;
                throw new IOException("The connection was cut");
            }

            Array.Copy(bytes, _position, buffer, offset, n);
            _position += n;
            owner.BodyBytes += n;
            return n;
        }
    }
}

/// <summary>Static files over HTTP on 127.0.0.1 with Range, to try <see cref="HttpReleaseSource"/> for real</summary>
public sealed class LoopbackServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly string _folder;
    private readonly Task _loop;

    public Uri Address { get; }
    public string? RedirectManifestTo { get; set; }

    /// <summary>Answers every range with a Content-Range that is shifted by one byte</summary>
    public bool WrongContentRange { get; set; }

    /// <summary>Answers with the headers and one byte of the body, then nothing for 5 s: a server that drips</summary>
    public bool Drip { get; set; }

    public LoopbackServer(string folder)
    {
        _folder = folder;
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Address = new Uri($"http://127.0.0.1:{port}/");
        _listener.Prefixes.Add(Address.ToString());
        _listener.Start();
        _loop = Task.Run(async () =>
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                _ = Task.Run(() => Handle(context));
            }
        });
    }

    private void Handle(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            var path = context.Request.Url!.AbsolutePath[1..];
            if (path == "manifest.json" && RedirectManifestTo is not null)
            {
                response.StatusCode = 302;
                response.RedirectLocation = RedirectManifestTo;
                response.Close();
                return;
            }

            var file = Path.Combine(_folder, path.Replace('/', Path.DirectorySeparatorChar));
            if (path.Contains("..", StringComparison.Ordinal) || !File.Exists(file))
            {
                response.StatusCode = 404;
                response.Close();
                return;
            }

            var bytes = File.ReadAllBytes(file);
            var (from, to) = (0L, bytes.LongLength - 1);
            if (context.Request.Headers["Range"] is { } range)
            {
                var parts = range["bytes=".Length..].Split('-');
                (from, to) = (long.Parse(parts[0]), long.Parse(parts[1]));
                response.StatusCode = 206;
                response.AddHeader("Content-Range", WrongContentRange ? $"bytes {from + 1}-{to + 1}/{bytes.Length}" : $"bytes {from}-{to}/{bytes.Length}");
            }

            response.ContentLength64 = to - from + 1;
            if (Drip)
            {
                response.OutputStream.Write(bytes, (int)from, 1);
                response.OutputStream.Flush();
                Thread.Sleep(5000);
                response.Abort();
                return;
            }

            response.OutputStream.Write(bytes, (int)from, (int)(to - from + 1));
            response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException)
        {
            // the client went away
        }
    }

    public void Dispose()
    {
        _listener.Close();
        _loop.Wait(2000);
    }
}

public sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
