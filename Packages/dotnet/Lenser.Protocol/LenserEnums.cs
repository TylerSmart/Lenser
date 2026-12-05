namespace TylerSmart.Lenser.Protocol;

public enum LenserSourceRole
{
    DotNetApi = 0,
    AngularClient = 1,
    HostAgent = 2,
}

public enum LenserLogLevel
{
    Trace = 0,
    Debug = 1,
    Information = 2,
    Warning = 3,
    Error = 4,
    Critical = 5,
}

public enum LenserSpanKind
{
    HttpClient = 0,
    EfCoreSql = 1,
    BrowserHttp = 2,
    BrowserNavigation = 3,
}

public enum LenserHostRole
{
    DotNetApi = 0,
    HostAgent = 1,
}

[Flags]
public enum LenserThreatTags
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
