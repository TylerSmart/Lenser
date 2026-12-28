namespace App.Core.Observability;

public enum ApplicationEnvironment
{
    Production = 0,
    Staging = 1,
    Development = 2,
}

public enum ApplicationHealthStatus
{
    Healthy = 0,
    Warning = 1,
    Critical = 2,
    Offline = 3,
}

public enum IngestionKeyType
{
    BackendOrRelay = 0,
    PublicBrowser = 1,
}

public enum HostRole
{
    DotNetApi = 0,
    HostAgent = 1,
}

public enum TelemetrySourceRole
{
    DotNetApi = 0,
    AngularClient = 1,
    HostAgent = 2,
}

public enum TelemetryLogLevel
{
    Trace = 0,
    Debug = 1,
    Information = 2,
    Warning = 3,
    Error = 4,
    Critical = 5,
}

public enum DependencySpanKind
{
    HttpClient = 0,
    EfCoreSql = 1,
    BrowserHttp = 2,
    BrowserNavigation = 3,
}

[Flags]
public enum ThreatTagFlags
{
    None = 0,
    DotEnvProbe = 1,
    VcsProbe = 2,
    CmsAdminProbe = 4,
    PathTraversal = 8,
    SqlInjectionSuspect = 16,
    XssSuspect = 32,
    ScannerUserAgent = 64,
    AuthFailure = 128,
}

public enum ExceptionIssueStatus
{
    Open = 0,
    Resolved = 1,
    Ignored = 2,
}

public enum MetricRollupGranularity
{
    OneMinute = 0,
    OneHour = 1,
}

public enum AlarmRuleType
{
    ExploitProbeBurst = 0,
    AuthBruteForce = 1,
    Http5xxSpike = 2,
    NewOrRegressedException = 3,
    HighP95Latency = 4,
    ResourceSaturation = 5,
    HeartbeatMissing = 6,
    GpuThermalThreshold = 7,
    SyntheticMonitorDown = 8,
    SslCertificateExpiring = 9,
}

public enum AlarmSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2,
}

public enum AlarmIncidentStatus
{
    Triggered = 0,
    Acknowledged = 1,
    Resolved = 2,
}

public enum NotificationChannelType
{
    Ntfy = 0,
    SlackWebhook = 1,
    Pushover = 2,
    SmtpEmail = 3,
    DiscordWebhook = 4,
}

public enum NotificationEventType
{
    TestNotification = 0,
    ScheduledDigest = 1,
    AlarmIncidentTriggered = 2,
    AlarmIncidentResolved = 3,
}

public enum SyntheticMonitorType
{
    Http = 0,
    Tcp = 1,
}

public enum SyntheticCheckStatus
{
    Up = 0,
    Degraded = 1,
    Down = 2,
}
