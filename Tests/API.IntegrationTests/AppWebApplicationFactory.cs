using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace App.API.IntegrationTests;

public class AppWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _databaseName = "TestDb_" + Guid.NewGuid();
    private readonly string _sourceMapRoot = Path.Combine(
        Path.GetTempPath(),
        $"Lenser_Maps_{Guid.NewGuid():N}"
    );

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("UseInMemoryDatabase", "true");
        builder.UseSetting("InMemoryDatabaseName", _databaseName);
        builder.UseSetting("SourceMaps:StorageRoot", _sourceMapRoot);
        builder.UseSetting(
            "Authentication:Jwt:Secret",
            "Test_Secret_Key_For_App_Integration_Tests_12345!"
        );
        builder.UseSetting("Authentication:Jwt:Issuer", "App");
        builder.UseSetting("Authentication:Jwt:Audience", "App");
        builder.UseSetting("Authentication:Registration:Mode", "Open");
        builder.UseSetting("Authentication:Oidc:Enabled", "true");
        builder.UseSetting("Authentication:Oidc:ProviderName", "TestOIDC");
    }
}
