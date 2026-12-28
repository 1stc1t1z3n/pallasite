using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.Auth.Packets;
using Xunit;

namespace HeadlessClient.Tests;

public class PacketLogTests
{
    [Fact]
    public void Redact_LeavesOutPasswordTokenAndXteaKey()
    {
        var login = (LoginRequest)Pallasite.HeadlessClient.HeadlessClient.Redact(new LoginRequest
        {
            Username = "admin", Password = "secret", EncryptKey = [1, 2, 3, 4]
        });
        var success = (LoginSuccess)Pallasite.HeadlessClient.HeadlessClient.Redact(
            new LoginSuccess { Key = 0xC0FFEE, Result = 1 });
        var tokenLogin = (TokenLogin)Pallasite.HeadlessClient.HeadlessClient.Redact(new TokenLogin
        {
            Username = "admin", Key = 0xC0FFEE, Xteakeys = [1, 2, 3, 4]
        });

        login.Username.Should().Be("admin");
        login.Password.Should().Be("***");
        login.EncryptKey.Should().OnlyContain(x => x == 0);
        success.Key.Should().Be(0);
        success.Result.Should().Be(1);
        tokenLogin.Username.Should().Be("admin");
        tokenLogin.Key.Should().Be(0);
        tokenLogin.Xteakeys.Should().OnlyContain(x => x == 0);
    }

    [Fact]
    public async Task PacketLog_KeepsTheLastEntriesUpToItsLimit_AndThePositionToldBeforeThemAsync()
    {
        await using var client = new Pallasite.HeadlessClient.HeadlessClient("bot", TimeSpan.FromSeconds(1)) { PacketLogLimit = 50 };
        client.Log("game", false, new CharacterDetails { Vid = 7, PositionX = 100, PositionY = 200 });

        for (var i = 0; i < client.PacketLogLimit + 1_000; i++) client.Log("game", true, new SelectCharacter { Slot = (byte)(i % 5) });

        client.PacketLog.Should().HaveCount(50);
        ((SelectCharacter)client.PacketLog[^1].Packet).Slot.Should().Be((byte)(1_049 % 5), "the newest stays");
        client.Position.Should().Be((100, 200), "what the server told is not lost with the entry that carried it");

        client.PacketLogLimit = 10;
        client.PacketLog.Should().HaveCount(10);
    }

    [Fact]
    public void Redact_KeepsOtherPacketsAsTheyAre()
    {
        var select = new SelectCharacter { Slot = 2 };

        Pallasite.HeadlessClient.HeadlessClient.Redact(select).Should().BeSameAs(select);
    }
}
