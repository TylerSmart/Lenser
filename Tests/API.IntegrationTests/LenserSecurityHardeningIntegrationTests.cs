using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Observability;
using App.Core.Retention;
using App.Core.SourceMaps;
using Microsoft.AspNetCore.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class LenserSecurityHardeningIntegrationTests
{
    private const string SampleSourceMapJson = """
        {
          "version": 3,
          "file": "main.js",
          "sources": ["src/main.ts"],
          "sourcesContent": ["console.log('hi');"],
          "names": [],
          "mappings": "AAAA"
        }
        """;

    [TestMethod]
    public async Task NonAdminCannotManageApplicationsRetentionOrChannels_AndPublicKeyCannotUploadSourceMaps()
    {
        using var factory = new AppWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );

        using var adminClient = factory.CreateClient();
        var adminReg = await adminClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("lenseradmin@example.com", "lenseradmin", "Password123!")
        );
        adminReg.EnsureSuccessStatusCode();
        var adminAuth = await adminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        Assert.IsTrue(adminAuth.IsAdmin);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        var inviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Viewer")
        );
        inviteResp.EnsureSuccessStatusCode();
        var invite = await inviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(invite);

        using var memberClient = factory.CreateClient();
        var memberReg = await memberClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "lensermember@example.com",
                "lensermember",
                "Password123!",
                invite.PlaintextToken
            )
        );
        memberReg.EnsureSuccessStatusCode();
        var memberAuth = await memberReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(memberAuth);
        Assert.IsFalse(memberAuth.IsAdmin);
        memberClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            memberAuth.Token
        );

        // 1. Non-admin receives 403 Forbidden on Admin-only endpoints
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.PostAsJsonAsync(
                    "/api/applications",
                    new CreateApplicationRequest(
                        "Unauthorized App",
                        ApplicationEnvironment.Production
                    )
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await memberClient.PutAsJsonAsync(
                    "/api/retention",
                    new UpdateRetentionSettingsRequest(14, 14, 30)
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await memberClient.GetAsync("/api/notifications/channels")).StatusCode
        );

        // 2. Admin creates an app + PublicBrowser key + BackendOrRelay key
        var appResp = await adminClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Hardened SPA", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var publicKeyResp = await adminClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Public Browser Key", IngestionKeyType.PublicBrowser)
        );
        Assert.AreEqual(HttpStatusCode.Created, publicKeyResp.StatusCode);
        var publicKey = await publicKeyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(publicKey);

        var serverKeyResp = await adminClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("CI Upload Key", IngestionKeyType.BackendOrRelay)
        );
        Assert.AreEqual(HttpStatusCode.Created, serverKeyResp.StatusCode);
        var serverKey = await serverKeyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(serverKey);

        // 3. PublicBrowser key is forbidden from uploading source maps
        using var anonClient = factory.CreateClient();
        using var publicUploadReq = new HttpRequestMessage(HttpMethod.Post, "/api/sourcemaps")
        {
            Content = JsonContent.Create(
                new UploadSourceMapRequest(app.Id, "1.0.0", "main.js", SampleSourceMapJson)
            ),
        };
        publicUploadReq.Headers.Add("X-Lenser-Key", publicKey.PlaintextKey);
        var publicUploadResp = await anonClient.SendAsync(publicUploadReq);
        Assert.AreEqual(HttpStatusCode.Forbidden, publicUploadResp.StatusCode);

        // 4. BackendOrRelay key succeeds
        using var serverUploadReq = new HttpRequestMessage(HttpMethod.Post, "/api/sourcemaps")
        {
            Content = JsonContent.Create(
                new UploadSourceMapRequest(app.Id, "1.0.0", "main.js", SampleSourceMapJson)
            ),
        };
        serverUploadReq.Headers.Add("X-Lenser-Key", serverKey.PlaintextKey);
        var serverUploadResp = await anonClient.SendAsync(serverUploadReq);
        Assert.AreEqual(HttpStatusCode.Created, serverUploadResp.StatusCode);
    }
}
