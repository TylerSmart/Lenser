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

    public static AgentOptions Parse(
        string[] args,
        Func<string, string?>? getEnv = null,
        string? machineName = null,
        bool? isContainer = null
    )
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        var rawMachine = string.IsNullOrWhiteSpace(machineName)
            ? Environment.MachineName
            : machineName.Trim();
        var runningInContainer =
            isContainer
            ?? (
                string.Equals(
                    getEnv("DOTNET_RUNNING_IN_CONTAINER"),
                    "true",
                    StringComparison.OrdinalIgnoreCase
                ) || File.Exists("/.dockerenv")
            );

        var endpoint = getEnv("LENSER_ENDPOINT") ?? string.Empty;
        var key = getEnv("LENSER_INGESTION_KEY") ?? string.Empty;
        var hostName = getEnv("LENSER_HOST_NAME");
        var explicitInstanceId = getEnv("LENSER_INSTANCE_ID");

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
                    explicitInstanceId = args[++i];
                    break;
                case "--interval-seconds" when i + 1 < args.Length:
                    if (int.TryParse(args[++i], out var parsedInterval))
                    {
                        intervalSeconds = parsedInterval;
                    }
                    break;
            }
        }

        var finalHostName = !string.IsNullOrWhiteSpace(hostName)
            ? hostName.Trim()
            : (
                runningInContainer && IsEphemeralContainerId(rawMachine)
                    ? "docker-container"
                    : rawMachine
            );

        var finalInstanceId = !string.IsNullOrWhiteSpace(explicitInstanceId)
            ? explicitInstanceId.Trim()
            : (
                runningInContainer
                && (
                    string.Equals(
                        finalHostName,
                        "docker-container",
                        StringComparison.OrdinalIgnoreCase
                    ) || IsEphemeralContainerId(finalHostName)
                )
                    ? "agent-default"
                    : BuildDefaultInstanceId(finalHostName)
            );

        return new AgentOptions
        {
            Endpoint = endpoint.Trim().TrimEnd('/'),
            IngestionKey = key.Trim(),
            HostName = finalHostName,
            InstanceId = finalInstanceId,
            IntervalSeconds = Math.Clamp(intervalSeconds, 1, 3600),
            RunOnce = runOnce,
            ShowHelp = showHelp,
        };
    }

    private static string BuildDefaultInstanceId() =>
        BuildDefaultInstanceId(Environment.MachineName);

    private static string BuildDefaultInstanceId(string hostName) =>
        $"agent-{hostName.ToLowerInvariant()}";

    private static bool IsEphemeralContainerId(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 12)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (ch is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }
}
