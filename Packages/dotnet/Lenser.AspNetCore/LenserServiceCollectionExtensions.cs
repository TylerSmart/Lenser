using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog.Core;

namespace TylerSmart.Lenser.AspNetCore;

public static class LenserServiceCollectionExtensions
{
    public static WebApplicationBuilder AddLenser(
        this WebApplicationBuilder builder,
        Action<LenserOptions>? configure = null
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddLenser(builder.Configuration, configure);
        return builder;
    }

    public static IServiceCollection AddLenser(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<LenserOptions>? configure = null
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var bound = new LenserOptions();
        configuration.GetSection(LenserOptions.SectionName).Bind(bound);
        configure?.Invoke(bound);

        // Safe No-Op Guarantee when unconfigured
        if (!bound.IsConfigured)
        {
            return services;
        }

        services.Configure<LenserOptions>(opts =>
        {
            configuration.GetSection(LenserOptions.SectionName).Bind(opts);
            configure?.Invoke(opts);
        });

        services.AddHttpClient("LenserSdkInternal");
        services.AddSingleton<LenserTelemetryQueue>();
        services.AddSingleton<LenserLogDeduplicator>();
        services.TryAddSingleton<ILenserTransport, HttpLenserTransport>();

        services.AddSingleton<ILogEventSink, LenserSerilogSink>();
        services.AddSingleton<ILoggerProvider, LenserLoggerProvider>();
        services.AddSingleton<IStartupFilter, LenserStartupFilter>();

        services.AddSingleton<LenserBatchShipperService>();
        services.AddHostedService(sp => sp.GetRequiredService<LenserBatchShipperService>());
        services.AddHostedService<LenserDiagnosticObserver>();

        return services;
    }
}
