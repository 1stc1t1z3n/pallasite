using Pallasite.API.Extensions;
using Pallasite.API;
using Pallasite.Auth.Email;
using Pallasite.API.PluginTypes;
using Pallasite.Auth.Persistence.Extensions;
using Pallasite.Caching.Extensions;
using Pallasite.Extensions;
using Pallasite.Management;

namespace Pallasite.Auth.Extensions;

public static class ServiceExtensions
{
    public static IServiceCollection AddAuthServices(this IServiceCollection services)
    {
        services.AddPacketProvider<AuthPacketLocationProvider>(HostingOptions.MODE_AUTH);
        services.KeepLastValidOptions<HostingOptions>(); // a refused reload keeps the values before it
        services.AddOptions<HostingOptions>(HostingOptions.MODE_AUTH).BindOptions("Hosting")
            .ConfigureCipher(HostingOptions.MODE_AUTH)
            .Validate(o => HostingOptions.IsAddress(o.IpAddress), HostingOptions.IpAddressError)
            .Validate(o => HostingOptions.IsAddress(o.AdvertisedIpAddress), HostingOptions.AdvertisedIpAddressError)
            .Validate(o => o.LoginLimitsAreValid, HostingOptions.LoginLimitsError)
            .Validate(o => o.MaxQueuedSendBytesIsValid, HostingOptions.MaxQueuedSendBytesError)
            .Validate(o => o.MinClientVersionIsValid, HostingOptions.MinClientVersionError).ValidateOnStart();
        services.AddAuthDatabase();
        services.AddSingleton<PasswordChecks>();
        services.AddSingleton<PasswordRehash>();
        services.AddSingleton(provider => new SlowLogins(provider.GetRequiredService<ILogger<PacketHandlers.LoginRequestHandler>>(), provider.GetService<TimeProvider>()));
        services.AddManagement();
        services.AddSingleton<IManagementModule, AuthManagementModule>();
        services.AddSingleton<IManagementModule, AuthSiteAccountsModule>();
        services.AddSingleton<IEmailSender>(provider => provider.GetRequiredService<IConfiguration>()["Email:Folder"] is { Length: > 0 }
            ? ActivatorUtilities.CreateInstance<FolderEmailSender>(provider) : ActivatorUtilities.CreateInstance<SmtpEmailSender>(provider));
        services.AddHostedService<EmailOutboxWorker>();
        services.AddSingleton<AccountErasureWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<AccountErasureWorker>());
        services.AddSingleton<AccountLoginRecorder>();
        services.AddHostedService(provider => provider.GetRequiredService<AccountLoginRecorder>());
        services.AddScoped<CacheStaffAccounts>();
        services.AddSingleton(provider => new DeleteCodeAttempts(provider.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddScoped<IDeleteCodeChecker, DeleteCodeVerifier>();
        services.AddPallasiteCaching();
        services.Scan(scan =>
        {
            scan.FromAssemblyOf<AuthServer>()
                .AddClasses(classes => classes.AssignableTo<IPacketHandler>())
                .AsImplementedInterfaces()
                .WithScopedLifetime();
        });

        return services;
    }
}
