using App.Core.Observability;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class ThreatTagClassifierTests
{
    [TestMethod]
    public void Classify_DetectsDotEnvVcsAndCmsProbes()
    {
        var dotEnv = ThreatTagClassifier.Classify("/.env", null, 404, "curl/8.0");
        var git = ThreatTagClassifier.Classify("/.git/config", null, 404, "Mozilla/5.0");
        var wp = ThreatTagClassifier.Classify("/wp-admin/install.php", null, 404, "Mozilla/5.0");

        Assert.IsTrue(dotEnv.HasFlag(ThreatTagFlags.DotEnvProbe));
        Assert.IsTrue(git.HasFlag(ThreatTagFlags.VcsProbe));
        Assert.IsTrue(wp.HasFlag(ThreatTagFlags.CmsAdminProbe));
    }

    [TestMethod]
    public void Classify_DetectsTraversalSqliXssScannerAndAuthFailure()
    {
        var traversal = ThreatTagClassifier.Classify("/static/%2e%2e/etc/passwd", null, 400, null);
        var sqli = ThreatTagClassifier.Classify(
            "/api/users",
            "?q=1%20UNION%20SELECT%20password",
            500,
            "sqlmap/1.8"
        );
        var xss = ThreatTagClassifier.Classify(
            "/search",
            "?q=<script>alert(1)</script>",
            200,
            null
        );
        var auth = ThreatTagClassifier.Classify("/api/auth/login", null, 401, "Mozilla/5.0");

        Assert.IsTrue(traversal.HasFlag(ThreatTagFlags.PathTraversal));
        Assert.IsTrue(sqli.HasFlag(ThreatTagFlags.SqlInjectionSuspect));
        Assert.IsTrue(sqli.HasFlag(ThreatTagFlags.ScannerUserAgent));
        Assert.IsTrue(xss.HasFlag(ThreatTagFlags.XssSuspect));
        Assert.IsTrue(auth.HasFlag(ThreatTagFlags.AuthFailure));
    }

    [TestMethod]
    public void Classify_BenignTraffic_ReturnsNone()
    {
        var result = ThreatTagClassifier.Classify(
            "/api/applications",
            "?environment=Production",
            200,
            "Mozilla/5.0"
        );

        Assert.AreEqual(ThreatTagFlags.None, result);
        Assert.IsEmpty(ThreatTagClassifier.ToTagNames(result));
    }
}
