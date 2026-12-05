namespace TylerSmart.Lenser.Protocol;

public static class LenserThreatTagger
{
    private static readonly string[] CmsAdminMarkers =
    [
        "/wp-admin",
        "/wp-login",
        "/xmlrpc.php",
        "/phpmyadmin",
        "/pma",
        "/vendor/phpunit",
        "/actuator/env",
    ];

    private static readonly string[] TraversalMarkers =
    [
        "../",
        "..\\",
        "%2e%2e",
        "/etc/passwd",
        "boot.ini",
        "win.ini",
    ];

    private static readonly string[] SqlInjectionMarkers =
    [
        "union select",
        "' or 1=1",
        "' or '1'='1",
        "\" or 1=1",
        "waitfor delay",
        "benchmark(",
        "sleep(",
        "information_schema",
    ];

    private static readonly string[] XssMarkers =
    [
        "<script",
        "javascript:",
        "onerror=",
        "onload=",
        "<svg/onload",
    ];

    private static readonly string[] ScannerUserAgents =
    [
        "sqlmap",
        "nikto",
        "nmap",
        "masscan",
        "nuclei",
        "acunetix",
        "nessus",
        "zgrab",
        "gobuster",
        "dirbuster",
        "wfuzz",
        "ffuf",
    ];

    public static LenserThreatTags Classify(
        string? path,
        string? queryString,
        int statusCode,
        string? userAgent,
        LenserThreatTags existing = LenserThreatTags.None
    )
    {
        var flags = existing;
        var safePath = SafeUnescape(path);
        var combinedRaw = $"{path ?? string.Empty} {queryString ?? string.Empty}";
        var combinedUnescaped = $"{safePath} {SafeUnescape(queryString)}";

        if (
            safePath.Contains("/.env", StringComparison.OrdinalIgnoreCase)
            || safePath.EndsWith(".env", StringComparison.OrdinalIgnoreCase)
        )
        {
            flags |= LenserThreatTags.DotEnvProbe;
        }

        if (
            safePath.Contains("/.git", StringComparison.OrdinalIgnoreCase)
            || safePath.Contains("/.svn", StringComparison.OrdinalIgnoreCase)
            || safePath.Contains("/.hg", StringComparison.OrdinalIgnoreCase)
        )
        {
            flags |= LenserThreatTags.VcsProbe;
        }

        if (ContainsAny(safePath, CmsAdminMarkers))
        {
            flags |= LenserThreatTags.CmsAdminProbe;
        }

        if (
            ContainsAny(combinedRaw, TraversalMarkers)
            || ContainsAny(combinedUnescaped, TraversalMarkers)
        )
        {
            flags |= LenserThreatTags.PathTraversal;
        }

        if (ContainsAny(combinedUnescaped, SqlInjectionMarkers))
        {
            flags |= LenserThreatTags.SqlInjectionSuspect;
        }

        if (ContainsAny(combinedUnescaped, XssMarkers))
        {
            flags |= LenserThreatTags.XssSuspect;
        }

        if (!string.IsNullOrWhiteSpace(userAgent) && ContainsAny(userAgent, ScannerUserAgents))
        {
            flags |= LenserThreatTags.ScannerUserAgent;
        }

        if (statusCode is 401 or 403)
        {
            flags |= LenserThreatTags.AuthFailure;
        }

        return flags;
    }

    private static bool ContainsAny(string haystack, string[] markers)
    {
        foreach (var marker in markers)
        {
            if (haystack.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string SafeUnescape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        try
        {
            return Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return value;
        }
    }
}
