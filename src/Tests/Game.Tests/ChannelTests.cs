using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Pallasite.Game;
using Pallasite.Game.Channels;
using Pallasite.Game.Extensions;

namespace Game.Tests;

/// <summary>C1a: which channel a process is, the list of the realm, and the keys each channel keeps for itself in the cache</summary>
public sealed class ChannelTests
{
    private static IConfiguration Config(params (string, string)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Item1, v => (string?)v.Item2)).Build();

    private static ChannelEntry Entry(int id, string name, int port = 0) => new() { Id = id, Name = name, Port = port };

    [Fact]
    public void WithNothingWritten_TheProcessIsChannel1_AsBefore()
    {
        var channel = ChannelInfo.From(Config(), null);

        (channel.Id, channel.Name, channel.MaxPlayers, channel.BusyPercent).Should().Be((1, "game", 500, 70));
        channel.Listed.Should().BeFalse();
        channel.KeepsLegacyKeys.Should().BeTrue();
    }

    [Fact]
    public void TheListGivesTheNameAndTheNumbers_AndHostingSaysWhichOne()
    {
        var list = new[] { Entry(1, "CH1"), new ChannelEntry { Id = 3, Name = "Arena", MaxPlayers = 200, BusyPercent = 50 } };

        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "3")), list);

        (channel.Id, channel.Name, channel.MaxPlayers, channel.BusyPercent, channel.Listed).Should().Be((3, "Arena", 200, 50, true));
        channel.All.Should().HaveCount(2);
    }

    [Fact]
    public void TheOldManagementKeys_StillCount_UntilHostingSaysOtherwise()
    {
        ChannelInfo.From(Config(("Management:Commands:ChannelId", "2"), ("Management:ChannelName", "Old")), null).Should().Match<ChannelInfo>(c => c.Id == 2 && c.Name == "Old");
        ChannelInfo.From(Config(("Management:Commands:ChannelId", "2"), ("Hosting:ChannelId", "4")), null).Id.Should().Be(4);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("100")]
    [InlineData("x")]
    public void ABadChannelId_StopsTheStart_WithTheKey(string said)
    {
        var act = () => ChannelInfo.From(Config(("Hosting:ChannelId", said)), null);

        act.Should().Throw<FatalLoadException>().WithMessage("*Hosting:ChannelId*");
    }

    [Fact]
    public void AnIdTheListDoesNotHave_StopsTheStart()
    {
        var act = () => ChannelInfo.From(Config(("Hosting:ChannelId", "3")), [Entry(1, "CH1"), Entry(2, "CH2")]);

        act.Should().Throw<FatalLoadException>().WithMessage("*Hosting:ChannelId 3 is not in Game:Channels*");
    }

    [Fact]
    public void ThePortOfTheList_MustBeTheOneTheProcessListensOn()
    {
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), [Entry(1, "CH1", 13001), Entry(2, "CH2", 13002)]);

        channel.Check(13002);
        var act = () => channel.Check(13001);
        act.Should().Throw<FatalLoadException>().WithMessage("*channel 2 listens on 13002*");
        ChannelInfo.From(Config(("Hosting:ChannelId", "2")), [Entry(1, "CH1"), Entry(2, "CH2")]).Check(1); // no port in the list: any
    }

    [Fact]
    public void EachChannelHasItsOwnKeys_AndOnlyChannel1KeepsTheOldOnes()
    {
        var one = ChannelInfo.From(Config(), null);
        var two = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), null);

        one.MapKey("a1").Should().Be("ch1:maps:a1");
        two.MapKey("a1").Should().Be("ch2:maps:a1");
        two.MapKeys.Should().Be("ch2:maps:*");
        two.MapsTopic.Should().NotBe(one.MapsTopic);
        one.KeepsLegacyKeys.Should().BeTrue();
        two.KeepsLegacyKeys.Should().BeFalse("a second channel never wrote the old key, and must not read or write it");
    }

    [Fact]
    public void TheListIsBoundFromTheConfiguration_AndTheMistakesAreRefused()
    {
        var bound = Config(("Channels:0:Id", "1"), ("Channels:0:Name", "CH1"), ("Channels:0:Port", "13001"),
            ("Channels:1:Id", "2"), ("Channels:1:Name", "CH2"), ("Channels:1:MaxPlayers", "300")).Get<GameOptions>()!;

        bound.Channels.Should().HaveCount(2);
        bound.Channels[1].MaxPlayers.Should().Be(300);
        bound.Channels[0].BusyPercent.Should().Be(70);
        bound.ChannelsAreValid.Should().BeTrue();
        new GameOptions().ChannelsAreValid.Should().BeTrue("none is one channel");
        new GameOptions { Channels = [Entry(1, "a"), Entry(1, "b")] }.ChannelsAreValid.Should().BeFalse("an id twice");
        new GameOptions { Channels = [Entry(1, "")] }.ChannelsAreValid.Should().BeFalse("no name");
        new GameOptions { Channels = [new ChannelEntry { Id = 1, Name = "a", BusyPercent = 0 }] }.ChannelsAreValid.Should().BeFalse();
        new GameOptions { Channels = [Entry(100, "a")] }.ChannelsAreValid.Should().BeFalse();
    }
}
