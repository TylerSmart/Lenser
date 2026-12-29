using System.Text.Json;
using App.API.Authentication;
using App.API.Controllers;
using App.API.Hosting;
using App.API.Http;
using App.API.Hubs;
using App.API.Mcp;
using App.Core;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.LiveTail;
using App.Core.Observability;
using App.Data;
using App.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;
using TylerSmart.Lenser.AspNetCore;
using TylerSmart.Lenser.Protocol;

var builder = WebApplication.CreateBuilder(args);

ApiBuildVersion.Initialize(builder.Configuration["App:Version"]);

builder.Host.UseSerilog(
    (context, services, configuration) =>
        configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

builder.Services.AddControllers();

var allowedCorsOrigins = builder
    .Configuration.GetSection("Cors:AllowedOrigins")
    .GetChildren()
    .Select(c => c.Value)
    .Where(v => !string.IsNullOrWhiteSpace(v))
    .Select(v => v!.Trim().TrimEnd('/'))
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy
            .SetIsOriginAllowed(origin =>
            {
                var normalizedOrigin = origin.TrimEnd('/');
                if (allowedCorsOrigins.Contains(normalizedOrigin))
                {
                    return true;
                }

                if (
                    (
                        builder.Environment.IsDevelopment()
                        || builder.Environment.IsEnvironment("Testing")
                    ) && Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                )
                {
                    return DevCorsOriginValidator.IsAllowedDevelopmentOrigin(uri);
                }

                return false;
            })
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });

    options.AddPolicy(
        "LenserIngestCors",
        policy =>
        {
            policy
                .AllowAnyOrigin()
                .WithMethods("POST", "OPTIONS")
                .WithHeaders("Content-Type", "X-Lenser-Key", "Authorization", "traceparent");
        }
    );
});

var openApiEnabled =
    builder.Configuration.GetValue<bool?>("OpenApi:Enabled")
    ?? (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"));

if (openApiEnabled)
{
    builder.Services.AddOpenApi(
        "v1",
        options =>
        {
            options.AddDocumentTransformer(
                (document, context, cancellationToken) =>
                {
                    document.Info.Title = builder.Configuration["App:Name"] ?? "App";
                    document.Info.Version = "v1";
                    document.Servers = [new OpenApiServer { Url = "/api" }];
                    document.Components ??= new OpenApiComponents();
                    document.Components.SecuritySchemes = new Dictionary<
                        string,
                        IOpenApiSecurityScheme
                    >
                    {
                        ["Bearer"] = new OpenApiSecurityScheme
                        {
                            Type = SecuritySchemeType.Http,
                            Scheme = "bearer",
                            BearerFormat = "JWT",
                            Description =
                                "JWT Authorization header using the Bearer scheme. Enter your JWT token to authorize requests across all endpoints.",
                        },
                    };

                    var oidcOptions = builder
                        .Configuration.GetSection(OidcOptions.SectionName)
                        .Get<OidcOptions>();

                    if (oidcOptions?.Enabled == true)
                    {
                        var authEndpoint = !string.IsNullOrWhiteSpace(
                            oidcOptions.AuthorizationEndpoint
                        )
                            ? oidcOptions.AuthorizationEndpoint
                            : (
                                !string.IsNullOrWhiteSpace(oidcOptions.Authority)
                                    ? $"{oidcOptions.Authority}/o/oauth2/v2/auth"
                                    : null
                            );

                        var tokenEndpoint = !string.IsNullOrWhiteSpace(oidcOptions.TokenEndpoint)
                            ? oidcOptions.TokenEndpoint
                            : (
                                !string.IsNullOrWhiteSpace(oidcOptions.Authority)
                                    ? $"{oidcOptions.Authority}/token"
                                    : null
                            );

                        if (
                            Uri.TryCreate(authEndpoint, UriKind.Absolute, out var authUri)
                            && Uri.TryCreate(tokenEndpoint, UriKind.Absolute, out var tokenUri)
                        )
                        {
                            document.Components.SecuritySchemes["OAuth2"] =
                                new OpenApiSecurityScheme
                                {
                                    Type = SecuritySchemeType.OAuth2,
                                    Description =
                                        $"{oidcOptions.ProviderName} OAuth2 / OIDC authentication flow.",
                                    Flows = new OpenApiOAuthFlows
                                    {
                                        AuthorizationCode = new OpenApiOAuthFlow
                                        {
                                            AuthorizationUrl = authUri,
                                            TokenUrl = tokenUri,
                                            Scopes = new Dictionary<string, string>
                                            {
                                                ["openid"] = "OpenID Connect",
                                                ["profile"] = "User Profile",
                                                ["email"] = "User Email",
                                            },
                                        },
                                    },
                                };
                        }
                    }

                    return Task.CompletedTask;
                }
            );

            options.AddOperationTransformer(
                (operation, context, cancellationToken) =>
                {
                    var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                    var hasAuthorize = metadata.OfType<AuthorizeAttribute>().Any();
                    var allowAnonymous = metadata.OfType<AllowAnonymousAttribute>().Any();

                    if (hasAuthorize && !allowAnonymous)
                    {
                        operation.Security ??= [];
                        operation.Security.Add(
                            new OpenApiSecurityRequirement
                            {
                                [new OpenApiSecuritySchemeReference("Bearer", null, null)] = [],
                            }
                        );
                    }

                    return Task.CompletedTask;
                }
            );
        }
    );
}

builder.Services.AddAppForwardedHeaders(builder.Configuration);
builder.Services.AddAppRateLimiting(builder.Configuration);

builder.Services.AddCoreServices();
builder.Services.AddInfrastructureServices(builder.Configuration);
builder.Services.AddDataServices(builder.Configuration);
builder.Services.AddAppAuthentication(builder.Configuration);
builder.Services.AddAppMcpServer(builder.Configuration);
builder.Services.AddSignalR();
builder.Services.AddSingleton<ITelemetryStreamBroadcaster, SignalRTelemetryStreamBroadcaster>();
builder.Services.AddSingleton<ILenserTransport, InProcessSelfMonitorLenserTransport>();
App.Core.Observability.LenserSuppressionScope.OnBeginExternalScope = TylerSmart
    .Lenser
    .Protocol
    .LenserSuppressionScope
    .Begin;
builder.AddLenser(options =>
{
    options.UseCustomTransport = true;
    options.EnableBrowserRelay = false;
    options.AppVersion = ApiBuildVersion.Info.Version;
    options.MetricsSampleIntervalSeconds = 5;
});
builder.Services.AddHostedService<RetentionPurgeBackgroundService>();
builder.Services.AddHostedService<MetricRollupBackgroundService>();
builder.Services.AddHostedService<AlarmEvaluationBackgroundService>();
builder.Services.AddHostedService<ScheduledDigestBackgroundService>();
builder.Services.AddHostedService<SyntheticMonitorBackgroundService>();

// Every other Angular asset is content-hashed and safe to cache forever, while index.html,
// the web manifest, and Angular Service Worker control files keep their names across deploys.
// Without no-cache headers, clients or reverse proxies can serve stale manifests/SW scripts.
// Applies to UseStaticFiles and MapFallbackToFile, which both read these options.
builder.Services.Configure<StaticFileOptions>(options =>
{
    options.ContentTypeProvider = SpaHosting.CreateContentTypeProvider();
    options.OnPrepareResponse = context =>
    {
        if (SpaHosting.ShouldDisableCache(context.File.Name))
        {
            context.Context.Response.Headers.CacheControl = "no-cache, must-revalidate";
        }
    };
});

var app = builder.Build();

if (app.Environment.IsProduction())
{
    JwtSecretValidator.EnsureValidProductionSecret(
        app.Configuration[$"{JwtOptions.SectionName}:Secret"]
    );
    if (
        !string.Equals(
            app.Configuration["UseInMemoryDatabase"],
            "true",
            StringComparison.OrdinalIgnoreCase
        )
        && DataServiceCollectionExtensions.ResolveConfiguredConnectionString(app.Configuration)
            is null
    )
    {
        throw new InvalidOperationException(
            "ConnectionStrings:DefaultConnection (or ConnectionString:Lenser) must be configured in Production."
        );
    }
}

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (db.Database.IsRelational())
    {
        db.Database.Migrate();
    }

    var appService = scope.ServiceProvider.GetRequiredService<IApplicationService>();
    var configuredEnv =
        app.Environment.IsDevelopment() ? ApplicationEnvironment.Development
        : app.Environment.IsStaging() ? ApplicationEnvironment.Staging
        : ApplicationEnvironment.Production;
    await appService.EnsureSystemSelfMonitorSeededAsync(configuredEnv);

    var alarmService = scope.ServiceProvider.GetRequiredService<IAlarmService>();
    await alarmService.EnsureDefaultAlarmPackSeededAsync();
}

app.UseForwardedHeaders();

app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate =
        "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";

    options.GetLevel = (httpContext, _, exception) =>
        exception is not null
        || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError
            ? LogEventLevel.Error
        : httpContext.Response.StatusCode >= StatusCodes.Status400BadRequest ? LogEventLevel.Warning
        : HttpMethods.IsGet(httpContext.Request.Method) ? LogEventLevel.Debug
        : LogEventLevel.Information;

    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        diagnosticContext.Set("TraceIdentifier", httpContext.TraceIdentifier);
        diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);
        diagnosticContext.Set("RequestScheme", httpContext.Request.Scheme);
    };
});

app.UseMiddleware<ApiVersionHeaderMiddleware>();
app.UseExceptionHandler();

var hasHttpsUrl =
    builder
        .Configuration["ASPNETCORE_URLS"]
        ?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(url => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) == true;

if (hasHttpsUrl)
{
    app.UseHttpsRedirection();
}

var serveSpa = SpaHosting.HasIndexHtml(app.Environment.WebRootPath);
if (serveSpa)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseRouting();

if (openApiEnabled)
{
    app.MapOpenApi("/api/openapi/{documentName}.json").AllowAnonymous();

    app.MapScalarApiReference(
            "/api/scalar",
            options =>
            {
                options.WithOpenApiRoutePattern("/api/openapi/{documentName}.json");
                options.WithTitle(builder.Configuration["App:Name"] ?? "App");
                options.PersistentAuthentication = true;
                options.Authentication = new ScalarAuthenticationOptions
                {
                    PreferredSecuritySchemes = ["Bearer"],
                };

                var oidcConfig = builder
                    .Configuration.GetSection(OidcOptions.SectionName)
                    .Get<OidcOptions>();

                if (oidcConfig?.Enabled == true)
                {
                    options.AddAuthorizationCodeFlow(
                        "OAuth2",
                        flow =>
                        {
                            flow.ClientId = oidcConfig.ClientId;
                            flow.SelectedScopes = ["openid", "profile", "email"];
                            flow.Pkce = Pkce.Sha256;
                        }
                    );
                }
            }
        )
        .AllowAnonymous();
}

app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapGroup("/api").MapControllers();

app.MapPost(
        "/api/_lenser/ingest",
        async (
            HttpContext httpContext,
            LenserTelemetryQueue queue,
            IOptions<LenserOptions> lenserOptions,
            CancellationToken cancellationToken
        ) =>
        {
            const int maxRelayBytes = 512 * 1024;
            if (httpContext.Request.ContentLength is > maxRelayBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            var origin = httpContext.Request.Headers.Origin.ToString();
            if (!string.IsNullOrWhiteSpace(origin))
            {
                var normalizedOrigin = origin.Trim().TrimEnd('/');
                if (!Uri.TryCreate(normalizedOrigin, UriKind.Absolute, out var originUri))
                {
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                }

                var isSameAuthority = string.Equals(
                    originUri.Authority,
                    httpContext.Request.Host.Value,
                    StringComparison.OrdinalIgnoreCase
                );
                var isAllowedOrigin =
                    isSameAuthority
                    || allowedCorsOrigins.Contains(normalizedOrigin)
                    || (
                        (
                            app.Environment.IsDevelopment()
                            || app.Environment.IsEnvironment("Testing")
                        ) && DevCorsOriginValidator.IsAllowedDevelopmentOrigin(originUri)
                    );
                if (!isAllowedOrigin)
                {
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                }
            }

            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            var totalBytes = 0;
            while (true)
            {
                var read = await httpContext.Request.Body.ReadAsync(chunk, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                totalBytes += read;
                if (totalBytes > maxRelayBytes)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
            }

            if (buffer.Length == 0)
            {
                return Results.BadRequest(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status400BadRequest,
                        Title = "Empty telemetry payload",
                        Detail = "Request body cannot be empty.",
                    }
                );
            }

            buffer.Position = 0;
            LenserBatchPayload? payload;
            try
            {
                payload = await JsonSerializer.DeserializeAsync<LenserBatchPayload>(
                    buffer,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web),
                    cancellationToken
                );
            }
            catch (JsonException)
            {
                return Results.BadRequest(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status400BadRequest,
                        Title = "Invalid telemetry payload",
                        Detail = "Request body is not valid JSON.",
                    }
                );
            }

            if (payload is null)
            {
                return Results.Accepted(value: new { accepted = true });
            }

            var totalItems =
                (payload.Requests?.Count ?? 0)
                + (payload.Spans?.Count ?? 0)
                + (payload.Logs?.Count ?? 0)
                + (payload.Exceptions?.Count ?? 0)
                + (payload.Metrics?.Count ?? 0)
                + (payload.WebVitals?.Count ?? 0);
            if (totalItems > 250)
            {
                return Results.BadRequest(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status400BadRequest,
                        Title = "Telemetry batch too large",
                        Detail = "Browser relay batch exceeds maximum of 250 items.",
                    }
                );
            }

            var opts = lenserOptions.Value;
            var clientIp = IngestController.ResolveClientIp(httpContext);
            var userAgent = httpContext.Request.Headers.UserAgent.FirstOrDefault();

            if (payload.Spans is { Count: > 0 })
            {
                foreach (var span in payload.Spans)
                {
                    queue.EnqueueSpan(span);
                }
            }

            if (payload.Logs is { Count: > 0 })
            {
                foreach (var log in payload.Logs)
                {
                    queue.EnqueueLog(log);
                }
            }

            if (payload.Exceptions is { Count: > 0 })
            {
                foreach (var ex in payload.Exceptions)
                {
                    queue.EnqueueException(
                        ex with
                        {
                            SourceRole = LenserSourceRole.AngularClient,
                            ClientIp = ex.ClientIp ?? clientIp,
                            UserAgent = ex.UserAgent ?? userAgent,
                            AppVersion = ex.AppVersion ?? payload.AppVersion ?? opts.AppVersion,
                        }
                    );
                }
            }

            if (payload.WebVitals is { Count: > 0 })
            {
                foreach (var vital in payload.WebVitals)
                {
                    queue.EnqueueWebVitals(vital);
                }
            }

            return Results.Accepted(value: new { accepted = true });
        }
    )
    .AllowAnonymous()
    .RequireRateLimiting(RateLimitPolicies.TelemetryIngest)
    .WithMetadata(new RequestSizeLimitAttribute(512 * 1024))
    .ExcludeFromDescription();

app.MapHub<TelemetryHub>("/api/hubs/telemetry");

app.MapGet("/version", () => Results.Ok(ApiBuildVersion.Info))
    .AllowAnonymous()
    .RequireRateLimiting(RateLimitPolicies.TelemetryIngest)
    .ExcludeFromDescription();

app.MapMcpOAuthDiscoveryEndpoints();

app.MapMcp("/api/mcp")
    .RequireAuthorization(
        App.API.Authentication.AuthenticationServiceCollectionExtensions.McpAuthorizationPolicy
    )
    .RequireRateLimiting(RateLimitPolicies.Mcp)
    .ExcludeFromDescription();

app.MapMethods(
        "/api/mcp",
        [HttpMethods.Get, HttpMethods.Head, HttpMethods.Delete],
        (HttpContext context) =>
        {
            context.Response.Headers.Allow = HttpMethods.Post;
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }
    )
    .RequireAuthorization(
        App.API.Authentication.AuthenticationServiceCollectionExtensions.McpAuthorizationPolicy
    )
    .RequireRateLimiting(RateLimitPolicies.Mcp)
    .ExcludeFromDescription();

if (serveSpa)
{
    app.MapFallbackToFile("{*path:regex(^(?!api(?:/|$)).*)}", "index.html");
}

app.Run();

public partial class Program;
