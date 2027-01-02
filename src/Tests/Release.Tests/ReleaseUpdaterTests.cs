#pragma warning disable xUnit1051, CA1849, VSTHRD103 // tests: small synchronous file work and no cancellation to pass on
#pragma warning disable CA2000 // tests: keys, streams and sources live as long as the test
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using AwesomeAssertions;
using Pallasite.Networking.Manifest;
using Pallasite.Release;
using Xunit;

namespace Release.Tests;

public sealed class ReleaseUpdaterTests : IDisposable
{
    private static readonly DateTimeOffset Issued = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly ReleaseTestData _data = new();
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ManualClock _clock = new(Issued.AddHours(1));
    private readonly string _src1;
    private readonly string _src2;
    private readonly string _rel1;
    private readonly string _rel2;

    public ReleaseUpdaterTests()
    {
        _src1 = _data.MakeTree("src1");
        _src2 = _data.MakeTree("src2", 2);
        _rel1 = Release(_src1, "rel1", 1, null);
        _rel2 = Release(_src2, "rel2", 2, _rel1);
    }

    public void Dispose()
    {
        _key.Dispose();
        _data.Dispose();
    }

    private string Release(string source, string name, long version, string? previous)
    {
        var folder = _data.At(name);
        ReleasePacker.Pack(source, folder, new PackOptions(version, TimeSpan.FromDays(7), 16 * 1024, Issued), previous);
        Sign(folder);
        return folder;
    }

    private void Sign(string folder)
    {
        var bytes = File.ReadAllBytes(Path.Combine(folder, "manifest.json"));
        File.WriteAllBytes(Path.Combine(folder, "manifest.json.sig"), ManifestSigning.Sign(_key, bytes));
    }

    private ReleaseUpdater Updater(string folder, IReleaseSource source, UpdaterOptions? options = null) =>
        new(folder, source, [_key], options ?? Fast());

    private UpdaterOptions Fast(int retries = 0, Action<int>? afterMove = null, Action<int>? afterStep = null, Action<string, long>? beforeWrite = null, Func<string, long>? freeSpace = null,
        ManualClock? clock = null) => new()
    {
        Retries = retries, RetryDelay = TimeSpan.FromMilliseconds(5), ReplaceDelay = TimeSpan.FromMilliseconds(100), Clock = clock ?? _clock,
        AfterMove = afterMove, AfterStep = afterStep, BeforeWrite = beforeWrite, FreeSpace = freeSpace, IsPrivileged = () => false,
    };

    /// <summary>Same files and bytes; the updater's own folder does not count</summary>
    private static bool Same(string installed, string source)
    {
        var x = ReleaseTestData.Hashes(installed).Where(kv => !kv.Key.StartsWith("_release/", StringComparison.Ordinal)).ToDictionary();
        var y = ReleaseTestData.Hashes(source);
        return x.Count == y.Count && x.All(kv => y.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }

    private static bool Untouched(string folder) =>
        !Directory.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).All(e => Path.GetFileName(e) == ReleaseUpdater.StateFolder);

    private async Task<UpdateResult> InstallAsync(string folder, string release, params string[] older) =>
        await Updater(folder, new DirectorySource([release, .. older])).UpdateAsync();

    [Fact]
    public async Task AFreshInstall_GivesTheFolderOfTheRelease()
    {
        var folder = _data.At("a");
        var result = await InstallAsync(folder, _rel1);
        Same(folder, _src1).Should().BeTrue();
        result.Version.Should().Be(1);
        result.UpToDate.Should().BeFalse();
        File.Exists(Path.Combine(folder, "empty.dat")).Should().BeTrue();
    }

    [Fact]
    public async Task AnUpdate_FetchesLittle_ReusesTheDisk_AndAppliesChangesAdditionsAndDeletions()
    {
        var folder = _data.At("a");
        var first = await InstallAsync(folder, _rel1);
        var update = await InstallAsync(folder, _rel2, _rel1);
        Same(folder, _src2).Should().BeTrue();
        update.BytesDownloaded.Should().BeLessThan(first.BytesDownloaded / 3);
        update.BytesReusedFromDisk.Should().BeGreaterThan(0, "the changed file is built partly from what the old one had");
        (await InstallAsync(folder, _rel2, _rel1)).UpToDate.Should().BeTrue();
    }

    [Fact]
    public async Task ACutInTheMiddle_LeavesTheFolderWhole_AndTheNextRunContinues()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        var measure = _data.At("measure");
        await InstallAsync(measure, _rel1);
        var fullUpdate = await InstallAsync(measure, _rel2, _rel1);

        var source = new DirectorySource(_rel2, _rel1) { CutAfter = fullUpdate.BytesDownloaded / 2 };
        var cut = await Assert.ThrowsAsync<IOException>(() => Updater(folder, source).UpdateAsync());
        cut.Message.Should().Contain("cut");
        Same(folder, _src1).Should().BeTrue("nothing is moved into place before every file is built and checked");
        Directory.GetFiles(Path.Combine(folder, "_release", "staging", "chunks")).Should().NotBeEmpty("what arrived is kept");

        var resumed = await Updater(folder, source).UpdateAsync();
        Same(folder, _src2).Should().BeTrue();
        resumed.BytesDownloaded.Should().BeLessThan(fullUpdate.BytesDownloaded, "only what was missing");
    }

    [Fact]
    public async Task ATransientFailure_IsRetriedByTheUpdaterItself()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        var source = new DirectorySource(_rel2, _rel1) { CutAfter = 20_000 };
        await Updater(folder, source, Fast(retries: 2)).UpdateAsync();
        Same(folder, _src2).Should().BeTrue();
    }

    [Fact]
    public async Task APowerCutInTheMiddleOfTheCommit_IsFinishedByTheNextRunWithoutDownloading()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        var source = new DirectorySource(_rel2, _rel1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Updater(folder, source, Fast(afterMove: n => { if (n == 2) throw new InvalidOperationException("power cut"); })).UpdateAsync());
        Same(folder, _src1).Should().BeFalse();
        Same(folder, _src2).Should().BeFalse("two files moved, the rest not");
        File.Exists(Path.Combine(folder, "_release", "pending.txt")).Should().BeTrue();

        var before = source.BodyBytes;
        await Updater(folder, source).UpdateAsync();
        Same(folder, _src2).Should().BeTrue();
        source.BodyBytes.Should().Be(before, "the staged files were enough");
    }

    [Fact]
    public async Task ATamperedPack_IsRefused_AndNothingIsInstalled()
    {
        var folder = _data.At("a");
        var source = new DirectorySource(_rel1) { CorruptPacks = true };
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(folder, source).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.DataMismatch);
        Untouched(folder).Should().BeTrue();
        source.CorruptPacks = false;
        await Updater(folder, source).UpdateAsync();
        Same(folder, _src1).Should().BeTrue();
    }

    [Fact]
    public async Task ATamperedManifest_IsRefusedBySignature_AndTheFolderIsUntouched()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        var text = File.ReadAllText(Path.Combine(_rel2, "manifest.json"));
        var at = text.IndexOf("\"sha256\": \"", StringComparison.Ordinal) + 11;
        var source = new DirectorySource(_rel2, _rel1) { ManifestOverride = System.Text.Encoding.UTF8.GetBytes(text[..at] + (text[at] == 'a' ? 'b' : 'a') + text[(at + 1)..]) };
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(folder, source).UpdateAsync());
        (e.Failure, e.ManifestError).Should().Be((UpdateFailure.ManifestRefused, ManifestError.BadSignature));
        Same(folder, _src1).Should().BeTrue();
    }

    [Fact]
    public async Task AnOlderButValidlySignedManifest_IsRefused()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        await InstallAsync(folder, _rel2, _rel1);
        var e = await Assert.ThrowsAsync<UpdateException>(() => InstallAsync(folder, _rel1));
        e.ManifestError.Should().Be(ManifestError.Older);
        Same(folder, _src2).Should().BeTrue();
    }

    [Fact]
    public async Task AClockSetBack_IsRefused()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(folder, new DirectorySource(_rel2, _rel1), Fast(clock: new ManualClock(Issued.AddHours(-5)))).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.ClockBehind);
    }

    [Fact]
    public async Task ASignedManifestWithAPathThatLeavesTheFolder_IsRefused_AndNothingIsWrittenOutside()
    {
        var evil = _data.At("evil");
        Directory.CreateDirectory(evil);
        var manifest = ManifestSigning.Serialize(new ReleaseManifest(1, 50, Issued, Issued.AddDays(1), [new ManifestFile("../evil.txt", new string('0', 64), 1)], []));
        File.WriteAllBytes(Path.Combine(evil, "manifest.json"), manifest);
        File.WriteAllBytes(Path.Combine(evil, "manifest.json.sig"), ManifestSigning.Sign(_key, manifest));
        var folder = Path.Combine(_data.At("outer"), "game");
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(folder, new DirectorySource(evil)).UpdateAsync());
        e.ManifestError.Should().Be(ManifestError.BadPath);
        File.Exists(Path.Combine(_data.At("outer"), "evil.txt")).Should().BeFalse();
    }

    [Fact]
    public async Task ASignedManifestThatWritesInTheUpdatersFolder_IsRefused()
    {
        var manifest = JsonSerializer.Deserialize<ReleaseManifest>(File.ReadAllBytes(Path.Combine(_rel1, "manifest.json")), Web)!;
        var files = manifest.Files.Append(new ManifestFile("_release/state.txt", new string('0', 64), 1)).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        var folder = _data.At("crafted");
        Directory.CreateDirectory(folder);
        var bytes = ManifestSigning.Serialize(manifest with { Files = files });
        File.WriteAllBytes(Path.Combine(folder, "manifest.json"), bytes);
        File.WriteAllBytes(Path.Combine(folder, "manifest.json.sig"), ManifestSigning.Sign(_key, bytes));
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(_data.At("a"), new DirectorySource(folder, _rel1)).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.UnsafePath);
    }

    [Fact]
    public async Task ASignedIndexThatNamesAPackOutsidePacks_IsRefused()
    {
        var crafted = _data.At("crafted");
        Directory.CreateDirectory(Path.Combine(crafted, "index"));
        var manifest = JsonSerializer.Deserialize<ReleaseManifest>(File.ReadAllBytes(Path.Combine(_rel1, "manifest.json")), Web)!;
        var entry = manifest.Files.Single(f => f.Path == ReleaseIndex.ManifestFilePath);
        var text = File.ReadAllText(Path.Combine(_rel1, "index", entry.Sha256 + ".idx"));
        var firstPack = text.Split('\n').First(l => l.StartsWith("P ", StringComparison.Ordinal));
        var indexBytes = System.Text.Encoding.UTF8.GetBytes(text.Replace(firstPack, "P ../../../evil.pack", StringComparison.Ordinal));
        var hash = Convert.ToHexStringLower(SHA256.HashData(indexBytes));
        File.WriteAllBytes(Path.Combine(crafted, "index", hash + ".idx"), indexBytes);
        var files = manifest.Files.Select(f => f.Path == ReleaseIndex.ManifestFilePath ? new ManifestFile(f.Path, hash, indexBytes.Length) : f).ToList();
        var bytes = ManifestSigning.Serialize(manifest with { Files = files });
        File.WriteAllBytes(Path.Combine(crafted, "manifest.json"), bytes);
        File.WriteAllBytes(Path.Combine(crafted, "manifest.json.sig"), ManifestSigning.Sign(_key, bytes));
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(_data.At("a"), new DirectorySource(crafted, _rel1)).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.IndexRefused);
        Untouched(_data.At("a")).Should().BeTrue();
    }

    [Fact]
    public async Task ALinkInsideTheFolderThatLeadsOut_IsRefused_AndNothingIsWrittenThroughIt()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        var outside = _data.At("outside");
        Directory.CreateDirectory(outside);
        Directory.Delete(Path.Combine(folder, "maps"), true);
        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(folder, "maps")}\" \"{outside}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
            process.WaitForExit();
        }
        else
        {
            Directory.CreateSymbolicLink(Path.Combine(folder, "maps"), outside);
        }

        var e = await Assert.ThrowsAsync<UpdateException>(() => InstallAsync(folder, _rel2, _rel1));
        e.Failure.Should().Be(UpdateFailure.UnsafePath);
        Directory.GetFileSystemEntries(outside).Should().BeEmpty();
    }

    [Fact]
    public async Task AFileHeldForAMoment_IsReplacedOnceItIsLetGo()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        var held = new FileStream(Path.Combine(folder, "maps", "m2.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () =>
        {
            await Task.Delay(400);
            held.Dispose();
        });
        await InstallAsync(folder, _rel2, _rel1);
        await release;
        Same(folder, _src2).Should().BeTrue();
    }

    [Fact]
    public async Task Repair_FixesADamagedAndAMissingFile()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        File.WriteAllBytes(Path.Combine(folder, "data", "b.bin"), new byte[100]);
        File.Delete(Path.Combine(folder, "maps", "m3.txt"));
        Same(folder, _src1).Should().BeFalse();
        var result = await Updater(folder, new DirectorySource(_rel1)).UpdateAsync(repair: true);
        Same(folder, _src1).Should().BeTrue();
        result.FilesWritten.Should().BeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task NotEnoughFreeSpace_IsSaidBeforeAnythingIsFetchedOrWritten()
    {
        var folder = _data.At("a");
        var source = new DirectorySource(_rel1);
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(folder, source, Fast(freeSpace: _ => 1000)).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.NotEnoughSpace);
        source.BodyBytes.Should().Be(0);
        Directory.Exists(Path.Combine(folder, "_release", "staging")).Should().BeFalse();
        Untouched(folder).Should().BeTrue();
    }

    [Fact]
    public async Task ADiskThatFillsUpInTheMiddle_StopsCleanly_AndTheNextRunContinues()
    {
        var folder = _data.At("a");
        var source = new DirectorySource(_rel1);
        var writes = 0;
        var full = Fast(beforeWrite: (_, _) =>
        {
            if (++writes == 30) throw new IOException("There is not enough space on the disk", unchecked((int)0x80070070));
        });
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(folder, source, full).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.NotEnoughSpace);
        Untouched(folder).Should().BeTrue("no game file was touched");
        var fetched = source.BodyBytes;
        fetched.Should().BeGreaterThan(0);

        var fresh = (await InstallAsync(_data.At("fresh"), _rel1)).BytesDownloaded;
        var result = await Updater(folder, source).UpdateAsync();
        Same(folder, _src1).Should().BeTrue();
        result.BytesDownloaded.Should().BeLessThan(fresh, "the second run fetches only what the first did not");
    }

    [Fact]
    public async Task TwoUpdatersOnTheSameFolder_DoNotRunAtOnce()
    {
        var folder = _data.At("a");
        Directory.CreateDirectory(Path.Combine(folder, "_release"));
        using var gate = new FileStream(Path.Combine(folder, "_release", "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var e = await Assert.ThrowsAsync<UpdateException>(() => InstallAsync(folder, _rel1));
        e.Failure.Should().Be(UpdateFailure.Busy);
    }

    [Fact]
    public async Task OverHttp_OnLoopback_TheSameUpdateWorks_AndARedirectIsNotFollowed()
    {
        using var server = new LoopbackServer(_data.At("bucket"));
        foreach (var rel in new[] { _rel1, _rel2 })
        {
            foreach (var f in Directory.EnumerateFiles(rel, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(_data.At("bucket"), Path.GetRelativePath(rel, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest, true);
            }

            var folder = _data.At("http");
            using var source = new HttpReleaseSource(server.Address);
            await Updater(folder, source).UpdateAsync();
            Same(folder, rel == _rel1 ? _src1 : _src2).Should().BeTrue();
        }

        server.RedirectManifestTo = "http://127.0.0.1:1/elsewhere";
        using var redirected = new HttpReleaseSource(server.Address);
        await Assert.ThrowsAsync<HttpRequestException>(() => redirected.GetAsync("manifest.json", 1000));
        Assert.Throws<ArgumentException>(() => new HttpReleaseSource(new Uri("http://example.org/")));
    }

    private string CraftedManifest(Func<ReleaseManifest, ReleaseManifest> change)
    {
        var crafted = _data.At("crafted" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(crafted);
        var manifest = JsonSerializer.Deserialize<ReleaseManifest>(File.ReadAllBytes(Path.Combine(_rel1, "manifest.json")), Web)!;
        var bytes = ManifestSigning.Serialize(change(manifest));
        File.WriteAllBytes(Path.Combine(crafted, "manifest.json"), bytes);
        File.WriteAllBytes(Path.Combine(crafted, "manifest.json.sig"), ManifestSigning.Sign(_key, bytes));
        return crafted;
    }

    [Fact]
    public async Task AServerThatSendsMoreThanTheRange_IsRefused()
    {
        var folder = _data.At("a");
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(folder, new DirectorySource(_rel1) { ExtraBytes = 7 }).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.DataMismatch);
        Untouched(folder).Should().BeTrue();
    }

    [Fact]
    public async Task APackThatEndsBeforeAChunkTheIndexPlacesInIt_IsRefused()
    {
        var folder = _data.At("a");
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(folder, new DirectorySource(_rel1) { ShortBy = 3 }).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.DataMismatch);
        Untouched(folder).Should().BeTrue();
    }

    [Fact]
    public async Task AnIndexThatDeclaresMoreThanTheFormatAllows_IsRefusedBeforeAnythingIsDownloaded()
    {
        var crafted = CraftedManifest(m => m with
        {
            Files = [.. m.Files.Select(f => f.Path == ReleaseIndex.ManifestFilePath ? f with { Size = ReleaseIndex.MaxBytes + 1 } : f)],
        });
        var source = new DirectorySource(crafted, _rel1);
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(_data.At("a"), source).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.IndexRefused);
        source.BodyBytes.Should().Be(0, "no pack was asked for");
    }

    [Fact]
    public async Task AnExpiredManifest_IsRefused_EvenIfItIsTheNewestOneTheServerHas()
    {
        var late = new ManualClock(Issued.AddDays(8));
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(_data.At("a"), new DirectorySource(_rel1), Fast(clock: late)).UpdateAsync());
        e.ManifestError.Should().Be(ManifestError.Expired);
        Untouched(_data.At("a")).Should().BeTrue();
    }

    [Fact]
    public async Task AnOldReleaseThatIsAlsoExpired_ShownByAHostileServer_IsRefused_AndTheFolderStays()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        await InstallAsync(folder, _rel2, _rel1);
        var late = new ManualClock(Issued.AddDays(8));
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(folder, new DirectorySource(_rel1), Fast(clock: late)).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.ManifestRefused);
        Same(folder, _src2).Should().BeTrue();
    }

    [Fact]
    public async Task TheSameVersionWithOtherContent_ShownByAHostileServer_IsRefused()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        await InstallAsync(folder, _rel2, _rel1);
        var other = Release(_src1, "rel2b", 2, null); // the same version number, signed by the same key, other files
        var e = await Assert.ThrowsAsync<UpdateException>(() => InstallAsync(folder, other));
        e.ManifestError.Should().Be(ManifestError.SameVersionOtherContent);
        Same(folder, _src2).Should().BeTrue();
    }

    [Fact]
    public async Task OverHttp_ARangeAnsweredWithAnotherContentRange_IsRefused()
    {
        foreach (var f in Directory.EnumerateFiles(_rel1, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(_data.At("bucket2"), Path.GetRelativePath(_rel1, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest, true);
        }

        using var server = new LoopbackServer(_data.At("bucket2")) { WrongContentRange = true };
        using var source = new HttpReleaseSource(server.Address);
        await Assert.ThrowsAsync<HttpRequestException>(() => Updater(_data.At("a"), source).UpdateAsync());
        Untouched(_data.At("a")).Should().BeTrue();
    }

    private async Task CutAtEveryStepAsync(string? installedFirst, string target, string[] older, string expectedSource)
    {
        var counting = _data.At("count");
        if (installedFirst is not null) await InstallAsync(counting, installedFirst);
        var total = 0;
        await Updater(counting, new DirectorySource([target, .. older]), Fast(afterStep: n => total = n)).UpdateAsync();
        total.Should().BeGreaterThan(4, "a journal has moves, the record, the state, the journal and the staging area to finish");
        for (var cut = 1; cut <= total; cut++)
        {
            var folder = _data.At("cut" + cut);
            if (installedFirst is not null) await InstallAsync(folder, installedFirst);
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Updater(folder, new DirectorySource([target, .. older]), Fast(afterStep: n => { if (n == cut) throw new InvalidOperationException("cut"); })).UpdateAsync());
            e.Message.Should().Be("cut");
            await Updater(folder, new DirectorySource([target, .. older]), Fast()).UpdateAsync();
            Same(folder, expectedSource).Should().BeTrue($"after a cut at step {cut} of {total}");
            File.Exists(Path.Combine(folder, ReleaseUpdater.StateFolder, "pending.txt")).Should().BeFalse($"cut at step {cut}");
            (await Updater(folder, new DirectorySource([target, .. older]), Fast()).UpdateAsync()).UpToDate.Should().BeTrue($"cut at step {cut}");
        }
    }

    [Fact]
    public Task AnUpdateCutAtAnySingleStepOfItsJournal_IsFinishedByTheNextRun() => CutAtEveryStepAsync(_rel1, _rel2, [_rel1], _src2);

    [Fact]
    public Task AFreshInstallCutAtAnySingleStepOfItsJournal_IsFinishedByTheNextRun() => CutAtEveryStepAsync(null, _rel1, [], _src1);

    [Theory]
    [InlineData("garbage without tabs\n")]
    [InlineData("M\tstaging/../../evil\tx\t\nV\t1\th\t2026-12-23T12:00:00+00:00\n")]
    [InlineData("M\tstaging/files/1_a\tdata.bin\t\n")]
    public async Task ADamagedJournal_IsDropped_AndTheUpdateBeginsAgain(string journal)
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        File.WriteAllText(Path.Combine(folder, ReleaseUpdater.StateFolder, "pending.txt"), journal);
        await InstallAsync(folder, _rel2, _rel1);
        Same(folder, _src2).Should().BeTrue();
        File.Exists(Path.Combine(folder, ReleaseUpdater.StateFolder, "pending.txt")).Should().BeFalse();
        File.Exists(Path.Combine(_data.Root, "evil")).Should().BeFalse();
    }

    [Fact]
    public async Task AFileThatTheNewReleaseOnlyRenamesByCase_IsNotLost()
    {
        var before = _data.At("case-src1");
        Directory.CreateDirectory(Path.Combine(before, "Docs"));
        File.WriteAllText(Path.Combine(before, "Docs", "Readme.txt"), "one");
        File.WriteAllText(Path.Combine(before, "keep.txt"), "keep");
        var after = _data.At("case-src2");
        Directory.CreateDirectory(Path.Combine(after, "Docs"));
        File.WriteAllText(Path.Combine(after, "Docs", "README.txt"), "two");
        File.WriteAllText(Path.Combine(after, "keep.txt"), "keep");
        var relA = Release(before, "case-rel1", 10, null);
        var relB = Release(after, "case-rel2", 11, relA);
        var folder = _data.At("a");
        await InstallAsync(folder, relA);
        var result = await InstallAsync(folder, relB, relA);
        Directory.GetFiles(Path.Combine(folder, "Docs")).Select(Path.GetFileName).Should().Equal("README.txt");
        File.ReadAllText(Path.Combine(folder, "Docs", "README.txt")).Should().Be("two");
        result.FilesDeleted.Should().Be(1);
    }

    [Theory]
    [InlineData("_Release/pending.txt")]
    [InlineData("_RELEASE/staging/x")]
    [InlineData("_release")]
    public async Task TheReservedFolder_IsReservedWhateverTheCase(string path)
    {
        var crafted = CraftedManifest(m => m with { Files = [.. m.Files, new ManifestFile(path, new string('a', 64), 1)] });
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(_data.At("a"), new DirectorySource(crafted, _rel1)).UpdateAsync());
        e.Failure.Should().BeOneOf(UpdateFailure.UnsafePath, UpdateFailure.ManifestRefused);
        Untouched(_data.At("a")).Should().BeTrue();
    }

    [Fact]
    public async Task WithRaisedRights_TheUpdaterDoesNotRun_AndWritesNothing()
    {
        var folder = _data.At("a");
        var options = new UpdaterOptions { IsPrivileged = () => true };
        var e = await Assert.ThrowsAsync<UpdateException>(() => new ReleaseUpdater(folder, new DirectorySource(_rel1), [_key], options).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.ElevatedRights);
        e.Message.Should().Contain("administrator");
        Directory.Exists(folder).Should().BeFalse();
    }

    [Fact]
    public async Task AStateFolderThatCannotBeMade_IsNotReportedAsAnotherUpdateRunning()
    {
        var folder = _data.At("a");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, ReleaseUpdater.StateFolder), "a file where the folder should be");
        var e = await Assert.ThrowsAsync<UpdateException>(() => InstallAsync(folder, _rel1));
        e.Failure.Should().Be(UpdateFailure.CannotWrite);
    }

    [Fact]
    public async Task AnAnswerThatIsTooLarge_IsAnUpdateRefusal_NotAFormatException()
    {
        var source = new DirectorySource(_rel1) { ManifestOverride = new byte[ManifestSigning.MaxManifestBytes + 1] };
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(_data.At("a"), source).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.ManifestRefused);
    }

    [Fact]
    public async Task OverHttp_AManifestOfMoreThan16MiB_IsRefusedByItsLength_BeforeItsBodyIsRead()
    {
        Directory.CreateDirectory(_data.At("bucket4"));
        // signed, so that only its size is wrong
        var bytes = new byte[(16 * 1024 * 1024) + 1];
        File.WriteAllBytes(Path.Combine(_data.At("bucket4"), "manifest.json"), bytes);
        File.WriteAllBytes(Path.Combine(_data.At("bucket4"), "manifest.json.sig"), ManifestSigning.Sign(_key, bytes));

        // the server sends the length and one byte, then nothing: an updater that read the body would end in the read timeout, an IOException
        using var server = new LoopbackServer(_data.At("bucket4")) { Drip = true };
        using var source = new HttpReleaseSource(server.Address, readTimeout: TimeSpan.FromMilliseconds(300));
        var e = await Assert.ThrowsAsync<UpdateException>(() => Updater(_data.At("a"), source).UpdateAsync());
        e.Failure.Should().Be(UpdateFailure.ManifestRefused);
        e.Message.Should().Contain("too large");
    }

    [Fact]
    public async Task OverHttp_AServerThatDrips_IsGivenUpOnAfterTheReadTimeout()
    {
        foreach (var f in Directory.EnumerateFiles(_rel1, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(_data.At("bucket3"), Path.GetRelativePath(_rel1, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest, true);
        }

        using var server = new LoopbackServer(_data.At("bucket3")) { Drip = true };
        using var source = new HttpReleaseSource(server.Address, readTimeout: TimeSpan.FromMilliseconds(300));
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAsync<IOException>(() => source.GetAsync("manifest.json", 10_000_000));
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(4));
    }

    private (string Before, string After, string Old, string New) CaseRenamedReleases()
    {
        var before = _data.At("case-src1");
        Directory.CreateDirectory(Path.Combine(before, "Docs"));
        File.WriteAllText(Path.Combine(before, "Docs", "Readme.txt"), "one");
        File.WriteAllText(Path.Combine(before, "keep.txt"), "keep");
        File.WriteAllText(Path.Combine(before, "Gone.txt"), "gone");
        var after = _data.At("case-src2");
        Directory.CreateDirectory(Path.Combine(after, "Docs"));
        File.WriteAllText(Path.Combine(after, "Docs", "README.txt"), "two");
        File.WriteAllText(Path.Combine(after, "keep.txt"), "keep");
        var relA = Release(before, "case-rel1", 10, null);
        return (relA, Release(after, "case-rel2", 11, relA), before, after);
    }

    [Fact]
    public async Task AnUpdateWithARenameByCase_CutAtAnySingleStep_IsFinishedByTheNextRun()
    {
        var (relA, relB, _, after) = CaseRenamedReleases();
        await CutAtEveryStepAsync(relA, relB, [relA], after);
    }

    [Fact]
    public async Task TheJournal_NeverDeletesAPathThatAMoveOfTheSameJournalNames_WhateverTheCase()
    {
        var (relA, relB, _, _) = CaseRenamedReleases();
        var folder = _data.At("a");
        await InstallAsync(folder, relA);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Updater(folder, new DirectorySource(relB, relA), Fast(afterStep: n => throw new InvalidOperationException("cut"))).UpdateAsync());
        var lines = File.ReadAllLines(Path.Combine(folder, ReleaseUpdater.StateFolder, "pending.txt")).Select(l => l.Split('\t')).ToList();
        var moved = lines.Where(l => l[0] == "M").SelectMany(l => l.Skip(2).Where(x => x.Length > 0)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        moved.Should().NotBeEmpty();
        lines.Where(l => l[0] == "D").Select(l => l[2]).Should().NotContain(p => moved.Contains(p));
        lines.Any(l => l[0] == "M" && l.Length > 3 && l[3] == "Docs/Readme.txt").Should().BeTrue("the old name rides on the move of the new one");
    }

    private sealed class Collector : IProgress<UpdateProgress>
    {
        public List<UpdateProgress> Seen { get; } = [];
        public Action<UpdateProgress>? Then { get; init; }

        public void Report(UpdateProgress value)
        {
            Seen.Add(value);
            Then?.Invoke(value);
        }
    }

    [Fact]
    public async Task TheBuild_ReportsItsBytes_AndSaysTheTotalOnlyWhenEveryFileIsOnTheDisk()
    {
        var folder = _data.At("a");
        var files = Path.Combine(folder, "_release", "staging", "files");
        var size = Directory.EnumerateFiles(_src1, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        var builtWhenSaid = -1;
        var partsWhenSaid = -1;
        var progress = new Collector
        {
            Then = p =>
            {
                if (p.Phase != "build" || p.Done != p.Total) return;
                builtWhenSaid = Directory.GetFiles(files).Count(f => !f.EndsWith(".part", StringComparison.Ordinal) && Path.GetFileName(f) != "index");
                partsWhenSaid = Directory.GetFiles(files, "*.part").Length;
            },
        };
        var options = new UpdaterOptions { Clock = _clock, IsPrivileged = () => false, Progress = progress };
        await Updater(folder, new DirectorySource(_rel1), options).UpdateAsync();

        var build = progress.Seen.Where(p => p.Phase == "build").ToList();
        build[0].Done.Should().Be(0);
        build.Select(p => p.Done).Should().BeInAscendingOrder();
        build.Should().OnlyContain(p => p.Total >= size - new FileInfo(Path.Combine(_src1, "empty.dat")).Length && p.Total <= size);
        build.Count(p => p.Done == p.Total).Should().Be(1);
        builtWhenSaid.Should().Be(Directory.EnumerateFiles(_src1, "*", SearchOption.AllDirectories).Count());
        partsWhenSaid.Should().Be(0);
    }

    [Fact]
    public async Task ACutWhileSeveralFilesAreBeingBuilt_LeavesTheFolderWhole_AndTheNextRunFinishes()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        var writes = 0;
        var source = new DirectorySource(_rel2, _rel1);
        var cut = Fast(beforeWrite: (path, _) =>
        {
            if (path.EndsWith(".part", StringComparison.Ordinal) && Interlocked.Increment(ref writes) == 4) throw new InvalidOperationException("power cut");
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Updater(folder, source, cut).UpdateAsync());
        Same(folder, _src1).Should().BeTrue("nothing is moved into place before every file is built and checked");

        await Updater(folder, source).UpdateAsync();
        Same(folder, _src2).Should().BeTrue();
        Directory.Exists(Path.Combine(folder, "_release", "staging")).Should().BeFalse();
    }

    [Fact]
    public async Task AnUpdate_ReportsCheck_ThenDownload_ThenBuild_ThenReplace_AndEndsWhereItAdded()
    {
        var progress = new Collector();
        var options = new UpdaterOptions
        {
            Clock = _clock, IsPrivileged = () => false, ReplaceDelay = TimeSpan.FromMilliseconds(100), Progress = progress,
        };
        var result = await Updater(_data.At("a"), new DirectorySource(_rel1), options).UpdateAsync();
        var phases = progress.Seen.Select(p => p.Phase).Distinct().ToList();
        phases.Should().Equal("check", "download", "build", "replace");
        var order = progress.Seen.Select(p => Array.IndexOf(["check", "download", "build", "replace"], p.Phase)).ToList();
        order.Should().BeInAscendingOrder();
        var last = progress.Seen.Last(p => p.Phase == "replace");
        last.Done.Should().Be(last.Total);
        last.Done.Should().Be(result.FilesWritten);
        var download = progress.Seen.Last(p => p.Phase == "download");
        download.Done.Should().Be(download.Total);
    }

    [Fact]
    public async Task ReadInstalled_SaysWhatIsThere_WithoutTheNetwork_AndWhetherItStillHolds()
    {
        var folder = _data.At("a");
        Updater(folder, new DirectorySource(_rel1)).ReadInstalled().Should().BeNull("nothing is installed yet");
        var first = await InstallAsync(folder, _rel1);
        var now = Updater(folder, new DirectorySource()).ReadInstalled()!;
        (now.Version, now.Error, now.Holds).Should().Be((first.Version, ManifestError.None, true));
        now.ExpiresAt.Should().NotBeNull();

        var late = new ManualClock(Issued.AddDays(8));
        var old = Updater(folder, new DirectorySource(), Fast(clock: late)).ReadInstalled()!;
        old.Error.Should().Be(ManifestError.Expired);
        old.Holds.Should().BeFalse();
        old.Version.Should().Be(first.Version, "the version is known even when the record no longer holds");
    }

    [Fact]
    public async Task ReadInstalled_WithTheClockSetBack_DoesNotVouch()
    {
        var folder = _data.At("a");
        await Updater(folder, new DirectorySource(_rel1), Fast(clock: new ManualClock(Issued.AddDays(6)))).UpdateAsync();
        var back = Updater(folder, new DirectorySource(), Fast(clock: new ManualClock(Issued))).ReadInstalled()!;
        back.Error.Should().Be(ManifestError.None, "the manifest itself looks fine to a clock that is early");
        (back.ClockBehind, back.Holds).Should().Be((true, false));
    }

    [Fact]
    public async Task ReadInstalled_DoesNotCountAnOlderSignedManifestPutIntoTheFolder()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        await InstallAsync(folder, _rel2, _rel1);
        File.Copy(Path.Combine(_rel1, "manifest.json"), Path.Combine(folder, ReleaseUpdater.StateFolder, "manifest.json"), true);
        File.Copy(Path.Combine(_rel1, "manifest.json.sig"), Path.Combine(folder, ReleaseUpdater.StateFolder, "manifest.json.sig"), true);
        var read = Updater(folder, new DirectorySource()).ReadInstalled()!;
        read.Error.Should().Be(ManifestError.Older);
        read.Holds.Should().BeFalse();
    }

    [Fact]
    public async Task ReadInstalled_OfARecordThatCannotBeRead_Answers_NotVouchedFor_AndDoesNotThrow()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        var record = Path.Combine(folder, ReleaseUpdater.StateFolder, "manifest.json");
        File.Delete(record);
        Directory.CreateDirectory(record);   // a folder where the file should be: unreadable on every system
        var read = Updater(folder, new DirectorySource()).ReadInstalled();
        (read?.Holds ?? false).Should().BeFalse();
    }

    [Fact]
    public async Task ReadInstalled_WhileAnUpdateRuns_AnswersBusy_WithoutWaiting()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        using var gate = new FileStream(Path.Combine(folder, ReleaseUpdater.StateFolder, "lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var clock = Stopwatch.StartNew();
        var read = Updater(folder, new DirectorySource()).ReadInstalled()!;
        (read.Busy, read.Holds).Should().Be((true, false));
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task AJournalLeftOver_IsFinishedInAPhaseOfItsOwn_BeforeTheCheckBegins()
    {
        var folder = _data.At("a");
        await InstallAsync(folder, _rel1);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Updater(folder, new DirectorySource(_rel2, _rel1), Fast(afterStep: n => { if (n == 1) throw new InvalidOperationException("cut"); })).UpdateAsync());
        var progress = new Collector();
        var options = new UpdaterOptions { Clock = _clock, IsPrivileged = () => false, ReplaceDelay = TimeSpan.FromMilliseconds(100), Progress = progress };
        await Updater(folder, new DirectorySource(_rel2, _rel1), options).UpdateAsync();
        var phases = progress.Seen.Select(p => p.Phase).Distinct().ToList();
        phases.Should().Equal("finish", "check");
    }
}
