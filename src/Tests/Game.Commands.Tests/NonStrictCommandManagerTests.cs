using System.Net;
using AwesomeAssertions;
using Game.Commands.Tests.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Commands;
using Pallasite.Game.Persistence.Entities;

namespace Game.Commands.Tests;

public class NonStrictCommandManagerTests
{
    private readonly ICommandManager _commandManager;
    private readonly IGameConnection _connection;
    private readonly List<string> _chatInfos = new();

    public NonStrictCommandManagerTests()
    {
        var services = new ServiceCollection()
            .AddSingleton(_ =>
            {
                var conn = Substitute.For<IGameConnection>();
                var player = Substitute.For<IPlayerEntity>();
                player.Groups.Returns([PermGroup.OperatorGroup]);
                player.Connection.Returns(conn);
                conn.When(x => x.Send(Arg.Any<ChatOutcoming>()))
                    .Do(info => _chatInfos.Add(info.Arg<ChatOutcoming>()!.Message));
                conn.Player.Returns(player);
                conn.BoundIpAddress.Returns(IPAddress.Loopback);
                return conn;
            })
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddGameCommands()
            .AddPallasiteTestLogger()
            .BuildServiceProvider();
        _commandManager = services.GetRequiredService<ICommandManager>();
        _connection = services.GetRequiredService<IGameConnection>();
    }

    [Fact]
    public async Task InvalidCommand_NonStrictModeAsync()
    {
        _commandManager.Register(typeof(SetJobCommand).Namespace!, typeof(SetJobCommand).Assembly);
        await _commandManager.HandleAsync(_connection, "/setjob b");

        _chatInfos.Should().BeEquivalentTo([CommandTexts.InvalidArguments.Format(Language.Pt), "  value pos. 0    Required."]);
    }

    /// <summary>The client sends some names with capitals; the right of a group is asked by the registered name</summary>
    [Theory]
    [InlineData("/SetJob b", true)]
    [InlineData("/SETJOB b", false)]
    public async Task ACommandName_IsTakenWithoutCaseAsync(string line, bool allowed)
    {
        var group = Guid.NewGuid();
        _connection.Player!.Groups.Returns([group]);
        _commandManager.Groups[group] = new PermissionGroup { Id = group, Name = "g", Permissions = allowed ? ["setjob"] : [] };
        _commandManager.Register(typeof(SetJobCommand).Namespace!, typeof(SetJobCommand).Assembly);

        await _commandManager.HandleAsync(_connection, line);

        _chatInfos[0].Should().Be((allowed ? CommandTexts.InvalidArguments : CommandTexts.NoPermission).Format(Language.Pt));
    }
}