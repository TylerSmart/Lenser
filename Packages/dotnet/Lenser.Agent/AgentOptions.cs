namespace TylerSmart.Lenser.Agent;

public sealed record AgentOptions
{
    public string Endpoint { get; init; } = string.Empty;

    public string IngestionKey { get; init; } = string.Empty;

    public string HostName { get; init; } = Environment.MachineName;

    public string InstanceId { get; init; } = BuildDefaultInstanceId();

    public int IntervalSeconds { get; init; } = 15;

    public bool RunOnce { get; init; }

    public bool ShowHelp { get; init; }

    public bool IsValid =>
        !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(IngestionKey);

    public static AgentOptions Parse(string[] args, Func<string, string?>? getEnv = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;

        var endpoint = getEnv("LENSER_ENDPOINT") ?? string.Empty;
        var key = getEnv("LENSER_INGESTION_KEY") ?? string.Empty;
        var hostName = getEnv("LENSER_HOST_NAME");
        if (string.IsNullOrWhiteSpace(hostName))
        {
            hostName = Environment.MachineName;
        }

        var instanceId = getEnv("LENSER_INSTANCE_ID");
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            instanceId = BuildDefaultInstanceId();
        }

        var intervalSeconds = 15;
        if (int.TryParse(getEnv("LENSER_INTERVAL_SECONDS"), out var envInterval))
        {
            intervalSeconds = envInterval;
        }

        var runOnce = false;
        var showHelp = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--help" or "-h":
                    showHelp = true;
                    break;
                case "--once":
                    runOnce = true;
                    break;
                case "--endpoint" when i + 1 < args.Length:
                    endpoint = args[++i];
                    break;
                case "--key" when i + 1 < args.Length:
                    key = args[++i];
                    break;
                case "--host-name" when i + 1 < args.Length:
                    hostName = args[++i];
                    break;
                case "--instance-id" when i + 1 < args.Length:
                    instanceId = args[++i];
                    break;
                case "--interval-seconds" when i + 1 < args.Length:
                    if (int.TryParse(args[++i], out var parsedInterval))
                    {
                        intervalSeconds = parsedInterval;
                    }
                    break;
            }
        }

        return new AgentOptions
        {
            Endpoint = endpoint.Trim().TrimEnd('/'),
            IngestionKey = key.Trim(),
            HostName = string.IsNullOrWhiteSpace(hostName)
                ? Environment.MachineName
                : hostName.Trim(),
            InstanceId = string.IsNullOrWhiteSpace(instanceId)
                ? BuildDefaultInstanceId()
                : instanceId.Trim(),
            IntervalSeconds = Math.Clamp(intervalSeconds, 1, 3600),
            RunOnce = runOnce,
            ShowHelp = showHelp,
        };
    }

    private static string BuildDefaultInstanceId() =>
        $"agent-{Environment.MachineName.ToLowerInvariant()}";
}
