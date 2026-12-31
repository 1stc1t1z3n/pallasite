using AwesomeAssertions;
using Game.Tests.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.Extensions;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>The play time is counted from the accepted entry, on the entity, and each count moves the start</summary>
public sealed class PlayTimeCountTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _time = new();
    private readonly ServiceProvider _services;
    private readonly PlayerEntity _player;

    public PlayTimeCountTests()
    {
        var cache = Substitute.For<ICacheManager>();

        _services = new ServiceCollection()
            .AddCoreServices(new ConfigurationBuilder().Build())
            .AddGameServices()
            .AddSingleton(Substitute.For<IServerBase>())
            .AddPallasiteTestLogger()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder()
                .AddPallasiteDefaults()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "Database:Provider", "sqlite" },
                    { "Database:ConnectionString", "Data Source=play_time.db" },
                })
                .Build())
            .Replace(new ServiceDescriptor(typeof(ICacheManager), _ => cache, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(IFileProvider), _ => Substitute.For<IFileProvider>(),
                ServiceLifetime.Singleton))
            .BuildServiceProvider();

        var connection = Substitute.For<IGameConnection>();
        connection.Server.Clock.Returns(new ServerClock(_time));
        _player = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = 1, Name = "Tempo", Level = 1, Empire = EEmpire.CHUNJO }, connection);
        connection.Player.Returns(_player);
    }

    [Fact]
    public async Task AnEntryThatWasNotAccepted_CountsNothingAsync()
    {
        _time.Advance(TimeSpan.FromHours(1)); // the server has been up for an hour

        await _player.CalculatePlayedTimeAsync();

        _player.Player.PlayTime.Should().Be(0);
    }

    [Fact]
    public async Task AnAcceptedEntry_CountsOnlyWhatCameAfterItAsync()
    {
        _time.Advance(TimeSpan.FromHours(1));
        _player.PlayTimeCountedTo = _player.Connection.Server.Clock.Elapsed; // what the EnterGame sets
        _time.Advance(TimeSpan.FromSeconds(3));

        await _player.CalculatePlayedTimeAsync();

        TimeSpan.FromMilliseconds(_player.Player.PlayTime).Should().Be(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task SecondCount_AddsOnlyTheTimeSinceTheFirstAsync()
    {
        _player.PlayTimeCountedTo = TimeSpan.Zero;
        _time.Advance(TimeSpan.FromHours(1));
        await _player.CalculatePlayedTimeAsync();
        _time.Advance(TimeSpan.FromMinutes(5));
        await _player.CalculatePlayedTimeAsync();

        TimeSpan.FromMilliseconds(_player.Player.PlayTime).Should().Be(TimeSpan.FromMinutes(65));
    }

    public async ValueTask DisposeAsync()
    {
        _player.Dispose();
        await _services.DisposeDrainedAsync();
    }
}
