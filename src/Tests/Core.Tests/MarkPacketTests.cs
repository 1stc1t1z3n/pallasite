using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Xunit;

namespace Core.Tests;

/// <summary>The packets of the guild mark connection: little-endian, no padding, no sequence byte</summary>
public class MarkPacketTests
{
    [Fact]
    public void Login_IsHeaderHandleAndKey()
    {
        var bytes = new byte[] { 0x64, 4, 3, 2, 1, 8, 7, 6, 5 };
        var login = MarkLogin.Deserialize(bytes.AsSpan(1));
        login.Handle.Should().Be(0x01020304);
        login.Key.Should().Be(0x05060708);
        Wire(login).Should().Equal(bytes);
    }

    [Fact]
    public void IndexRequest_IsTheHeaderAlone()
    {
        var request = new MarkIndexRequest();
        Wire(request).Should().Equal(0x68);
    }

    [Fact]
    public void SheetRequest_IsTheSheetAndEightyCrcs()
    {
        var request = new MarkSheetRequest { Sheet = 3 };
        request.BlockCrcs[0] = 0x01020304;
        request.BlockCrcs[79] = 0x05060708;
        var bytes = Wire(request);
        bytes.Should().HaveCount(322);
        bytes[..6].Should().Equal(0x65, 3, 4, 3, 2, 1);
        bytes[^4..].Should().Equal(8, 7, 6, 5);
        MarkSheetRequest.Deserialize(bytes.AsSpan(1)).BlockCrcs.Should().Equal(request.BlockCrcs);
    }

    [Fact]
    public void Upload_IsTheGuildAndThePicture()
    {
        var upload = new MarkUpload { GuildId = 0x01020304 };
        upload.Picture[0] = 5;
        upload.Picture[767] = 6;
        var bytes = Wire(upload);
        bytes.Should().HaveCount(773);
        bytes[..6].Should().Equal(0x66, 4, 3, 2, 1, 5);
        bytes[^1].Should().Be(6);
        MarkUpload.Deserialize(bytes.AsSpan(1)).Picture.Should().Equal(upload.Picture);
    }

    [Fact]
    public async Task EmblemUpload_IsSizeGuildAndImage_AndHasALimitOfItsOwn()
    {
        var upload = new GuildSymbolUpload { Handle = 0x01020304, Data = [0xAA, 0xBB] };
        var bytes = Wire(upload);
        bytes.Should().Equal(0x70, 9, 0, 4, 3, 2, 1, 0xAA, 0xBB);

        var large = new GuildSymbolUpload { Handle = 1, Data = new byte[GuildSymbolUpload.MaxImage] };
        using var stream = new MarkStream(Wire(large)[1..]);
        ((GuildSymbolUpload)await GuildSymbolUpload.DeserializeFromStreamAsync(stream)).Data.Should().HaveCount(32 * 1024);

        // on any other connection: the read buffer's size, and one byte more is refused before the image is read
        foreach (var (length, fits) in new[] { (4096, true), (4097, false) })
        {
            using var plain = new MemoryStream(Wire(new GuildSymbolUpload { Data = new byte[length] })[1..]);
            var reading = FluentActions.Awaiting(async () => await GuildSymbolUpload.DeserializeFromStreamAsync(plain));
            if (fits) await reading.Should().NotThrowAsync();
            else await reading.Should().ThrowAsync<InvalidDataException>();
        }

        foreach (var size in new[] { 6, 7 + GuildSymbolUpload.MaxImage + 1 })
        {
            using var bad = new MarkStream([(byte)size, (byte)(size >> 8), 1, 0, 0, 0]);
            await FluentActions.Awaiting(async () => await GuildSymbolUpload.DeserializeFromStreamAsync(bad)).Should()
                .ThrowAsync<InvalidDataException>();
        }
    }

    [Fact]
    public void EmblemRequest_IsGuildCrcAndSize()
    {
        var request = new GuildSymbolRequest { GuildId = 0x01020304, Crc = 0x05060708, Length = 9 };
        Wire(request).Should().Equal(0x71, 4, 3, 2, 1, 8, 7, 6, 5, 9, 0, 0, 0);
    }

    [Fact]
    public void Emblem_IsSizeGuildAndImage() =>
        Wire(new GuildSymbol { GuildId = 0x01020304, Data = [0xAA] }).Should().Equal(0x85, 8, 0, 4, 3, 2, 1, 0xAA);

    [Fact]
    public void Index_IsSizeCountAndPairs()
    {
        var index = new MarkIndex { Count = 1, Data = [9, 0, 2, 0] };
        Wire(index).Should().Equal(0x66, 11, 0, 0, 0, 1, 0, 9, 0, 2, 0);
    }

    [Fact]
    public void Sheet_IsSizeSheetCountAndBlocks()
    {
        var sheet = new MarkSheet { Sheet = 4, Count = 1, Data = [79, 3, 0, 0, 0, 0x11, 0, 0] };
        Wire(sheet).Should().Equal(0x64, 18, 0, 0, 0, 4, 1, 0, 0, 0, 79, 3, 0, 0, 0, 0x11, 0, 0);
    }

    [Fact]
    public void CharacterList_EndsWithTheHandleAndTheKey()
    {
        var characters = new Characters { Unknown1 = 0x01020304, Unknown2 = 0x05060708 };
        var bytes = Wire(characters);
        bytes[0].Should().Be(0x20);
        bytes[^8..].Should().Equal(4, 3, 2, 1, 8, 7, 6, 5);
    }

    private sealed class MarkStream(byte[] bytes) : MemoryStream(bytes), Pallasite.Networking.ILargePacketStream
    {
        public bool MayReadLargePackets => true;
    }

    private static byte[] Wire(Pallasite.Networking.IPacketSerializable packet)
    {
        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);
        return bytes;
    }
}
