using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.PacketHandlers.Select;

namespace Game.Tests;

/// <summary>Every refused create answers: 1 when the name is taken (also by a create that raced it), 0 for every other refusal</summary>
public class CreateCharacterAnswerTests
{
    private readonly IPlayerManager _players = Substitute.For<IPlayerManager>();
    private readonly IGameConnection _connection = Substitute.For<IGameConnection>();

    public CreateCharacterAnswerTests() => _connection.AccountId.Returns(Guid.NewGuid());

    private async Task<byte> CreateAsync(string name = "Caixa", EPlayerClassGendered look = EPlayerClassGendered.WARRIOR_MALE)
    {
        await new CreateCharacterHandler(NullLogger<CreateCharacterHandler>.Instance, Substitute.For<IWorld>(), _players)
            .ExecuteAsync(new GamePacketContext<CreateCharacter>(new CreateCharacter { Slot = 2, Name = name, Class = look }, _connection),
                TestContext.Current.CancellationToken);
        _connection.DidNotReceive().Send(Arg.Any<CreateCharacterSuccess>());
        var sent = _connection.ReceivedCalls().Select(c => c.GetArguments().FirstOrDefault()).OfType<CreateCharacterFailure>().ToArray();
        sent.Should().ContainSingle();
        return sent[0].Error;
    }

    [Fact]
    public async Task ANameTakenByARacingCreate_IsOneAsync()
    {
        _players.CreateAsync(Arg.Any<Guid>(), 2, "Caixa", Arg.Any<EPlayerClassGendered>(), Arg.Any<byte>())
            .ThrowsAsync(new NameInUseException());
        (await CreateAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ASlotTakenByARacingCreate_IsZeroAsync()
    {
        _players.CreateAsync(Arg.Any<Guid>(), 2, "Caixa", Arg.Any<EPlayerClassGendered>(), Arg.Any<byte>())
            .ThrowsAsync(new SlotInUseException());
        (await CreateAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ASlotNotFree_OrNoKingdom_IsZeroAsync()
    {
        _players.CreateAsync(Arg.Any<Guid>(), 2, "Caixa", Arg.Any<EPlayerClassGendered>(), Arg.Any<byte>())
            .Returns((PlayerData?)null);
        (await CreateAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ATakenName_WithASlotNotFreeOrNoKingdom_IsZero_TheNameIsNotToldAsync()
    {
        _players.IsNameInUseAsync("Caixa").Returns(true);
        _players.CreateAsync(Arg.Any<Guid>(), 2, "Caixa", Arg.Any<EPlayerClassGendered>(), Arg.Any<byte>())
            .Returns((PlayerData?)null);
        (await CreateAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ANameTheGameDoesNotAllow_IsZeroAsync() => (await CreateAsync("a")).Should().Be(0);

    [Theory]
    [InlineData(9)]
    [InlineData(255)]
    public async Task AClassThatDoesNotExist_IsZero_AndNothingIsCreatedAsync(byte look)
    {
        (await CreateAsync(look: (EPlayerClassGendered)look)).Should().Be(0);
        await _players.DidNotReceiveWithAnyArgs().CreateAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task BeforeTheLogin_IsZero_AndTheConnectionClosesAsync()
    {
        _connection.AccountId.Returns((Guid?)null);
        (await CreateAsync()).Should().Be(0);
        _connection.Received(1).Close();
    }
}
