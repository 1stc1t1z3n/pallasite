using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.Extensions;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Xunit;
using Game.Tests.Extensions;

namespace Game.Tests;

public class CommandReloadTests
{
    [Fact]
    public async Task WhileTheGroupsAreReadAgain_TheOnesFromBeforeAnswerAsync()
    {
        var group = new PermissionGroup { Id = Guid.NewGuid(), Name = "staff", Permissions = ["invisible"] };
        var read = new TaskCompletionSource<IEnumerable<PermissionGroup>>();
        var repository = Substitute.For<ICommandPermissionRepository>();
        repository.GetGroupsAsync().Returns(Task.FromResult<IEnumerable<PermissionGroup>>([group]), read.Task);
        var collection = new ServiceCollection()
            .AddCoreServices(new ConfigurationBuilder().Build())
            .AddGameServices()
            .AddSingleton(Substitute.For<IServerBase>())
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().AddPallasiteDefaults().Build())
            .AddPallasiteTestLogger()
            .UseInMemoryCache();
        collection.Replace(ServiceDescriptor.Singleton(repository));
        await using var services = collection.BuildServiceProvider();
        var commands = services.GetRequiredService<ICommandManager>();
        await commands.ReloadAsync(TestContext.Current.CancellationToken);

        var reload = commands.ReloadAsync(TestContext.Current.CancellationToken);
        commands.HavePerm(group.Id, "invisible").Should().BeTrue("the read has not come back yet");

        read.SetResult([]);
        await reload;
        commands.HavePerm(group.Id, "invisible").Should().BeFalse();
    }
}
