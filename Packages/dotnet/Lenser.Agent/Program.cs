using TylerSmart.Lenser.Agent;
using TylerSmart.Lenser.Protocol;

var options = AgentOptions.Parse(args);

if (options.ShowHelp || !options.IsValid)
{
    Console.WriteLine(
        """
        Lenser Host & GPU Metrics Agent (lenser-agent)
        Usage:
          lenser-agent --endpoint <url> --key <lns_in_...> [--host-name <name>] [--instance-id <id>] [--interval-seconds 15] [--once]

        Environment variables:
          LENSER_ENDPOINT, LENSER_INGESTION_KEY, LENSER_HOST_NAME, LENSER_INSTANCE_ID, LENSER_INTERVAL_SECONDS
        """
    );
    return options.ShowHelp ? 0 : 1;
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
var sampler = new LenserHardwareSampler();

if (options.RunOnce)
{
    var ok = await AgentRunner.RunOnceAsync(options, httpClient, sampler, cts.Token);
    return ok ? 0 : 1;
}

await AgentRunner.RunLoopAsync(options, httpClient, sampler, cts.Token);
return 0;
