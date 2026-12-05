using App.Core.Issues;
using App.Core.SourceMaps;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class SourceMapResolverTests
{
    public const string SampleSourceMapJson = """
        {
          "version": 3,
          "file": "checkout-ABC123.js",
          "sources": ["src/app/checkout/checkout.component.ts"],
          "sourcesContent": ["export class CheckoutComponent {\n  title = 'Checkout';\n  submitOrder(): void {\n    throw new Error('boom');\n  }\n}"],
          "names": ["submitOrder"],
          "mappings": "oBAGIA"
        }
        """;

    [TestMethod]
    public void ResolveFrames_DecodesVlqAndExtractsOriginalTypeScriptAndContext()
    {
        var parsed = SourceMapResolver.ParseSourceMap(SampleSourceMapJson);
        Assert.IsNotNull(parsed);

        var stack = """
            Error: boom
                at e (https://app.example.com/chunk-ABC123.js:1:21)
                at ZoneDelegate.invoke (https://app.example.com/node_modules/zone.js/fesm2015/zone.js:368:26)
            """;

        var maps = new Dictionary<string, SourceMapResolver.ParsedSourceMap>(
            StringComparer.OrdinalIgnoreCase
        )
        {
            ["chunk-ABC123.js"] = parsed,
        };

        var frames = SourceMapResolver.ResolveFrames(stack, maps);

        Assert.HasCount(2, frames);
        Assert.IsTrue(frames[0].IsResolved);
        Assert.IsTrue(frames[0].IsInApp);
        Assert.AreEqual("submitOrder", frames[0].FunctionName);
        Assert.AreEqual("src/app/checkout/checkout.component.ts", frames[0].FilePath);
        Assert.AreEqual(4, frames[0].LineNumber);
        Assert.AreEqual(5, frames[0].ColumnNumber);
        Assert.AreEqual("    throw new Error('boom');", frames[0].ContextLine);
        Assert.IsNotNull(frames[0].PreContext);
        Assert.IsFalse(frames[1].IsInApp);
    }

    [TestMethod]
    public void ExceptionFingerprinter_NormalizesDynamicDigitsAndDetectsVersionRegression()
    {
        var fp1 = ExceptionFingerprinter.ComputeFingerprint(
            "InvalidOperationException",
            null,
            "Order 12345 failed",
            null
        );
        var fp2 = ExceptionFingerprinter.ComputeFingerprint(
            "InvalidOperationException",
            null,
            "Order 99999 failed",
            null
        );

        Assert.AreEqual(fp1, fp2);
        Assert.IsTrue(ExceptionFingerprinter.IsVersionRegression("1.0.0", "1.1.0"));
        Assert.IsFalse(ExceptionFingerprinter.IsVersionRegression("1.1.0", "1.0.0"));
        Assert.IsFalse(ExceptionFingerprinter.IsVersionRegression("1.1.0", "1.1.0"));
    }
}
