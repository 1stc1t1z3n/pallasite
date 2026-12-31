using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.Game;
using Pallasite.Game.Lands;
using Xunit;

namespace Game.Tests;

public class LandChangeBeforeTheTickTests
{
    [Fact]
    public void AGuildChangeThatComesBeforeTheFirstTick_WaitsForIt()
    {
        var simulation = new SimulationThread(); // the server is starting: no tick yet, and the start reads the plots itself
        var lands = new LandService(NullLogger<LandService>.Instance, Substitute.For<IFileProvider>(), Substitute.For<IServiceProvider>(),
            Substitute.For<IServiceScopeFactory>(), simulation: simulation);

        lands.OnGuildChanged(1);

        simulation.Posted.Should().ContainSingle();
    }
}
