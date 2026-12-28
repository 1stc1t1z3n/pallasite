using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Pallasite.Management;

/// <summary>A piece of the management API that a process brings along (the auth server, the game server)</summary>
public interface IManagementModule
{
    void Map(ManagementRoutes routes);
}

/// <summary>The scope and the biggest body a route accepts; the server enforces both before the handler runs</summary>
internal sealed record RouteLimits(ManagementScope Scope, int MaxBody);

/// <summary>What a handler gets: the request and a scope of the services of the process (never of the world: that is the tick's)</summary>
public readonly record struct ManagementCall(HttpContext Http, IServiceProvider Services)
{
    public CancellationToken Token => Http.RequestAborted;
}

public sealed class ManagementRoutes
{
    public const string Prefix = "/management/v1";
    private const int DefaultMaxBody = 1024;

    private readonly IEndpointRouteBuilder _app;
    private readonly IServiceProvider _root;

    private readonly HandlerFailures _failures;

    internal ManagementRoutes(IEndpointRouteBuilder app, IServiceProvider root, TimeProvider time)
    {
        _failures = new HandlerFailures(root.GetRequiredService<ILoggerFactory>().CreateLogger<ManagementRoutes>(), time);
        _app = app;
        _root = root;
    }

    public void Get(string path, ManagementScope scope, Func<ManagementCall, Task<IResult>> handler) =>
        Map(_app.MapGet, path, scope, DefaultMaxBody, handler);

    public void Post(string path, ManagementScope scope, Func<ManagementCall, Task<IResult>> handler, int maxBody = DefaultMaxBody) =>
        Map(_app.MapPost, path, scope, maxBody, handler);

    public void Put(string path, ManagementScope scope, Func<ManagementCall, Task<IResult>> handler, int maxBody = DefaultMaxBody) =>
        Map(_app.MapPut, path, scope, maxBody, handler);

    private void Map(Func<string, Delegate, RouteHandlerBuilder> map, string path, ManagementScope scope, int maxBody,
        Func<ManagementCall, Task<IResult>> handler)
    {
        map(Prefix + path, async (HttpContext http) =>
        {
            await using var services = _root.CreateAsyncScope();
            try
            {
                return await handler(new ManagementCall(http, services.ServiceProvider));
            }
            catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
            {
                return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
            }
            catch (Exception e)
            {
                // this HTTP has no log providers: unsaid here, the failure is a bare 500 and nothing anywhere. The route, not the path: no ids
                _failures.Log(http.Request.Method, Prefix + path, e);
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }
        }).WithMetadata(new RouteLimits(scope, maxBody));
    }
}

/// <summary>
/// The log line of a handler that failed: the types and the stacks of the exception and of its inner ones, never a message (it may hold
/// an email, a name or a database host), with a database error's code. At most one in <see cref="Every"/>, with the number of the others
/// </summary>
internal sealed class HandlerFailures(ILogger logger, TimeProvider time)
{
    internal static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private long? _said;
    private int _others;

    public void Log(string method, string route, Exception exception)
    {
        int others;
        lock (_lock)
        {
            if (_said is { } said && time.GetElapsedTime(said) < Every)
            {
                _others++;
                return;
            }

            (_said, others, _others) = (time.GetTimestamp(), _others, 0);
        }

        var types = new StringBuilder();
        var stacks = new StringBuilder();
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (types.Length > 0) types.Append(" < ");
            types.Append(e.GetType().FullName);
            if (Code(e) is { } code) types.Append(CultureInfo.InvariantCulture, $" (code {code})");
            stacks.AppendLine().Append(e.GetType().Name).AppendLine(":").Append(e.StackTrace);
        }

        logger.LogError("Management request {Method} {Route} failed: {Types}; {Others} more since the last such line{Stacks}",
            method, route, types.ToString(), others, stacks.ToString());
    }

    /// <summary>The number a database gives its error: each provider names it its own way</summary>
    private static object? Code(Exception e) => e is not DbException db ? null
        : db.GetType().GetProperty("Number")?.GetValue(db) ?? db.GetType().GetProperty("SqliteErrorCode")?.GetValue(db) ?? db.SqlState;
}

public static class ManagementJson
{
    /// <summary>A missing entity: 404 with a stable code, so a client can tell it from a missing route (an empty 404)</summary>
    public static IResult NotFound(string code) => Results.Json(new { error = code }, Strict, statusCode: StatusCodes.Status404NotFound);

    /// <summary>The same strict reading as the signed commands: no unknown or repeated members, no depth</summary>
    public static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowOutOfOrderMetadataProperties = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 8,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>The body as <typeparamref name="T"/>, or null if it is not valid (the limit was set by the route)</summary>
    public static async Task<T?> ReadAsync<T>(HttpContext http) where T : class
    {
        ArgumentNullException.ThrowIfNull(http);
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(http.Request.Body, Strict, http.RequestAborted);
        }
        catch (Exception e) when (e is JsonException or BadHttpRequestException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static void Limit(HttpContext http, int max)
    {
        var feature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false }) feature.MaxRequestBodySize = max;
    }
}
