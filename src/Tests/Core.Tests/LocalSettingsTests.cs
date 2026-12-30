using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite;
using Xunit;

namespace Core.Tests;

public sealed class LocalSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("local-settings").FullName;
    private readonly string _was = Directory.GetCurrentDirectory();

    public void Dispose()
    {
        Directory.SetCurrentDirectory(_was); // CreateBuilder moves it to the program's folder
        Directory.Delete(_dir, true);
    }

    private void Write(string file, string text) => File.WriteAllText(Path.Combine(_dir, file), text);

    [Fact]
    public void TheLocalFileWinsOverTheShippedFilesAndLosesToTheCommandLine()
    {
        Write("appsettings.json", """{"A":"shipped","B":"shipped","C":"shipped"}""");
        Write("appsettings.Production.json", """{"A":"environment","B":"environment"}""");
        Write(LocalSettings.FileName, """{"A":"local","B":"local"}""");

        var builder = PallasiteHost.CreateBuilder([$"--contentRoot={_dir}", "--environment=Production", "--B=line"]);

        (builder.Configuration["A"], builder.Configuration["B"], builder.Configuration["C"]).Should().Be(("local", "line", "shipped"));
    }

    [Fact]
    public void AFaultStopsTheStartWithTheNameAndTheLine_AndNoValue()
    {
        Write(LocalSettings.FileName, "{\n  \"Password\": \"hidden\"\n  \"B\": 1\n}");

        var start = () => PallasiteHost.CreateBuilder([$"--contentRoot={_dir}"]);

        start.Should().Throw<ServerStartException>().Which.Message.Should().StartWith("appsettings.local.json, line 3:").And.NotContain("hidden");
    }

    [Fact]
    public void AFileThatCannotBeOpenedStopsTheStartWithItsName()
    {
        Write(LocalSettings.FileName, "{}");
        using var held = new FileStream(Path.Combine(_dir, LocalSettings.FileName), FileMode.Open, FileAccess.Read, FileShare.None);

        var start = () => PallasiteHost.CreateBuilder([$"--contentRoot={_dir}"]);

        start.Should().Throw<ServerStartException>().Which.Message.Should().Be("appsettings.local.json: the file cannot be read");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ItsPresenceIsOneLineOfTheLogAsync(bool there)
    {
        if (there) Write(LocalSettings.FileName, """{"A":"hidden"}""");
        var said = new List<string>();
        var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = _dir });
        using var lines = new Lines(said);
        builder.Logging.ClearProviders().AddProvider(lines);
        builder.AddLocalSettings();
        using var host = builder.Build();

        foreach (var service in host.Services.GetServices<IHostedService>()) await service.StartAsync(TestContext.Current.CancellationToken);

        if (there) said.Should().ContainSingle().Which.Should().Contain(LocalSettings.FileName).And.NotContain("hidden");
        else said.Should().BeEmpty();
    }

    private sealed class Lines(List<string> said) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => said.Add(formatter(state, exception));
        public void Dispose() { }
    }
}
