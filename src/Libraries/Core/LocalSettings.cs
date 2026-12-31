using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Pallasite;

/// <summary>
/// <c>appsettings.local.json</c>: the owner's own settings, beside the other settings files and read after them, so an update that replaces the shipped
/// files leaves them. Environment variables and the command line still come last. No build, download or image ships one
/// </summary>
public static class LocalSettings
{
    public const string FileName = "appsettings.local.json";

    /// <summary>The path of the local file beside <paramref name="settings"/>, for who reads a settings file by its path</summary>
    public static string Beside(string settings) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settings))!, FileName);

    /// <exception cref="ServerStartException">The file is there and cannot be read</exception>
    public static void AddLocalSettings(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var sources = builder.Configuration.Sources;
        // right after appsettings.{environment}.json, with its folder and its reload
        var last = sources.OfType<JsonConfigurationSource>().Last(s => s.Path?.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) == true);
        var local = new JsonConfigurationSource { FileProvider = last.FileProvider, Path = FileName, Optional = true, ReloadOnChange = last.ReloadOnChange };
        try
        {
            sources.Insert(sources.IndexOf(last) + 1, local);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // the line only: the parser's message may quote a value
            var why = e.InnerException?.InnerException is System.Text.Json.JsonException { LineNumber: { } n } ? $", line {n + 1}: the file is not valid JSON settings" : ": the file cannot be read";
            throw new ServerStartException(FileName + why, e);
        }

        if (local.FileProvider?.GetFileInfo(FileName).Exists == true) builder.Services.AddHostedService(p => new Notice(p.GetRequiredService<ILogger<Notice>>()));
    }

    private sealed class Notice(ILogger<Notice> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            logger.LogInformation("Settings are also read from {File}", FileName);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
