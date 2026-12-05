using Microsoft.VisualStudio.TestTools.UnitTesting;
using TylerSmart.Lenser.Agent;
using TylerSmart.Lenser.Protocol;

namespace App.Core.UnitTests;

[TestClass]
public sealed class LenserHardwareAndAgentTests
{
    [TestMethod]
    public async Task HardwareSampler_LiveSample_ReturnsValidMetricsWithDotNetRuntime()
    {
        var sampler = new LenserHardwareSampler(nvidiaSmiRunner: _ =>
            Task.FromResult<string?>(null)
        );

        // Take two samples to verify delta CPU measurement does not throw
        var first = await sampler.SampleAsync(includeDotNetRuntime: true);
        await Task.Delay(25);
        var second = await sampler.SampleAsync(includeDotNetRuntime: true);

        Assert.IsGreaterThanOrEqualTo(0.0, first.Sample.CpuPercent);
        Assert.IsLessThanOrEqualTo(100.0, second.Sample.CpuPercent);
        Assert.IsGreaterThanOrEqualTo(0.0, second.Sample.RamPercent);
        Assert.IsNotNull(second.Sample.GcHeapMb);
        Assert.IsGreaterThan(0.0, second.Sample.GcHeapMb.Value);
        Assert.IsNotNull(second.Sample.ThreadPoolQueueLength);
    }

    [TestMethod]
    public async Task ParseNvidiaSmiCsv_And_SampleAsync_CaptureMultiGpuDevices()
    {
        const string csv = """
            0, NVIDIA GeForce RTX 4090, 82, 18432, 24564, 67, 345.5
            1, NVIDIA RTX A6000, 15, 4096, 49140, 44, 95.0
            """;

        var gpus = LenserHardwareSampler.ParseNvidiaSmiCsv(csv);
        Assert.HasCount(2, gpus);
        Assert.AreEqual(0, gpus[0].Index);
        Assert.AreEqual("NVIDIA GeForce RTX 4090", gpus[0].Name);
        Assert.AreEqual("NVIDIA", gpus[0].Vendor);
        Assert.AreEqual(82, gpus[0].UtilizationPercent);
        Assert.AreEqual(18432, gpus[0].VramUsedMb);
        Assert.AreEqual(24564, gpus[0].VramTotalMb);
        Assert.AreEqual(67, gpus[0].TemperatureC);
        Assert.AreEqual(345.5, gpus[0].PowerDrawWatts);

        var sampler = new LenserHardwareSampler(nvidiaSmiRunner: _ =>
            Task.FromResult<string?>(csv)
        );
        var res = await sampler.SampleAsync(includeDotNetRuntime: false);
        Assert.IsNotNull(res.Sample.GpuMetricsJson);
        StringAssert.Contains(res.Sample.GpuMetricsJson, "NVIDIA GeForce RTX 4090");
        StringAssert.Contains(res.Sample.GpuMetricsJson, "NVIDIA RTX A6000");
        Assert.IsNotNull(res.GpuSummaryJson);
        Assert.IsNull(res.Sample.GcHeapMb);
    }

    [TestMethod]
    public void ParseCgroupV2Limits_ParsesBoundedAndMaxValues()
    {
        var bounded = LenserHardwareSampler.ParseCgroupV2Limits(
            "4294967296\n",
            "1073741824\n",
            "200000 100000\n"
        );
        Assert.AreEqual(4096.0, bounded.ContainerMemoryLimitMb);
        Assert.AreEqual(1024.0, bounded.ContainerMemoryCurrentMb);
        Assert.AreEqual(2.0, bounded.ContainerCpuLimitCores);

        var unbounded = LenserHardwareSampler.ParseCgroupV2Limits(
            "max\n",
            "52428800\n",
            "max 100000\n"
        );
        Assert.IsNull(unbounded.ContainerMemoryLimitMb);
        Assert.AreEqual(50.0, unbounded.ContainerMemoryCurrentMb);
        Assert.IsNull(unbounded.ContainerCpuLimitCores);
    }

    [TestMethod]
    public void AgentOptions_Parse_ReadsCliAndEnvOverrides()
    {
        var env = new Dictionary<string, string?>
        {
            ["LENSER_ENDPOINT"] = "https://env.lenser.local/",
            ["LENSER_INGESTION_KEY"] = "lns_in_envkey123456",
            ["LENSER_INTERVAL_SECONDS"] = "30",
        };

        var fromEnv = AgentOptions.Parse([], name => env.GetValueOrDefault(name));
        Assert.AreEqual("https://env.lenser.local", fromEnv.Endpoint);
        Assert.AreEqual("lns_in_envkey123456", fromEnv.IngestionKey);
        Assert.AreEqual(30, fromEnv.IntervalSeconds);
        Assert.IsTrue(fromEnv.IsValid);
        Assert.IsFalse(fromEnv.RunOnce);

        var cliOverride = AgentOptions.Parse(
            [
                "--endpoint",
                "http://localhost:5041/",
                "--key",
                "lns_in_clikey999",
                "--host-name",
                "ollama-box",
                "--interval-seconds",
                "10",
                "--once",
            ],
            name => env.GetValueOrDefault(name)
        );
        Assert.AreEqual("http://localhost:5041", cliOverride.Endpoint);
        Assert.AreEqual("lns_in_clikey999", cliOverride.IngestionKey);
        Assert.AreEqual("ollama-box", cliOverride.HostName);
        Assert.AreEqual("agent-ollama-box", cliOverride.InstanceId);
        Assert.AreEqual(10, cliOverride.IntervalSeconds);
        Assert.IsTrue(cliOverride.RunOnce);

        var dockerBridge = AgentOptions.Parse(
            [],
            name => name == "DOTNET_RUNNING_IN_CONTAINER" ? "true" : env.GetValueOrDefault(name),
            machineName: "3f8a91c2b4e0",
            isContainer: true
        );
        Assert.AreEqual("docker-container", dockerBridge.HostName);
        Assert.AreEqual("agent-default", dockerBridge.InstanceId);
    }
}
