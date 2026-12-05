using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TylerSmart.Lenser.Protocol;

public sealed record LenserCgroupV2Limits(
    double? ContainerMemoryLimitMb,
    double? ContainerMemoryCurrentMb,
    double? ContainerCpuLimitCores
);

public sealed record LenserHardwareSampleResult(
    LenserMetricSamplePayload Sample,
    string? CpuModel,
    long? TotalMemoryMb,
    string? GpuSummaryJson
);

public sealed class LenserHardwareSampler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Func<CancellationToken, Task<string?>>? _nvidiaSmiRunner;
    private readonly string _procRoot;
    private readonly string _cgroupRoot;
    private readonly string _drmRoot;

    private DateTimeOffset? _lastSampleWallTime;
    private TimeSpan? _lastProcessCpuTime;
    private (ulong Idle, ulong Total)? _lastLinuxCpuJiffies;
    private (ulong Idle, ulong Kernel, ulong User)? _lastWindowsCpuTimes;
    private bool _nvidiaSmiUnavailable;

    public LenserHardwareSampler(
        Func<CancellationToken, Task<string?>>? nvidiaSmiRunner = null,
        string? linuxProcRoot = null,
        string? linuxCgroupRoot = null,
        string? linuxDrmRoot = null
    )
    {
        _nvidiaSmiRunner = nvidiaSmiRunner;
        _procRoot = string.IsNullOrWhiteSpace(linuxProcRoot) ? "/proc" : linuxProcRoot;
        _cgroupRoot = string.IsNullOrWhiteSpace(linuxCgroupRoot)
            ? "/sys/fs/cgroup"
            : linuxCgroupRoot;
        _drmRoot = string.IsNullOrWhiteSpace(linuxDrmRoot) ? "/sys/class/drm" : linuxDrmRoot;
    }

    public async Task<LenserHardwareSampleResult> SampleAsync(
        bool includeDotNetRuntime,
        CancellationToken cancellationToken = default
    )
    {
        var now = DateTimeOffset.UtcNow;
        var processCpuPercent = SampleProcessCpuPercent(now);
        var systemCpuPercent = SampleSystemCpuPercent(processCpuPercent);

        var cgroup = ReadCgroupV2Limits(_cgroupRoot);
        var (ramUsedMb, ramTotalMb, ramPercent) = SampleMemory(cgroup);

        double? gcHeapMb = null;
        long? gen0 = null;
        long? gen1 = null;
        long? gen2 = null;
        long? threadPoolQueue = null;
        if (includeDotNetRuntime)
        {
            gcHeapMb = Math.Round(GC.GetTotalMemory(false) / (1024.0 * 1024.0), 2);
            gen0 = GC.CollectionCount(0);
            gen1 = GC.CollectionCount(1);
            gen2 = GC.CollectionCount(2);
            threadPoolQueue = ThreadPool.PendingWorkItemCount;
        }

        var diskUsedPercent = SampleDiskUsedPercent();
        var gpus = await SampleGpusAsync(cancellationToken);

        string? gpuMetricsJson = null;
        string? gpuSummaryJson = null;
        if (gpus.Count > 0)
        {
            gpuMetricsJson = JsonSerializer.Serialize(gpus, JsonOptions);
            var summary = gpus.Select(g => new
            {
                g.Index,
                g.Name,
                g.Vendor,
                g.VramTotalMb,
            });
            gpuSummaryJson = JsonSerializer.Serialize(summary, JsonOptions);
        }

        var cpuModel = TryReadCpuModel(_procRoot);

        var sample = new LenserMetricSamplePayload(
            Timestamp: now,
            CpuPercent: Math.Round(systemCpuPercent, 2),
            ProcessCpuPercent: Math.Round(processCpuPercent, 2),
            RamUsedMb: Math.Round(ramUsedMb, 2),
            RamTotalMb: Math.Round(ramTotalMb, 2),
            RamPercent: Math.Round(ramPercent, 2),
            ContainerMemoryLimitMb: cgroup.ContainerMemoryLimitMb,
            ContainerCpuLimitCores: cgroup.ContainerCpuLimitCores,
            GcHeapMb: gcHeapMb,
            Gen0Collections: gen0,
            Gen1Collections: gen1,
            Gen2Collections: gen2,
            ThreadPoolQueueLength: threadPoolQueue,
            DiskUsedPercent: diskUsedPercent,
            GpuMetricsJson: gpuMetricsJson
        );

        return new LenserHardwareSampleResult(
            Sample: sample,
            CpuModel: cpuModel,
            TotalMemoryMb: ramTotalMb > 0 ? (long)Math.Round(ramTotalMb) : null,
            GpuSummaryJson: gpuSummaryJson
        );
    }

    public static LenserCgroupV2Limits ParseCgroupV2Limits(
        string? memoryMaxRaw,
        string? memoryCurrentRaw,
        string? cpuMaxRaw
    )
    {
        double? memoryLimitMb = null;
        if (
            !string.IsNullOrWhiteSpace(memoryMaxRaw)
            && !string.Equals(memoryMaxRaw.Trim(), "max", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(
                memoryMaxRaw.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var memMaxBytes
            )
            && memMaxBytes > 0
            && memMaxBytes < 1L << 50
        )
        {
            memoryLimitMb = Math.Round(memMaxBytes / (1024.0 * 1024.0), 2);
        }

        double? memoryCurrentMb = null;
        if (
            !string.IsNullOrWhiteSpace(memoryCurrentRaw)
            && long.TryParse(
                memoryCurrentRaw.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var memCurrBytes
            )
            && memCurrBytes >= 0
        )
        {
            memoryCurrentMb = Math.Round(memCurrBytes / (1024.0 * 1024.0), 2);
        }

        double? cpuLimitCores = null;
        if (!string.IsNullOrWhiteSpace(cpuMaxRaw))
        {
            var parts = cpuMaxRaw
                .Trim()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (
                parts.Length >= 2
                && !string.Equals(parts[0], "max", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(
                    parts[0],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var quotaUs
                )
                && double.TryParse(
                    parts[1],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var periodUs
                )
                && periodUs > 0
                && quotaUs > 0
            )
            {
                cpuLimitCores = Math.Round(quotaUs / periodUs, 2);
            }
        }

        return new LenserCgroupV2Limits(memoryLimitMb, memoryCurrentMb, cpuLimitCores);
    }

    public static IReadOnlyList<LenserGpuDeviceSnapshot> ParseNvidiaSmiCsv(string? csvOutput)
    {
        if (string.IsNullOrWhiteSpace(csvOutput))
        {
            return [];
        }

        var list = new List<LenserGpuDeviceSnapshot>();
        var lines = csvOutput.Split(
            ['\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        foreach (var line in lines)
        {
            var cols = line.Split(',');
            if (cols.Length < 5)
            {
                continue;
            }

            if (
                !int.TryParse(
                    cols[0].Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var index
                )
            )
            {
                continue;
            }

            var name = cols[1].Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                name = $"NVIDIA GPU {index}";
            }

            var util = TryParseDouble(cols[2]) ?? 0;
            var vramUsed = TryParseDouble(cols[3]) ?? 0;
            var vramTotal = TryParseDouble(cols[4]) ?? 0;
            var vramPct = vramTotal > 0 ? Math.Round(vramUsed * 100.0 / vramTotal, 2) : 0;
            double? tempC = cols.Length > 5 ? TryParseDouble(cols[5]) : null;
            double? powerW = cols.Length > 6 ? TryParseDouble(cols[6]) : null;

            list.Add(
                new LenserGpuDeviceSnapshot(
                    Index: index,
                    Name: name,
                    Vendor: "NVIDIA",
                    UtilizationPercent: Math.Round(Math.Clamp(util, 0, 100), 2),
                    VramUsedMb: Math.Round(Math.Max(0, vramUsed), 2),
                    VramTotalMb: Math.Round(Math.Max(0, vramTotal), 2),
                    VramPercent: Math.Round(Math.Clamp(vramPct, 0, 100), 2),
                    TemperatureC: tempC.HasValue ? Math.Round(tempC.Value, 1) : null,
                    PowerDrawWatts: powerW.HasValue ? Math.Round(powerW.Value, 1) : null
                )
            );
        }

        return list;
    }

    private double SampleProcessCpuPercent(DateTimeOffset now)
    {
        try
        {
            using var proc = Process.GetCurrentProcess();
            var cpuTime = proc.TotalProcessorTime;
            var cores = Math.Max(1, Environment.ProcessorCount);

            if (_lastSampleWallTime is not { } prevWall || _lastProcessCpuTime is not { } prevCpu)
            {
                _lastSampleWallTime = now;
                _lastProcessCpuTime = cpuTime;
                return 0;
            }

            var wallElapsedMs = (now - prevWall).TotalMilliseconds;
            _lastSampleWallTime = now;
            _lastProcessCpuTime = cpuTime;
            if (wallElapsedMs <= 10)
            {
                return 0;
            }

            var cpuElapsedMs = (cpuTime - prevCpu).TotalMilliseconds;
            var pct = cpuElapsedMs / (wallElapsedMs * cores) * 100.0;
            return Math.Clamp(pct, 0, 100);
        }
        catch
        {
            return 0;
        }
    }

    private double SampleSystemCpuPercent(double fallbackProcessCpu)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                if (TrySampleWindowsSystemCpuPercent(out var winPct) && !double.IsNaN(winPct))
                {
                    return winPct;
                }

                return fallbackProcessCpu;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                if (TrySampleLinuxCpuPercent(_procRoot, out var linuxPct))
                {
                    return linuxPct;
                }
            }
        }
        catch
        {
            // Fall back safely
        }

        return fallbackProcessCpu;
    }

    private bool TrySampleLinuxCpuPercent(string procRoot, out double cpuPercent)
    {
        cpuPercent = 0;
        var statPath = Path.Combine(procRoot, "stat");
        if (!File.Exists(statPath))
        {
            return false;
        }

        var firstLine = File.ReadLines(statPath).FirstOrDefault();
        if (
            string.IsNullOrWhiteSpace(firstLine)
            || !firstLine.StartsWith("cpu ", StringComparison.Ordinal)
        )
        {
            return false;
        }

        var tokens = firstLine.Split(
            ' ',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        if (tokens.Length < 5)
        {
            return false;
        }

        ulong total = 0;
        for (var i = 1; i < tokens.Length; i++)
        {
            if (ulong.TryParse(tokens[i], CultureInfo.InvariantCulture, out var v))
            {
                total += v;
            }
        }

        ulong idle = 0;
        if (ulong.TryParse(tokens[4], CultureInfo.InvariantCulture, out var idleVal))
        {
            idle += idleVal;
        }
        if (
            tokens.Length > 5
            && ulong.TryParse(tokens[5], CultureInfo.InvariantCulture, out var iowaitVal)
        )
        {
            idle += iowaitVal;
        }

        if (_lastLinuxCpuJiffies is not { } prev)
        {
            _lastLinuxCpuJiffies = (idle, total);
            return false;
        }

        _lastLinuxCpuJiffies = (idle, total);
        var totalDelta = total >= prev.Total ? total - prev.Total : 0;
        var idleDelta = idle >= prev.Idle ? idle - prev.Idle : 0;
        if (totalDelta == 0)
        {
            return false;
        }

        var busy = totalDelta > idleDelta ? totalDelta - idleDelta : 0;
        cpuPercent = Math.Clamp((double)busy * 100.0 / totalDelta, 0, 100);
        return true;
    }

    private bool TrySampleWindowsSystemCpuPercent(out double cpuPercent)
    {
        cpuPercent = 0;
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
        {
            return false;
        }

        var idle = ((ulong)idleFt.HighDateTime << 32) | idleFt.LowDateTime;
        var kernel = ((ulong)kernelFt.HighDateTime << 32) | kernelFt.LowDateTime;
        var user = ((ulong)userFt.HighDateTime << 32) | userFt.LowDateTime;

        if (_lastWindowsCpuTimes is not { } prev)
        {
            _lastWindowsCpuTimes = (idle, kernel, user);
            return false;
        }

        _lastWindowsCpuTimes = (idle, kernel, user);
        var kernelDelta = kernel >= prev.Kernel ? kernel - prev.Kernel : 0;
        var userDelta = user >= prev.User ? user - prev.User : 0;
        var idleDelta = idle >= prev.Idle ? idle - prev.Idle : 0;
        var totalDelta = kernelDelta + userDelta;
        if (totalDelta == 0)
        {
            return false;
        }

        var busy = totalDelta > idleDelta ? totalDelta - idleDelta : 0;
        cpuPercent = Math.Clamp((double)busy * 100.0 / totalDelta, 0, 100);
        return true;
    }

    private (double UsedMb, double TotalMb, double Percent) SampleMemory(
        LenserCgroupV2Limits cgroup
    )
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var memInfoPath = Path.Combine(_procRoot, "meminfo");
                if (File.Exists(memInfoPath))
                {
                    double? totalKb = null;
                    double? availKb = null;
                    foreach (var line in File.ReadLines(memInfoPath))
                    {
                        if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
                        {
                            totalKb = ParseMemInfoKb(line);
                        }
                        else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                        {
                            availKb = ParseMemInfoKb(line);
                        }
                    }

                    if (totalKb is > 0)
                    {
                        var totalMb = totalKb.Value / 1024.0;
                        var usedMb = availKb.HasValue
                            ? Math.Max(0, (totalKb.Value - availKb.Value) / 1024.0)
                            : 0;

                        if (
                            cgroup.ContainerMemoryLimitMb is > 0
                            && cgroup.ContainerMemoryLimitMb.Value < totalMb
                        )
                        {
                            totalMb = cgroup.ContainerMemoryLimitMb.Value;
                            if (cgroup.ContainerMemoryCurrentMb.HasValue)
                            {
                                usedMb = Math.Min(totalMb, cgroup.ContainerMemoryCurrentMb.Value);
                            }
                        }

                        var pct = totalMb > 0 ? Math.Clamp(usedMb * 100.0 / totalMb, 0, 100) : 0;
                        return (usedMb, totalMb, pct);
                    }
                }
            }

            var gcInfo = GC.GetGCMemoryInfo();
            if (gcInfo.TotalAvailableMemoryBytes > 0)
            {
                var totalMb = gcInfo.TotalAvailableMemoryBytes / (1024.0 * 1024.0);
                var usedMb =
                    gcInfo.MemoryLoadBytes > 0
                        ? gcInfo.MemoryLoadBytes / (1024.0 * 1024.0)
                        : Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
                if (
                    cgroup.ContainerMemoryLimitMb is > 0
                    && cgroup.ContainerMemoryLimitMb.Value < totalMb
                )
                {
                    totalMb = cgroup.ContainerMemoryLimitMb.Value;
                }
                var pct = totalMb > 0 ? Math.Clamp(usedMb * 100.0 / totalMb, 0, 100) : 0;
                return (usedMb, totalMb, pct);
            }
        }
        catch
        {
            // Ignore platform failures cleanly
        }

        return (0, 0, 0);
    }

    private static LenserCgroupV2Limits ReadCgroupV2Limits(string cgroupRoot)
    {
        try
        {
            if (!Directory.Exists(cgroupRoot))
            {
                return new LenserCgroupV2Limits(null, null, null);
            }

            var memMaxPath = Path.Combine(cgroupRoot, "memory.max");
            var memCurPath = Path.Combine(cgroupRoot, "memory.current");
            var cpuMaxPath = Path.Combine(cgroupRoot, "cpu.max");

            var memMax = File.Exists(memMaxPath) ? File.ReadAllText(memMaxPath) : null;
            var memCur = File.Exists(memCurPath) ? File.ReadAllText(memCurPath) : null;
            var cpuMax = File.Exists(cpuMaxPath) ? File.ReadAllText(cpuMaxPath) : null;

            return ParseCgroupV2Limits(memMax, memCur, cpuMax);
        }
        catch
        {
            return new LenserCgroupV2Limits(null, null, null);
        }
    }

    private static double? SampleDiskUsedPercent()
    {
        try
        {
            var baseRoot = Path.GetPathRoot(AppContext.BaseDirectory);
            var drives = DriveInfo
                .GetDrives()
                .Where(d => d.IsReady && d.DriveType == DriveType.Fixed && d.TotalSize > 0)
                .ToList();

            var target =
                drives.FirstOrDefault(d =>
                    string.Equals(d.Name, baseRoot, StringComparison.OrdinalIgnoreCase)
                ) ?? drives.FirstOrDefault();

            if (target is null || target.TotalSize <= 0)
            {
                return null;
            }

            var used = target.TotalSize - target.AvailableFreeSpace;
            return Math.Round(Math.Clamp(used * 100.0 / target.TotalSize, 0, 100), 2);
        }
        catch
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<LenserGpuDeviceSnapshot>> SampleGpusAsync(
        CancellationToken cancellationToken
    )
    {
        try
        {
            var csv = _nvidiaSmiRunner is not null
                ? await _nvidiaSmiRunner(cancellationToken)
                : await RunNvidiaSmiProcessAsync(cancellationToken);

            var nvidiaGpus = ParseNvidiaSmiCsv(csv);
            if (nvidiaGpus.Count > 0)
            {
                return nvidiaGpus;
            }
        }
        catch
        {
            // Fall through to sysfs check
        }

        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && Directory.Exists(_drmRoot))
            {
                return ReadLinuxDrmGpus(_drmRoot);
            }
        }
        catch
        {
            // Graceful empty fallback
        }

        return [];
    }

    private async Task<string?> RunNvidiaSmiProcessAsync(CancellationToken cancellationToken)
    {
        if (_nvidiaSmiUnavailable)
        {
            return null;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments =
                    "--query-gpu=index,name,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw --format=csv,noheader,nounits",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                _nvidiaSmiUnavailable = true;
                return null;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken
            );
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(2000));

            var output = await process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token);
            return process.ExitCode == 0 ? output : null;
        }
        catch (Win32Exception)
        {
            _nvidiaSmiUnavailable = true;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static IReadOnlyList<LenserGpuDeviceSnapshot> ReadLinuxDrmGpus(string drmRoot)
    {
        var gpus = new List<LenserGpuDeviceSnapshot>();
        var idx = 0;
        foreach (var cardDir in Directory.EnumerateDirectories(drmRoot, "card*"))
        {
            var deviceDir = Path.Combine(cardDir, "device");
            if (!Directory.Exists(deviceDir))
            {
                continue;
            }

            var busyPath = Path.Combine(deviceDir, "gpu_busy_percent");
            var vramUsedPath = Path.Combine(deviceDir, "mem_info_vram_used");
            var vramTotalPath = Path.Combine(deviceDir, "mem_info_vram_total");
            if (!File.Exists(busyPath) && !File.Exists(vramTotalPath))
            {
                continue;
            }

            var util = File.Exists(busyPath) ? TryParseDouble(File.ReadAllText(busyPath)) ?? 0 : 0;
            var usedBytes = File.Exists(vramUsedPath)
                ? TryParseDouble(File.ReadAllText(vramUsedPath)) ?? 0
                : 0;
            var totalBytes = File.Exists(vramTotalPath)
                ? TryParseDouble(File.ReadAllText(vramTotalPath)) ?? 0
                : 0;

            var usedMb = usedBytes / (1024.0 * 1024.0);
            var totalMb = totalBytes / (1024.0 * 1024.0);
            var pct = totalMb > 0 ? usedMb * 100.0 / totalMb : 0;

            gpus.Add(
                new LenserGpuDeviceSnapshot(
                    Index: idx++,
                    Name: Path.GetFileName(cardDir),
                    Vendor: "DRM",
                    UtilizationPercent: Math.Round(Math.Clamp(util, 0, 100), 2),
                    VramUsedMb: Math.Round(usedMb, 2),
                    VramTotalMb: Math.Round(totalMb, 2),
                    VramPercent: Math.Round(Math.Clamp(pct, 0, 100), 2)
                )
            );
        }

        return gpus;
    }

    private static string? TryReadCpuModel(string procRoot)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var cpuInfoPath = Path.Combine(procRoot, "cpuinfo");
                if (File.Exists(cpuInfoPath))
                {
                    foreach (var line in File.ReadLines(cpuInfoPath))
                    {
                        if (line.StartsWith("model name", StringComparison.OrdinalIgnoreCase))
                        {
                            var colonIdx = line.IndexOf(':');
                            if (colonIdx >= 0 && colonIdx + 1 < line.Length)
                            {
                                return line[(colonIdx + 1)..].Trim();
                            }
                        }
                    }
                }
            }

            return Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER");
        }
        catch
        {
            return null;
        }
    }

    private static double? ParseMemInfoKb(string line)
    {
        var colon = line.IndexOf(':');
        if (colon < 0)
        {
            return null;
        }

        var rest = line[(colon + 1)..].Trim();
        var space = rest.IndexOf(' ');
        var numberPart = space > 0 ? rest[..space] : rest;
        return TryParseDouble(numberPart);
    }

    private static double? TryParseDouble(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (
            trimmed.Equals("N/A", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("[N/A]", StringComparison.OrdinalIgnoreCase)
        )
        {
            return null;
        }

        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v
            : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTimeStruct
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out FileTimeStruct lpIdleTime,
        out FileTimeStruct lpKernelTime,
        out FileTimeStruct lpUserTime
    );
}
