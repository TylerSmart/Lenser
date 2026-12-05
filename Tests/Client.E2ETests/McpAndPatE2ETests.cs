using Microsoft.Playwright;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.Client.E2ETests;

[TestClass]
public sealed class McpAndPatE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task PersonalAccessToken_MintInUI_ExecuteMcpTools_VerifyLastUsed()
    {
        await RegisterAndLoginAsync();

        await Page.Locator(".user-profile-btn").ClickAsync();
        var tokensMenuItem = Page.Locator(
            "button[mat-menu-item]",
            new() { HasText = "MCP & API Tokens" }
        );
        await Expect(tokensMenuItem).ToBeVisibleAsync();
        await tokensMenuItem.ClickAsync();

        var dialog = Page.Locator("app-account-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        var activeTab = dialog.Locator(".mat-mdc-tab[aria-selected='true']");
        await Expect(activeTab).ToContainTextAsync("MCP Tokens");
        await Expect(dialog.Locator(".mcp-config-card")).ToBeVisibleAsync();

        await dialog.Locator("input[formcontrolname='name']").FillAsync("E2E MCP Client");
        await dialog.Locator("mat-select[formcontrolname='expirationDays']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "30 days" }).ClickAsync();
        await dialog.Locator("button.generate-btn").ClickAsync();

        var secretCode = dialog.Locator(".pat-secret-value");
        await Expect(secretCode).ToBeVisibleAsync();
        var plaintextToken = (await secretCode.InnerTextAsync()).Trim();
        Assert.StartsWith("pat_", plaintextToken);

        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(new Uri(ServerUrl), "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {plaintextToken}",
                },
            },
            httpClient: httpClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        var toolNames = tools.Select(t => t.Name).ToHashSet();
        Assert.Contains("list_applications", toolNames);
        Assert.Contains("get_application_health", toolNames);
        Assert.Contains("search_logs", toolNames);
        Assert.Contains("search_inbound_requests", toolNames);
        Assert.Contains("get_trace_waterfall", toolNames);

        var listResult = await mcpClient.CallToolAsync("list_applications");
        Assert.AreNotEqual(true, listResult.IsError);
        StringAssert.Contains(((TextContentBlock)listResult.Content[0]).Text, "Lenser");

        // Close and re-open dialog to verify Last used is populated
        await dialog.Locator("button[aria-label='Close account settings']").ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);

        await Page.Locator(".user-profile-btn").ClickAsync();
        await Page.Locator("button[mat-menu-item]", new() { HasText = "MCP & API Tokens" })
            .ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.Locator(".token-item", new() { HasText = "E2E MCP Client" }))
            .Not.ToContainTextAsync("Never used");
    }
}
