using System.Text;
using AwesomeAssertions;
using BinarySerialization;
using Pallasite.API.Core.Models;
using Pallasite.Game;
using Pallasite.Game.Extensions;

namespace Game.Tests;

/// <summary>The names of item_proto and mob_proto: one byte one char in the model, the realm's code page in the game (Game:Data:NameEncoding)</summary>
public class DataNamesTests
{
    static DataNamesTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static string AsRead(byte[] bytes) => Encoding.Latin1.GetString(bytes); // what the model gives

    [Fact]
    public void WesternBytes_ComeOutWithTheirAccents_ByDefault()
    {
        var bytes = Encoding.GetEncoding(1252).GetBytes("Poção Vermelha(M)");

        DataNames.Decode(AsRead(bytes), DataNames.Of(new DataOptions().NameEncoding)).Should().Be("Poção Vermelha(M)");
        DataNames.Decode(AsRead(Encoding.GetEncoding(1252).GetBytes("Feitiço Verde")), DataNames.Of(null)).Should().Be("Feitiço Verde");
    }

    [Fact]
    public void KoreanBytes_ComeOutRight_WhenTheRealmSaysEucKr_AndWesternOnesAreNotMistakenForThem()
    {
        var korean = Encoding.GetEncoding("EUC-KR").GetBytes("검");

        DataNames.Decode(AsRead(korean), DataNames.Of("EUC-KR")).Should().Be("검");
        // "çã" are two bytes that EUC-KR also reads as one character: a strict decode cannot tell them, so the realm says which it is
        var western = Encoding.GetEncoding(1252).GetBytes("ção");
        DataNames.Decode(AsRead(western), DataNames.Of("EUC-KR")).Should().NotBe("ção");
        DataNames.Decode(AsRead(western), DataNames.Of("windows-1252")).Should().Be("ção");
    }

    [Fact]
    public void APlainName_IsNotTouched_AndAnUnknownEncodingFallsBackToTheDefault()
    {
        DataNames.Decode("Sword", DataNames.Of("EUC-KR")).Should().Be("Sword");
        DataNames.Decode("", DataNames.Of("EUC-KR")).Should().BeEmpty();
        DataNames.Of("no-such-code-page").WebName.Should().Be(DataNames.Of(DataNames.Default).WebName);
        new DataOptions().NameEncoding.Should().Be("windows-1252");
    }

    [Fact]
    public async Task TheModels_KeepEveryByteOfAName_SoThatTheGameCanDecodeItAsync()
    {
        var bs = new BinarySerializer();
        var item = new ItemData { Id = 1, Name = "Po\u00E7\u00E3o", TranslatedName = "Feiti\u00E7o" };
        using var stream = new MemoryStream();
        await bs.SerializeAsync(stream, item, TestContext.Current.CancellationToken);
        var bytes = stream.ToArray();

        bytes.AsSpan(8, 4).ToArray().Should().Equal(0x50, 0x6F, 0xE7, 0xE3); // "Po" and the two bytes of "çã", one byte each
        var back = await bs.DeserializeAsync<ItemData>(bytes, TestContext.Current.CancellationToken);
        back.Name.Should().Be("Po\u00E7\u00E3o");

        var monster = new MonsterData { Id = 2, Name = "Lobo\u00E7", TranslatedName = "C\u00E3o" };
        using var mstream = new MemoryStream();
        await bs.SerializeAsync(mstream, monster, TestContext.Current.CancellationToken);
        mstream.ToArray().AsSpan(4, 5).ToArray().Should().Equal(0x4C, 0x6F, 0x62, 0x6F, 0xE7);
    }
}
