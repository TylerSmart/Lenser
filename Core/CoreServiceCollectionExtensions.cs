using App.Core.Authentication;
using App.Core.LiveTail;
using App.Core.Retention;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace App.Core;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddCoreServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.TryAddSingleton<ITelemetryStreamBroadcaster, NoOpTelemetryStreamBroadcaster>();
        services.TryAddSingleton<IRoleCatalog, LenserRoleCatalog>();
        services.TryAddSingleton<IRetentionPurgeSignal, RetentionPurgeSignal>();

        return services;
    }
}
