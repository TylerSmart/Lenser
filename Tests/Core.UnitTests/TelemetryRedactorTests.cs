using App.Core.Observability;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class TelemetryRedactorTests
{
    [TestMethod]
    public void RedactHeadersJson_RedactsSensitiveHeadersAndPreservesSafeOnes()
    {
        var raw =
            """{"Authorization":"Bearer secret-jwt","Cookie":"sid=xyz","X-Api-Key":"abc","Accept":"application/json"}""";

        var redacted = TelemetryRedactor.RedactHeadersJson(raw);

        Assert.IsNotNull(redacted);
        StringAssert.Contains(redacted, "\"Authorization\":\"[REDACTED]\"");
        StringAssert.Contains(redacted, "\"Cookie\":\"[REDACTED]\"");
        StringAssert.Contains(redacted, "\"X-Api-Key\":\"[REDACTED]\"");
        StringAssert.Contains(redacted, "\"Accept\":\"application/json\"");
        Assert.IsFalse(redacted.Contains("secret-jwt", StringComparison.Ordinal));
    }

    [TestMethod]
    public void SanitizeBody_RedactsNestedJsonSecretsAndPreservesNormalFields()
    {
        var raw =
            """{"username":"alice","password":"my-secret-password","nested":{"apiKey":"key-123","refresh_token":"rt-999","role":"admin"}}""";

        var (sanitized, truncated) = TelemetryRedactor.SanitizeBody(raw, "application/json");

        Assert.IsFalse(truncated);
        Assert.IsNotNull(sanitized);
        Assert.IsFalse(sanitized.Contains("my-secret-password", StringComparison.Ordinal));
        Assert.IsFalse(sanitized.Contains("key-123", StringComparison.Ordinal));
        Assert.IsFalse(sanitized.Contains("rt-999", StringComparison.Ordinal));
        StringAssert.Contains(sanitized, "\"username\":\"alice\"");
        StringAssert.Contains(sanitized, "\"role\":\"admin\"");
        StringAssert.Contains(sanitized, "\"password\":\"[REDACTED]\"");
    }

    [TestMethod]
    public void SanitizeBody_SkipsBinaryAndMultipartPayloads()
    {
        var (multipartBody, multipartTruncated) = TelemetryRedactor.SanitizeBody(
            "binary-payload",
            "multipart/form-data; boundary=----abc"
        );
        var (binaryBody, binaryTruncated) = TelemetryRedactor.SanitizeBody(
            "bytes",
            "application/octet-stream"
        );

        Assert.IsNull(multipartBody);
        Assert.IsFalse(multipartTruncated);
        Assert.IsNull(binaryBody);
        Assert.IsFalse(binaryTruncated);
    }

    [TestMethod]
    public void SanitizeBody_TruncatesPayloadsExceeding32Kb()
    {
        var oversized = new string('a', TelemetryRedactor.MaxBodyChars + 500);

        var (sanitized, truncated) = TelemetryRedactor.SanitizeBody(oversized, "text/plain");

        Assert.IsTrue(truncated);
        Assert.IsNotNull(sanitized);
        Assert.AreEqual(TelemetryRedactor.MaxBodyChars, sanitized.Length);
    }

    [TestMethod]
    public void RedactQueryString_RedactsTokenAndPasswordParams()
    {
        var result = TelemetryRedactor.RedactQueryString("?page=1&token=secret123&password=pw");

        Assert.AreEqual("?page=1&token=[REDACTED]&password=[REDACTED]", result);
    }

    [TestMethod]
    public void SanitizeBody_AndRedactOutboundPath_RedactWebPushSecretsAndCapabilityUrls()
    {
        var raw =
            """{"endpoint":"https://web.push.apple.com/QsecretDeviceToken123","p256dh":"BSecretKey","auth":"AuthSecretVal","vapidPrivateKey":"PrivKeyVal","deviceName":"iPhone"}""";

        var (sanitized, truncated) = TelemetryRedactor.SanitizeBody(raw, "application/json");

        Assert.IsFalse(truncated);
        Assert.IsNotNull(sanitized);
        Assert.IsFalse(sanitized.Contains("QsecretDeviceToken123", StringComparison.Ordinal));
        Assert.IsFalse(sanitized.Contains("BSecretKey", StringComparison.Ordinal));
        Assert.IsFalse(sanitized.Contains("AuthSecretVal", StringComparison.Ordinal));
        Assert.IsFalse(sanitized.Contains("PrivKeyVal", StringComparison.Ordinal));
        StringAssert.Contains(sanitized, "https://web.push.apple.com/[REDACTED]");
        StringAssert.Contains(sanitized, "\"p256dh\":\"[REDACTED]\"");
        StringAssert.Contains(sanitized, "\"auth\":\"[REDACTED]\"");
        StringAssert.Contains(sanitized, "\"deviceName\":\"iPhone\"");

        Assert.AreEqual(
            "/[REDACTED]",
            TelemetryRedactor.RedactOutboundPath(
                new Uri("https://web.push.apple.com/QsecretDeviceToken123")
            )
        );
        Assert.AreEqual(
            "/fcm/send/[REDACTED]",
            TelemetryRedactor.RedactOutboundPath(
                new Uri("https://fcm.googleapis.com/fcm/send/secretToken")
            )
        );
        Assert.AreEqual(
            "/wpush/v2/[REDACTED]",
            TelemetryRedactor.RedactOutboundPath(
                new Uri("https://updates.push.services.mozilla.com/wpush/v2/secretToken")
            )
        );
        Assert.AreEqual(
            "/services/[REDACTED]",
            TelemetryRedactor.RedactOutboundPath(
                new Uri("https://hooks.slack.com/services/T0/B0/X")
            )
        );
        Assert.AreEqual(
            "/api/webhooks/[REDACTED]",
            TelemetryRedactor.RedactOutboundPath(
                new Uri("https://discord.com/api/webhooks/12345/secret")
            )
        );
    }
}
