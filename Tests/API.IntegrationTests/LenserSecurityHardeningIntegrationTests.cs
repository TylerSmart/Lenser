using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Common;
using App.Core.Ingestion;
using App.Core.Issues;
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

    [TestMethod]
    public async Task ViewerOperatorAdminThreeTierRoles_EnforceReadOnlyTriageAndAdminBoundaries()
    {
        using var factory = new AppWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );

        using var adminClient = factory.CreateClient();
        var adminReg = await adminClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("tieradmin@example.com", "tieradmin", "Password123!")
        );
        adminReg.EnsureSuccessStatusCode();
        var adminAuth = await adminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        // Seed app, ingestion key, exploit probes -> incident, and exception -> issue
        var appResp = await adminClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Tier Test API", ApplicationEnvironment.Production)
        );
        appResp.EnsureSuccessStatusCode();
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await adminClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Ingest Key", IngestionKeyType.BackendOrRelay)
        );
        keyResp.EnsureSuccessStatusCode();
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        using var ingestClient = factory.CreateClient();
        var probeItems = Enumerable
            .Range(0, 6)
            .Select(i => new IngestInboundRequestItem(
                W3cTraceHelper.NewTraceId(),
                W3cTraceHelper.NewSpanId(),
                null,
                DateTimeOffset.UtcNow,
                "GET",
                "/.env",
                "/.env",
                "q=' OR 1=1--",
                404,
                2.0 + i,
                ClientIp: "203.0.113.7",
                UserAgent: "nikto"
            ))
            .ToList();
        var excItem = new IngestExceptionItem(
            ExceptionType: "InvalidOperationException",
            Message: "Tier boom",
            StackTrace: "System.InvalidOperationException: Tier boom\n   at Orders.Submit() in Orders.cs:line 10",
            SourceRole: TelemetrySourceRole.AngularClient,
            AppVersion: "1.0.0"
        );
        using var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(Requests: probeItems, Exceptions: [excItem])
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await ingestClient.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var evalResp = await adminClient.PostAsync("/api/alarms/evaluate", null);
        evalResp.EnsureSuccessStatusCode();

        var incidents = await adminClient.GetFromJsonAsync<PagedResultDto<AlarmIncidentDto>>(
            $"/api/alarms/incidents?applicationId={app.Id}"
        );
        Assert.IsNotNull(incidents);
        Assert.IsGreaterThanOrEqualTo(1, incidents.Items.Count);
        var incidentId = incidents.Items[0].Id;

        var issues = await adminClient.GetFromJsonAsync<PagedResultDto<ExceptionIssueSummaryDto>>(
            $"/api/issues?applicationId={app.Id}"
        );
        Assert.IsNotNull(issues);
        Assert.IsGreaterThanOrEqualTo(1, issues.Items.Count);
        var issueId = issues.Items[0].Id;

        // Invite Viewer and Operator (User)
        var viewerInviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Read Only Viewer", Role: LenserRoleCatalog.ViewerRole)
        );
        viewerInviteResp.EnsureSuccessStatusCode();
        var viewerInvite = await viewerInviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(viewerInvite);

        var operatorInviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("On-Call Operator", Role: AppRoles.User)
        );
        operatorInviteResp.EnsureSuccessStatusCode();
        var operatorInvite =
            await operatorInviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(operatorInvite);

        using var viewerClient = factory.CreateClient();
        var viewerReg = await viewerClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "viewer@example.com",
                "tierviewer",
                "Password123!",
                viewerInvite.PlaintextToken
            )
        );
        viewerReg.EnsureSuccessStatusCode();
        var viewerAuth = await viewerReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(viewerAuth);
        Assert.AreEqual(LenserRoleCatalog.ViewerRole, viewerAuth.Role);
        Assert.IsFalse(viewerAuth.IsAdmin);
        viewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            viewerAuth.Token
        );

        using var operatorClient = factory.CreateClient();
        var operatorReg = await operatorClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "operator@example.com",
                "tieroperator",
                "Password123!",
                operatorInvite.PlaintextToken
            )
        );
        operatorReg.EnsureSuccessStatusCode();
        var operatorAuth = await operatorReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(operatorAuth);
        Assert.AreEqual(AppRoles.User, operatorAuth.Role);
        Assert.IsFalse(operatorAuth.IsAdmin);
        operatorClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            operatorAuth.Token
        );

        // Viewer can read telemetry/retention, but cannot triage, evaluate alarms, or access admin keys
        Assert.AreEqual(
            HttpStatusCode.OK,
            (await viewerClient.GetAsync("/api/applications")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.OK,
            (await viewerClient.GetAsync("/api/retention")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await viewerClient.PostAsync("/api/alarms/evaluate", null)).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await viewerClient.PostAsync(
                    $"/api/alarms/incidents/{incidentId}/acknowledge",
                    null
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await viewerClient.PatchAsJsonAsync(
                    $"/api/issues/{issueId}/status",
                    new UpdateIssueStatusRequest(ExceptionIssueStatus.Resolved)
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await viewerClient.GetAsync($"/api/applications/{app.Id}/keys")).StatusCode
        );

        // Operator (User) can acknowledge/resolve incidents & triage issues, but is blocked from Admin endpoints
        Assert.AreEqual(
            HttpStatusCode.OK,
            (
                await operatorClient.PostAsync(
                    $"/api/alarms/incidents/{incidentId}/acknowledge",
                    null
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.OK,
            (
                await operatorClient.PatchAsJsonAsync(
                    $"/api/issues/{issueId}/status",
                    new UpdateIssueStatusRequest(ExceptionIssueStatus.Resolved)
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await operatorClient.PostAsJsonAsync(
                    "/api/applications",
                    new CreateApplicationRequest("Operator Denied", ApplicationEnvironment.Staging)
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await operatorClient.GetAsync($"/api/applications/{app.Id}/keys")).StatusCode
        );
    }
}
