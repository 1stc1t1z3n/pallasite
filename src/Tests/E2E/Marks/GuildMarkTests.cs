#pragma warning disable CA2000 // every client is in a using
using System.Buffers.Binary;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.Core.Networking;
using Pallasite.Game.Marks;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The guild mark connection: a second connection to the game port, opened with the pair of the character list</summary>
public sealed class GuildMarkTests(GuildFoundingServer fixture) : IClassFixture<GuildFoundingServer>
{
    private const byte Phase = 0xFD, Login = 2;
    private TestServer Server => fixture.Server;

    [Fact]
    public async Task APlayersPair_OpensTheConnection_WhichGivesTheListAndTheChangedBlocksAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await Server.EnterGameAsync("markowner", "MarkOwner", ct);
        await using var __ = bot;
        var guild = await SeedMarkAsync("Marcados", Server.Player("MarkOwner").Player.Id, number: 33, ct); // second row, second column: block 0
        var players = Server.World.GetPlayers().Count;

        using var marks = new TcpClient();
        await OpenAsync(marks, bot.Characters.Unknown1, bot.Characters.Unknown2, ct);
        var stream = marks.GetStream();
        (await ReadAsync(stream, 2, ct)).Should().Equal(Phase, Login);

        await SendAsync(stream, new MarkIndexRequest(), ct);
        var index = await ReadSizedAsync(stream, 0x66, ct);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(index);
        var pairs = Enumerable.Range(0, count).Select(i => (BinaryPrimitives.ReadUInt16LittleEndian(index.AsSpan(2 + i * 4)),
            BinaryPrimitives.ReadUInt16LittleEndian(index.AsSpan(4 + i * 4))));
        pairs.Should().Contain(((ushort)guild, (ushort)33));

        // a client with nothing: every CRC differs
        await SendAsync(stream, new MarkSheetRequest { Sheet = 0 }, ct);
        var sheet = await ReadSizedAsync(stream, 0x64, ct);
        sheet[0].Should().Be(0);
        BinaryPrimitives.ReadUInt32LittleEndian(sheet.AsSpan(1)).Should().Be(80);
        sheet[5].Should().Be(0); // the first block's number

        // one that has the empty sheet gets the block with the mark only; an unknown sheet is answered with none
        var request = new MarkSheetRequest { Sheet = 0 };
        Array.Fill(request.BlockCrcs, 0x8A258AECu); // CRC-32 of 12,288 zero bytes
        await SendAsync(stream, request, ct);
        sheet = await ReadSizedAsync(stream, 0x64, ct);
        BinaryPrimitives.ReadUInt32LittleEndian(sheet.AsSpan(1)).Should().Be(1);
        sheet[5].Should().Be(0);
        await SendAsync(stream, new MarkSheetRequest { Sheet = 5 }, ct);
        (await ReadSizedAsync(stream, 0x64, ct)).Should().Equal(5, 0, 0, 0, 0);

        Server.World.GetPlayers().Count.Should().Be(players, "a mark connection is nobody");
    }

    [Fact]
    public async Task AWrongPair_AndAnythingElseOnTheConnection_CloseItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await Server.EnterGameAsync("markwrong", "MarkWrong", ct);
        await using var __ = bot;
        var (handle, key) = (bot.Characters.Unknown1, bot.Characters.Unknown2);
        (handle, key).Should().NotBe((0u, 0u));

        var before = await FailuresAsync();
        foreach (var (h, k) in new[] { (handle, key + 1), (handle + 1, key), (0u, 0u) })
        {
            using var refused = new TcpClient();
            await OpenAsync(refused, h, k, ct);
            (await ClosedAsync(refused.GetStream(), ct)).Should().BeTrue($"{h}:{k}");
        }

        var failures = await FailuresAsync();
        failures.Should().Be(before + 1, "a wrong key counts for the address, a pair the server does not know does not");

        using var marks = new TcpClient();
        await OpenAsync(marks, handle, key, ct);
        var stream = marks.GetStream();
        await ReadAsync(stream, 2, ct);
        // two places an account: the third connection is refused
        using var second = new TcpClient();
        await OpenAsync(second, handle, key, ct);
        await ReadAsync(second.GetStream(), 2, ct);
        using var third = new TcpClient();
        await OpenAsync(third, handle, key, ct);
        (await ClosedAsync(third.GetStream(), ct)).Should().BeTrue("a third connection of the account");

        // a packet that any connection before a login may send, but not this one
        await SendAsync(stream, new StateCheckPacket(), ct);
        (await ClosedAsync(stream, ct)).Should().BeTrue();

        // an open connection ends with the session, without asking anything
        using var open = new TcpClient();
        await OpenAsync(open, handle, key, ct);
        await ReadAsync(open.GetStream(), 2, ct);

        // the pair dies with the session
        await bot.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync("markwrong", ct);
        using var late = new TcpClient();
        await OpenAsync(late, handle, key, ct);
        (await ClosedAsync(late.GetStream(), ct)).Should().BeTrue("the session of the pair is over");
        (await ClosedAsync(open.GetStream(), ct)).Should().BeTrue("its session is over");
        (await FailuresAsync()).Should().Be(failures, "a right pair of a session that ended is no wrong one");
    }

    [Fact]
    public async Task TheOwnerUploadsAMark_AndAnotherPlayerGetsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (owner, _) = await Server.EnterGameAsync("markgiver", "MarkGiver", ct);
        await using var __ = owner;
        var (other, _) = await Server.EnterGameAsync("marktaker", "MarkTaker", ct);
        await using var ___ = other;
        var ownerId = Server.Player("MarkGiver").Player.Id;
        var (guild, low) = (await SeedGuildAsync("Pintores", ownerId, level: 3, ct), await SeedGuildAsync("Novatos", ownerId, level: 2, ct));

        using var giving = new TcpClient();
        await OpenAsync(giving, owner.Characters.Unknown1, owner.Characters.Unknown2, ct);
        await ReadAsync(giving.GetStream(), 2, ct);
        using var taking = new TcpClient();
        await OpenAsync(taking, other.Characters.Unknown1, other.Characters.Unknown2, ct);
        await ReadAsync(taking.GetStream(), 2, ct);

        var picture = new byte[768];
        picture.AsSpan().Fill(0x33);
        await SendAsync(taking.GetStream(), new MarkUpload { GuildId = guild, Picture = picture }, ct); // not the owner
        (await NumbersAsync(taking.GetStream(), ct)).Should().NotContainKey((ushort)guild);

        await SendAsync(giving.GetStream(), new MarkUpload { GuildId = low, Picture = picture }, ct); // guild level 2
        await SendAsync(giving.GetStream(), new MarkUpload { GuildId = guild, Picture = picture }, ct);
        var mine = await NumbersAsync(giving.GetStream(), ct); // answered after the uploads before it
        mine.Should().ContainKey((ushort)guild).And.NotContainKey((ushort)low);
        var number = mine[(ushort)guild];
        (await NumbersAsync(taking.GetStream(), ct)).Should().Contain((ushort)guild, number);

        var request = new MarkSheetRequest { Sheet = 0 };
        Array.Fill(request.BlockCrcs, 0x8A258AECu);
        await SendAsync(taking.GetStream(), request, ct);
        var sheet = await ReadSizedAsync(taking.GetStream(), 0x64, ct);
        BinaryPrimitives.ReadUInt32LittleEndian(sheet.AsSpan(1)).Should().BeGreaterThan(0);

        // zeros take it down; the guild keeps its number
        await SendAsync(giving.GetStream(), new MarkUpload { GuildId = guild }, ct);
        (await NumbersAsync(giving.GetStream(), ct)).Should().NotContainKey((ushort)guild);
        await SendAsync(giving.GetStream(), new MarkUpload { GuildId = guild, Picture = picture }, ct);
        (await NumbersAsync(giving.GetStream(), ct)).Should().Contain((ushort)guild, number);

        // five uploads a minute: four are spent, the fifth takes the mark down, the sixth is dropped
        await SendAsync(giving.GetStream(), new MarkUpload { GuildId = guild }, ct);
        await SendAsync(giving.GetStream(), new MarkUpload { GuildId = guild, Picture = picture }, ct);
        (await NumbersAsync(giving.GetStream(), ct)).Should().NotContainKey((ushort)guild);
    }

    [Fact]
    public async Task TheOwnerOfAPlotUploadsAnEmblem_AndAnotherPlayerGetsIt_UntilTheGuildGoesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (owner, _) = await Server.EnterGameAsync("emblemgiver", "EmblemGiver", ct);
        await using var __ = owner;
        var (other, _) = await Server.EnterGameAsync("emblemtaker", "EmblemTaker", ct);
        await using var ___ = other;
        var ownerId = Server.Player("EmblemGiver").Player.Id;
        var landed = await SeedGuildAsync("Senhores", ownerId, level: 1, ct);
        var homeless = await SeedGuildAsync("Errantes", ownerId, level: 1, ct);
        await ChangeAsync(db => db.GuildLands.Add(new GuildLand { PlotId = 9001, GuildId = landed }), ct); // no plot of the world has it

        using var giving = new TcpClient();
        await OpenAsync(giving, owner.Characters.Unknown1, owner.Characters.Unknown2, ct);
        await ReadAsync(giving.GetStream(), 2, ct);
        using var taking = new TcpClient();
        await OpenAsync(taking, other.Characters.Unknown1, other.Characters.Unknown2, ct);
        await ReadAsync(taking.GetStream(), 2, ct);
        var (mine, theirs) = (giving.GetStream(), taking.GetStream());

        var picture = Convert.FromBase64String(Emblem);
        await SendAsync(theirs, new GuildSymbolUpload { Handle = landed, Data = picture }, ct); // not the owner
        (await EmblemAsync(theirs, landed, 0, 0, ct)).Should().BeNull();

        await SendAsync(mine, new GuildSymbolUpload { Handle = homeless, Data = picture }, ct); // no plot
        await SendAsync(mine, new GuildSymbolUpload { Handle = landed, Data = [.. picture, 0] }, ct); // not a clean picture
        (await EmblemAsync(mine, homeless, 0, 0, ct)).Should().BeNull();
        (await EmblemAsync(mine, landed, 0, 0, ct)).Should().BeNull();

        // what an editor adds is left out of what is kept: here a comment
        await SendAsync(mine, new GuildSymbolUpload { Handle = landed, Data = [.. picture[..2], 0xFF, 0xFE, 0, 3, 1, .. picture[2..]] }, ct);
        (await EmblemAsync(mine, landed, 0, 0, ct)).Should().Equal(picture);

        // the largest a picture may be: fill bytes after the JFIF header
        byte[] large = [.. picture[..20], .. Enumerable.Repeat((byte)0xFF, GuildSymbolUpload.MaxImage - picture.Length), .. picture[20..]];
        await SendAsync(mine, new GuildSymbolUpload { Handle = landed, Data = large }, ct);
        (await EmblemAsync(mine, landed, 0, 0, ct)).Should().Equal(large); // answered after the uploads before it
        (await EmblemAsync(theirs, landed, 0, 0, ct)).Should().Equal(large);
        (await EmblemAsync(theirs, landed, MarkSheets.Crc32(large), (uint)large.Length, ct)).Should().BeNull("the client has it");
        (await EmblemAsync(theirs, landed, MarkSheets.Crc32(large) + 1, (uint)large.Length, ct)).Should().Equal(large);

        // the plot is lost: nothing is answered, the picture stays for the next plot; the guild goes: the picture goes
        await ChangeAsync(db => db.GuildLands.Remove(db.GuildLands.Single(x => x.GuildId == landed)), ct);
        (await EmblemAsync(theirs, landed, 0, 0, ct)).Should().BeNull("no plot");
        await ChangeAsync(db => db.GuildLands.Add(new GuildLand { PlotId = 9002, GuildId = landed }), ct);
        (await EmblemAsync(theirs, landed, 0, 0, ct)).Should().Equal(large);
        await ChangeAsync(db => db.Guilds.Remove(db.Guilds.Single(x => x.Id == landed)), ct);
        (await EmblemAsync(theirs, landed, 0, 0, ct)).Should().BeNull();
    }

    [Fact]
    public async Task AnyOtherConnection_MayNotSendAPacketLargerThanTheReadBufferAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = new TcpClient();
        await client.ConnectAsync(Server.Game, ct);
        var stream = client.GetStream();
        await ReadAsync(stream, 2 + 13, ct); // the stage and the handshake

        await stream.WriteAsync(new byte[] { 0x70, 0x00, 0x20, 1, 0, 0, 0 }, ct); // an emblem of 8 KB, of which nothing is sent

        (await ClosedAsync(stream, ct)).Should().BeTrue("refused at its size");
    }

    /// <summary>Asks for an emblem and then for the list: what came before the list is the emblem, or there was none</summary>
    private static async Task<byte[]?> EmblemAsync(NetworkStream stream, uint guild, uint crc, uint length, CancellationToken ct)
    {
        await SendAsync(stream, new GuildSymbolRequest { GuildId = guild, Crc = crc, Length = length }, ct);
        await SendAsync(stream, new MarkIndexRequest(), ct);
        byte[]? image = null;
        var header = await ReadPastPingsAsync(stream, ct);
        if (header == 0x85)
        {
            var head = await ReadAsync(stream, 6, ct);
            BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(2)).Should().Be(guild);
            image = await ReadAsync(stream, BinaryPrimitives.ReadUInt16LittleEndian(head) - 7, ct);
            header = await ReadPastPingsAsync(stream, ct);
        }

        header.Should().Be(0x66);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(await ReadAsync(stream, 4, ct));
        await ReadAsync(stream, (int)size - 5, ct);
        return image;
    }

    private async Task ChangeAsync(Action<GameDbContext> change, CancellationToken ct)
    {
        using var scope = Server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        change(db);
        await db.SaveChangesAsync(ct);
    }

    private const string Emblem =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDACgcHiMeGSgjISMtKygwPGRBPDc3PHtYXUlkkYCZlo+AjIqgtObDoKrarYqMyP/L2u71////m8H////6/+b9//j/2wBDASstLTw1PHZBQXb4pYyl+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj/wAARCACAAEADASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDHApwFAFOAoHFgBTwKQCngUjaLACnAUAU4CkbRYAU4CgCnAUG0WUgKcBQBTgKZ5cWKBTgKAKcBQaxYAU4CgCnAUjaLACnAUAU4CkbRZSAp4FAFOAqjy4sAKcBQBTgKRtFgBTgKAKcBQaxYAU4CgCnAUjaLKYFOAoApwFM8uLACnAUAU4Cg2iwApwFAFOApG0WAFOAoApwFBrFlMCnAUAU4CmeXFgBTgKAKcBSNosAKcBQBTgKDaLACnAUAU4CkbRZTApwFAFOApnlxYAU4CgCnAUGsWAFOAoApwFI2iwAp4FIBTwKDaLKQFOAoApwFM8uLACnAUAU4CkbRYAU4CgCnAUGsWKBTgKAKcBSNospAU4CgCnAUzy4sAKcBQBTgKDaLACngUAU4CkbRYAU4CgCnAUGsWf/Z";

    /// <summary>The list, as guild number to mark number</summary>
    private static async Task<Dictionary<ushort, ushort>> NumbersAsync(NetworkStream stream, CancellationToken ct)
    {
        await SendAsync(stream, new MarkIndexRequest(), ct);
        var index = await ReadSizedAsync(stream, 0x66, ct);
        return Enumerable.Range(0, BinaryPrimitives.ReadUInt16LittleEndian(index)).ToDictionary(
            i => BinaryPrimitives.ReadUInt16LittleEndian(index.AsSpan(2 + i * 4)), i => BinaryPrimitives.ReadUInt16LittleEndian(index.AsSpan(4 + i * 4)));
    }

    private async Task<uint> SeedGuildAsync(string name, uint owner, byte level, CancellationToken ct)
    {
        using var scope = Server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var guild = new Guild { Name = name, OwnerId = owner, Level = level };
        db.Guilds.Add(guild);
        await db.SaveChangesAsync(ct);
        return guild.Id;
    }

    [Fact]
    public async Task APong_KeepsThePairWithTheSessionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await Server.EnterGameAsync("markkept", "MarkKept", ct);
        await using var __ = bot;
        var shared = Server.Services.GetRequiredService<ICacheManager>().Shared;
        var entry = $"mark:{bot.Characters.Unknown1}";

        await shared.DelAsync(entry); // as after a restart of the cache
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HeadlessClient.DefaultTimeout);
        while (await shared.ExistsAsync(entry) == 0) await Task.Delay(100, timeout.Token);

        using var marks = new TcpClient();
        await OpenAsync(marks, bot.Characters.Unknown1, bot.Characters.Unknown2, ct);
        (await ReadAsync(marks.GetStream(), 2, ct)).Should().Equal(Phase, Login);
    }

    [Fact]
    public async Task TheListAndASheet_AreReadFromTheDatabaseOnce_UntilAMarkChangesAsync()
    {
        var scopes = new CountingScopes(Server.Services.GetRequiredService<IServiceScopeFactory>());
        using var marks = new MarkService(Server.Services.GetRequiredService<ICacheManager>(), scopes, NullLogger<MarkService>.Instance);
        var nothing = new uint[80];

        await marks.IndexAsync();
        await marks.SheetAsync(0, nothing);
        await marks.SheetAsync(1, nothing);
        scopes.Count.Should().Be(3);

        await marks.IndexAsync();
        await marks.SheetAsync(0, nothing);
        await marks.SheetAsync(1, nothing);
        scopes.Count.Should().Be(3, "nothing changed");

        marks.Changed(1280); // the first mark of the second sheet
        await marks.SheetAsync(0, nothing);
        scopes.Count.Should().Be(3, "another sheet's mark");
        await marks.SheetAsync(1, nothing);
        await marks.IndexAsync();
        scopes.Count.Should().Be(5);
    }

    /// <summary>One scope is one read of the database</summary>
    private sealed class CountingScopes(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public int Count { get; private set; }

        public IServiceScope CreateScope()
        {
            Count++;
            return inner.CreateScope();
        }
    }

    private async Task<int> FailuresAsync() => await Server.Services.GetRequiredService<ICacheManager>().Shared
        .GetAsync<int>(LoginFailures.IpKey(System.Net.IPAddress.Loopback));

    private async Task<uint> SeedMarkAsync(string name, uint owner, int number, CancellationToken ct)
    {
        using var scope = Server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var guild = new Guild { Name = name, OwnerId = owner };
        db.Guilds.Add(guild);
        await db.SaveChangesAsync(ct);
        var picture = new byte[768];
        picture.AsSpan().Fill(0x7F);
        db.GuildMarks.Add(new GuildMark { GuildId = guild.Id, Number = number, Picture = picture });
        await db.SaveChangesAsync(ct);
        Server.Services.GetRequiredService<MarkService>().Changed(number); // written past the service
        return guild.Id;
    }

    /// <summary>Connects, takes the stage and the handshake and answers with the pair</summary>
    private async Task OpenAsync(TcpClient client, uint handle, uint key, CancellationToken ct)
    {
        await client.ConnectAsync(Server.Game, ct);
        var stream = client.GetStream();
        await ReadAsync(stream, 2 + 13, ct); // the stage and the handshake
        await SendAsync(stream, new MarkLogin { Handle = handle, Key = key }, ct);
    }

    private static async Task SendAsync(NetworkStream stream, Pallasite.Networking.IPacketSerializable packet, CancellationToken ct)
    {
        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);
        await stream.WriteAsync(bytes, ct);
    }

    private static async Task<byte[]> ReadAsync(NetworkStream stream, int count, CancellationToken ct)
    {
        var bytes = new byte[count];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HeadlessClient.DefaultTimeout);
        await stream.ReadExactlyAsync(bytes, timeout.Token);
        return bytes;
    }

    /// <summary>What follows the header and the 4 bytes of total size</summary>
    private static async Task<byte[]> ReadSizedAsync(NetworkStream stream, byte header, CancellationToken ct)
    {
        var head = await ReadPastPingsAsync(stream, ct);
        head.Should().Be(header);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(await ReadAsync(stream, 4, ct));
        return await ReadAsync(stream, (int)size - 5, ct);
    }

    /// <summary>The next packet's header; the server's pings may come before it</summary>
    private static async Task<byte> ReadPastPingsAsync(NetworkStream stream, CancellationToken ct)
    {
        while (true)
        {
            var header = (await ReadAsync(stream, 1, ct))[0];
            if (header != Ping.Header) return header;
            await ReadAsync(stream, new Ping().GetSize() - 1, ct);
        }
    }

    private static async Task<bool> ClosedAsync(NetworkStream stream, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HeadlessClient.DefaultTimeout);
        try
        {
            var bytes = new byte[1];
            while (await stream.ReadAsync(bytes, timeout.Token) != 0)
            {
                if (bytes[0] != Ping.Header) return false;
                await stream.ReadExactlyAsync(new byte[new Ping().GetSize() - 1], timeout.Token);
            }

            return true;
        }
        catch (IOException)
        {
            return true;
        }
    }
}
