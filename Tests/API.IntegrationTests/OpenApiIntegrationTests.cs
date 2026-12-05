using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class OpenApiIntegrationTests
{
    private AppWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AppWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [TestMethod]
    public async Task GetOpenApiDocument_ReturnsValidJson()
    {
        var response = await _client.GetAsync("/api/openapi/v1.json");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();
        Assert.IsFalse(string.IsNullOrWhiteSpace(content));
        StringAssert.Contains(content, "Lenser");
        StringAssert.Contains(content, "/applications");
        StringAssert.Contains(content, "/ingest");
        StringAssert.Contains(content, "/telemetry");
        StringAssert.Contains(content, "/retention");
        StringAssert.Contains(content, "/auth");
        StringAssert.Contains(content, "/account");
        StringAssert.Contains(content, "securitySchemes");
        StringAssert.Contains(content, "Bearer");
    }
}
