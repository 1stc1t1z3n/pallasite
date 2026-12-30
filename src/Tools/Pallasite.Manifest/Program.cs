using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;
using System.Text.Json;
using Pallasite.Networking.Cipher;
using Pallasite.Networking.Manifest;
using Pallasite.Release;

namespace Pallasite.ManifestTool;

public static class Program
{
    private const string Usage = """
        pallasite-manifest keygen <private-file> <public-file>
        pallasite-manifest pubkey <private-key-file>        (prints the "keys" entry for realms.json)
        pallasite-manifest channels <realms.json> --realm <id> --settings <appsettings.json> [--out realms.json]   (writes the channels of Game:Channels in the realm)
        pallasite-manifest create <folder> --version N --valid-days D --out manifest.json [--realms realms.json] [--next-key public-file]   (--valid-days up to 14)
        pallasite-manifest pack <folder> --out <release-folder> --version N --valid-days D [--previous <release-folder>] [--average 65536] [--issued-at <ISO date>] [--realms realms.json] [--next-key public-file]
        pallasite-manifest sign <manifest> --key <private-file> [--out manifest.json.sig]
        pallasite-manifest verify <manifest> --key <public-file> [--key <public-file>] [--sig file] [--folder dir] [--last-seen N]
        """;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Runs one command; 0 is success. The private key is only ever read from, or written to, the file named; never printed</summary>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        try
        {
            if (args.Length == 0) throw new ArgumentException("No command");
            var (positional, options) = Parse(args[1..]);
            switch (args[0])
            {
                case "keygen": return KeyGen(positional, output);
                case "pubkey": return PubKey(positional, output);
                case "channels": return Channels(positional, options, output);
                case "pack": return Pack(positional, options, output);
                case "create": return Create(positional, options, output, error);
                case "sign": return Sign(positional, options, output);
                case "verify": return Verify(positional, options, output, error);
                default: throw new ArgumentException("Unknown command " + args[0]);
            }
        }
        catch (Exception e) when (e is ArgumentException or IOException or JsonException or InvalidDataException or InvalidOperationException or CryptographicException
                                      or FormatException or OverflowException or UnauthorizedAccessException)
        {
            error.WriteLine(e.Message);
            error.WriteLine(Usage);
            return 2;
        }
    }

    private static (List<string> Positional, Dictionary<string, List<string>> Options) Parse(string[] args)
    {
        var positional = new List<string>();
        var options = new Dictionary<string, List<string>>();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) positional.Add(args[i]);
            else if (i + 1 < args.Length)
            {
                var name = args[i][2..];
                if (!options.TryGetValue(name, out var values)) options[name] = values = [];
                values.Add(args[++i]);
            }
            else throw new ArgumentException("Missing value for " + args[i]);
        }

        return (positional, options);
    }

    private static string One(Dictionary<string, List<string>> o, string name) =>
        o.TryGetValue(name, out var v) && v.Count == 1 ? v[0] : throw new ArgumentException($"--{name} is needed, once");

    private static int KeyGen(List<string> p, TextWriter output)
    {
        if (p.Count != 2) throw new ArgumentException("keygen needs the two files");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        // both with CreateNew: never over an existing file. The public one goes first; if the private one then fails, it is removed
        // (nothing is left half done without it being said)
        using (var f = new FileStream(p[1], FileMode.CreateNew, FileAccess.Write))
        using (var w = new StreamWriter(f, System.Text.Encoding.ASCII))
        {
            w.Write(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        }

        try
        {
            var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using var f = new FileStream(p[0], fileOptions);
            using var w = new StreamWriter(f);
            w.Write(key.ExportPkcs8PrivateKeyPem());
        }
        catch
        {
            File.Delete(p[1]);
            throw;
        }

        output.WriteLine("fingerprint " + Convert.ToHexStringLower(CipherSigning.KeyFingerprint(key)));
        return 0;
    }

    private static int PubKey(List<string> p, TextWriter output)
    {
        if (p.Count != 1) throw new ArgumentException("pubkey needs the private key file");
        using var key = LoadPrivateKey(p[0]);
        output.WriteLine(JsonSerializer.Serialize(ManifestKey.For(key), Web));
        return 0;
    }

    /// <summary>
    /// The channels of one realm of <c>realms.json</c>, from the list the game servers of that realm read, so that it is written once. The first
    /// channel is where <c>game</c> points. With no list, or with one channel, the realm has no <c>channels</c>
    /// </summary>
    private static int Channels(List<string> p, Dictionary<string, List<string>> o, TextWriter output)
    {
        if (p.Count != 1) throw new ArgumentException("channels needs the realms file");
        var realms = JsonSerializer.Deserialize<List<ManifestRealm>>(File.ReadAllBytes(p[0]), Web) ?? throw new ArgumentException("Empty realms file");
        var id = One(o, "realm");
        var at = realms.FindIndex(r => r?.Id == id);
        if (at < 0) throw new ArgumentException($"{p[0]} has no realm '{id}'");
        // as the server reads it, with the owner's appsettings.local.json beside the file
        var file = Path.GetFullPath(One(o, "settings"));
        var settings = new ConfigurationBuilder().AddJsonFile(file).AddJsonFile(Path.Combine(Path.GetDirectoryName(file)!, "appsettings.local.json"), optional: true).Build();
        var list = settings.GetSection("Game:Channels").Get<List<ChannelLine>>() ?? [];
        var channels = new List<ManifestChannel>();
        foreach (var c in list)
        {
            if (string.IsNullOrWhiteSpace(c.Host) || c.Port is < 1 or > 65535)
                throw new ArgumentException($"Game:Channels: the channel {c.Id} needs a Host and a Port that the clients reach");
            channels.Add(new ManifestChannel(c.Id, c.Name ?? "", $"{c.Host}:{c.Port}"));
        }

        if (!ManifestSigning.ValidChannels(channels) && channels.Count > 0)
            throw new ArgumentException($"Game:Channels: ids are 1 to {ManifestSigning.MaxChannels} and not repeated, names are 1 to 32 characters");
        var game = realms[at].Game;
        realms[at] = realms[at] with
        {
            Channels = channels.Count > 1 ? channels : null,
            Game = channels.Count > 0 ? game with { Address = channels[0].Address } : game,
        };
        File.WriteAllBytes(o.ContainsKey("out") ? One(o, "out") : p[0], JsonSerializer.SerializeToUtf8Bytes(realms, Written));
        output.WriteLine($"{id}: {Math.Max(1, channels.Count)} channel(s), game at {realms[at].Game.Address}");
        return 0;
    }

    private static readonly JsonSerializerOptions Written = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private sealed class ChannelLine
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Host { get; set; }
        public int Port { get; set; }
    }

    private static ECDsa LoadPrivateKey(string file)
    {
        var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(File.ReadAllText(file));
            if (!ManifestSigning.IsP256(key)) throw new ArgumentException("The key is not ECDSA P-256");
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private static int Create(List<string> p, Dictionary<string, List<string>> o, TextWriter output, TextWriter error)
    {
        if (p.Count != 1) throw new ArgumentException("create needs the folder");
        var root = Path.GetFullPath(p[0]);
        var outFile = Path.GetFullPath(One(o, "out"));
        if (!long.TryParse(One(o, "version"), System.Globalization.CultureInfo.InvariantCulture, out var version) || version < 1)
            throw new ArgumentException("--version must be a whole number from 1");
        if (!double.TryParse(One(o, "valid-days"), System.Globalization.CultureInfo.InvariantCulture, out var days) ||
            !(days > 0 && days <= ManifestSigning.MaxValidity.TotalDays))
            throw new ArgumentException($"--valid-days must be above 0 and up to {ManifestSigning.MaxValidity.TotalDays}");
        // a version that does not go up is only a warning: the same manifest may be made again
        if (File.Exists(outFile) && TryReadVersion(outFile) is { } previous && version <= previous)
            error.WriteLine($"Warning: version {version} is not above the {previous} of the manifest that is there; clients refuse an older one");
        var files = new List<ManifestFile>();
        foreach (var file in Directory.EnumerateFiles(root, "*", new EnumerationOptions
                 {
                     RecurseSubdirectories = true, AttributesToSkip = 0, ReturnSpecialDirectories = false,
                 }).Order(StringComparer.Ordinal))
        {
            // a link would make the manifest describe something that is not in the folder
            if (HasReparsePoint(file, root)) throw new ArgumentException("A link is not allowed in the folder: " + Path.GetRelativePath(root, file));
            if (Path.GetFullPath(file) == outFile || Path.GetFullPath(file) == outFile + ".sig") continue;
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (!ManifestPath.IsSafe(relative)) throw new ArgumentException("Path not allowed in a manifest: " + relative);
            var bytes = File.ReadAllBytes(file);
            files.Add(new ManifestFile(relative, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length));
        }

        // one file on Windows, two on Linux: such a manifest could not be installed everywhere
        ReleasePacker.RefuseCaseCollisions(files.Select(f => f.Path));
        var realms = o.ContainsKey("realms")
            ? JsonSerializer.Deserialize<List<ManifestRealm>>(File.ReadAllBytes(One(o, "realms")), Web)
              ?? throw new ArgumentException("Empty realms file")
            : [];
        var now = DateTimeOffset.UtcNow;
        var manifest = new ReleaseManifest(ReleaseManifest.CurrentFormat, version, now, now.AddDays(days), files, realms,
            o.ContainsKey("next-key") ? File.ReadAllText(One(o, "next-key")).Trim() : null);
        File.WriteAllBytes(outFile, ManifestSigning.Serialize(manifest));
        output.WriteLine($"{files.Count} files, version {manifest.Version}, valid until {manifest.ExpiresAt:O}");
        return 0;
    }

    private static int Pack(List<string> p, Dictionary<string, List<string>> o, TextWriter output)
    {
        if (p.Count != 1) throw new ArgumentException("pack needs the folder");
        if (!long.TryParse(One(o, "version"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var version) || version < 1)
            throw new ArgumentException("--version must be a whole number from 1");
        if (!double.TryParse(One(o, "valid-days"), System.Globalization.CultureInfo.InvariantCulture, out var days) || !(days > 0 && days <= ManifestSigning.MaxValidity.TotalDays))
            throw new ArgumentException($"--valid-days must be above 0 and up to {ManifestSigning.MaxValidity.TotalDays}");
        var average = o.ContainsKey("average") ? int.Parse(One(o, "average"), System.Globalization.CultureInfo.InvariantCulture) : 64 * 1024;
        DateTimeOffset? issued = o.ContainsKey("issued-at")
            ? DateTimeOffset.Parse(One(o, "issued-at"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal)
            : null;
        var realms = o.ContainsKey("realms")
            ? JsonSerializer.Deserialize<List<ManifestRealm>>(File.ReadAllBytes(One(o, "realms")), Web) ?? throw new ArgumentException("Empty realms file")
            : [];
        var nextKey = o.ContainsKey("next-key") ? File.ReadAllText(One(o, "next-key")).Trim() : null;
        var previous = o.ContainsKey("previous") ? One(o, "previous") : null;
        var r = ReleasePacker.Pack(p[0], One(o, "out"),
            new PackOptions(version, TimeSpan.FromDays(days), average, issued, realms, nextKey), previous);
        output.WriteLine($"{r.Files} files, {r.Chunks} chunks ({r.NewChunks} new) in {r.NewPacks} new packs, {r.NewPackBytes} bytes of packs, index {r.IndexBytes} bytes. " +
                         "Now sign manifest.json with `sign`, then upload packs, index, manifest.json and manifest.json.sig, in that order");
        return 0;
    }

    private static long? TryReadVersion(string file)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            return doc.RootElement.TryGetProperty("version", out var v) && v.TryGetInt64(out var n) ? n : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool HasReparsePoint(string file, string root)
    {
        for (var path = file; path.Length > root.Length; path = Path.GetDirectoryName(path)!)
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return true;
        }

        return false;
    }

    private static int Sign(List<string> p, Dictionary<string, List<string>> o, TextWriter output)
    {
        if (p.Count != 1) throw new ArgumentException("sign needs the manifest");
        using var key = LoadPrivateKey(One(o, "key"));
        var bytes = File.ReadAllBytes(p[0]);
        var sig = ManifestSigning.Sign(key, bytes);
        // what the reader would refuse is not signed (the version is not compared: the tool does not know the client's)
        var refused = ManifestSigning.TryOpen(bytes, sig, [key], DateTimeOffset.UtcNow, 0, null, out _);
        if (refused != ManifestError.None) throw new ArgumentException("The reader would refuse this manifest: " + refused);
        var outFile = o.ContainsKey("out") ? One(o, "out") : p[0] + ".sig";
        File.WriteAllBytes(outFile, sig);
        output.WriteLine("signed with " + Convert.ToHexStringLower(CipherSigning.KeyFingerprint(key)));
        return 0;
    }

    private static int Verify(List<string> p, Dictionary<string, List<string>> o, TextWriter output, TextWriter error)
    {
        if (p.Count != 1 || !o.TryGetValue("key", out var keyFiles)) throw new ArgumentException("verify needs the manifest and --key");
        var keys = keyFiles.Select(f => ManifestSigning.ImportPublicKey(File.ReadAllText(f).Trim())).ToList();
        try
        {
            var sigFile = o.ContainsKey("sig") ? One(o, "sig") : p[0] + ".sig";
            var lastSeen = o.ContainsKey("last-seen") && long.TryParse(One(o, "last-seen"), out var n) && n >= 0 ? n : o.ContainsKey("last-seen") ? throw new ArgumentException("--last-seen must be a whole number from 0") : 0;
            var err = ManifestSigning.TryOpen(File.ReadAllBytes(p[0]), File.ReadAllBytes(sigFile), keys, DateTimeOffset.UtcNow,
                lastSeen, null, out var verified);
            if (err != ManifestError.None)
            {
                error.WriteLine("Refused: " + err);
                return 1;
            }

            var m = verified!.Manifest;

            if (o.ContainsKey("folder"))
            {
                var root = One(o, "folder");
                foreach (var f in m.Files)
                {
                    var path = f.Resolve(root);
                    // a source folder does not hold the index that `pack` made: it is in the release folder, beside the manifest
                    if (f.Path == ReleaseIndex.ManifestFilePath && !File.Exists(path))
                        path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(p[0]))!, "index", f.Sha256 + ".idx");
                    if (!File.Exists(path) || !f.Matches(File.ReadAllBytes(path)))
                    {
                        error.WriteLine("Does not match the manifest: " + f.Path);
                        return 1;
                    }
                }
            }

            output.WriteLine($"OK version {m.Version}, {m.Files.Count} files, {m.Realms.Count} realms");
            return 0;
        }
        finally
        {
            foreach (var k in keys) k.Dispose();
        }
    }
}
