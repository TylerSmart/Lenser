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
