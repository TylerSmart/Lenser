using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using TylerSmart.Lenser.Protocol;

namespace TylerSmart.Lenser.Agent;

public static class AgentRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static string ResolveAgentVersion()
    {
        var envVersion = Environment.GetEnvironmentVariable("APP_VERSION")?.Trim();
        if (!string.IsNullOrWhiteSpace(envVersion) && !IsHexSha(envVersion))
        {
            var normalized = envVersion.TrimStart('v', 'V');
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                return normalized;
            }
        }

        return typeof(AgentRunner).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    private static bool IsHexSha(string value)
    {
        if (value.Length < 7)
        {
            return false;
        }

        foreach (var ch in value)
        {
            var isHex =
                (ch is >= '0' and <= '9') || (ch is >= 'a' and <= 'f') || (ch is >= 'A' and <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    public static async Task<bool> RunOnceAsync(
        AgentOptions options,
        HttpClient httpClient,
        LenserHardwareSampler sampler,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(sampler);

        if (!options.IsValid)
        {
            throw new InvalidOperationException(
                "Both Endpoint (--endpoint / LENSER_ENDPOINT) and IngestionKey (--key / LENSER_INGESTION_KEY) are required."
            );
        }

        var agentVersion = ResolveAgentVersion();
        var result = await sampler.SampleAsync(includeDotNetRuntime: false, cancellationToken);
        var host = new LenserHostPayload(
            HostName: options.HostName,
            InstanceId: options.InstanceId,
            Role: LenserHostRole.HostAgent,
            OsDescription: RuntimeInformation.OSDescription,
            Architecture: RuntimeInformation.OSArchitecture.ToString(),
            CpuModel: result.CpuModel,
            LogicalCores: Environment.ProcessorCount,
            TotalMemoryMb: result.TotalMemoryMb,
            GpuSummaryJson: result.GpuSummaryJson,
            SdkVersion: $"lenser-agent/{agentVersion}"
        );

        var batch = new LenserBatchPayload(
            AppVersion: agentVersion,
            Host: host,
            Metrics: [result.Sample]
        );

        var targetUrl = $"{options.Endpoint.TrimEnd('/')}/api/ingest";
        using var request = new HttpRequestMessage(HttpMethod.Post, targetUrl)
        {
            Content = JsonContent.Create(batch, options: JsonOptions),
        };
        request.Headers.TryAddWithoutValidation("X-Lenser-Key", options.IngestionKey);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        return response.IsSuccessStatusCode;
    }

    public static async Task RunLoopAsync(
        AgentOptions options,
        HttpClient httpClient,
        LenserHardwareSampler sampler,
        CancellationToken cancellationToken = default
    )
    {
        var failureStreak = 0;
        var interval = TimeSpan.FromSeconds(options.IntervalSeconds);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var ok = await RunOnceAsync(options, httpClient, sampler, cancellationToken);
                if (ok)
                {
                    failureStreak = 0;
                }
                else
                {
                    failureStreak++;
                    await Console.Error.WriteLineAsync(
                        $"[{DateTimeOffset.UtcNow:O}] Lenser ingest returned non-success status."
                    );
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                failureStreak++;
                await Console.Error.WriteLineAsync(
                    $"[{DateTimeOffset.UtcNow:O}] Lenser agent error: {ex.Message}"
                );
            }

            var backoffSeconds =
                failureStreak == 0
                    ? 0
                    : Math.Min(120, (int)Math.Pow(2, Math.Min(failureStreak, 6)));
            var wait =
                backoffSeconds > options.IntervalSeconds
                    ? TimeSpan.FromSeconds(backoffSeconds)
                    : interval;

            try
            {
                await Task.Delay(wait, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
