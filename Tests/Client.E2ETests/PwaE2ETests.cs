using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class PwaE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task PwaManifestAndServiceWorkerAssets_ServeWithExpectedMimeTypesAndHeaders()
    {
        await Page.GotoAsync($"{ServerUrl}/login");

        var manifestHref = await Page.Locator("link[rel='manifest']").GetAttributeAsync("href");
        Assert.AreEqual("site.webmanifest", manifestHref);
        Assert.AreEqual(
            "yes",
            await Page.Locator("meta[name='apple-mobile-web-app-capable']")
                .GetAttributeAsync("content")
        );
        Assert.AreEqual(
            "Lenser",
            await Page.Locator("meta[name='apple-mobile-web-app-title']")
                .GetAttributeAsync("content")
        );

        var manifestResponse = await Page.APIRequest.GetAsync($"{ServerUrl}/site.webmanifest");
        Assert.AreEqual(200, manifestResponse.Status);
        StringAssert.Contains(
            manifestResponse.Headers["content-type"],
            "application/manifest+json"
        );
        AssertNoCache(manifestResponse, "/site.webmanifest");

        using var manifestDoc = JsonDocument.Parse(await manifestResponse.TextAsync());
        var root = manifestDoc.RootElement;
        Assert.AreEqual("/", root.GetProperty("id").GetString());
        Assert.AreEqual("Lenser", root.GetProperty("name").GetString());
        Assert.AreEqual("standalone", root.GetProperty("display").GetString());

        var icons = root.GetProperty("icons").EnumerateArray().ToList();
        var purposes = icons.Select(i => i.GetProperty("purpose").GetString()).ToHashSet();
        Assert.Contains("any", purposes, "Manifest must declare 'any' icons.");
        Assert.Contains("maskable", purposes, "Manifest must declare dedicated 'maskable' icons.");
        Assert.Contains("monochrome", purposes, "Manifest must declare 'monochrome' icons.");

        foreach (var icon in icons)
        {
            var src = icon.GetProperty("src").GetString()!;
            var iconResponse = await Page.APIRequest.GetAsync($"{ServerUrl}/{src.TrimStart('/')}");
            Assert.AreEqual(200, iconResponse.Status, $"Icon '{src}' failed to load.");
            var bytes = await iconResponse.BodyAsync();
            Assert.IsGreaterThan(0, bytes.Length, $"Icon '{src}' was empty.");
        }

        foreach (var swPath in new[] { "/ngsw.json", "/ngsw-worker.js", "/index.html" })
        {
            var swResp = await Page.APIRequest.GetAsync($"{ServerUrl}{swPath}");
            Assert.AreEqual(200, swResp.Status, $"Expected 200 for {swPath}");
            AssertNoCache(swResp, swPath);
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ServiceWorker_RegistersAndServesCachedDashboardOfflineWithoutSigningOut()
    {
        var (username, _) = await RegisterAndLoginAsync();

        var isControlled = await Page.EvaluateAsync<bool>(
            """
            async () => {
                if (!('serviceWorker' in navigator)) return false;
                if (navigator.serviceWorker.controller) return true;
                await navigator.serviceWorker.ready;
                return Boolean(navigator.serviceWorker.controller);
            }
            """
        );
        if (!isControlled)
        {
            await Page.ReloadAsync();
            await Page.EvaluateAsync("() => navigator.serviceWorker.ready");
        }

        var taskTitle = $"Offline Task {Guid.NewGuid():N}"[..20];
        await Page.Locator("button", new() { HasText = "Create Task" }).ClickAsync();
        var dialog = Page.Locator("app-todo-dialog");
        await dialog.Locator("input[formcontrolname='title']").FillAsync(taskTitle);
        await dialog.Locator("button[type='submit']").ClickAsync();
        await Expect(Page.Locator("mat-card.todo-card", new() { HasText = taskTitle }))
            .ToBeVisibleAsync();

        await Context.SetOfflineAsync(true);
        try
        {
            await Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });

            await Expect(Page).ToHaveURLAsync(new Regex(".*/dashboard.*"));
            await Expect(Page.Locator("h1"))
                .ToContainTextAsync("My Tasks", new() { Timeout = 15000 });
            await Expect(Page.Locator("body")).ToContainTextAsync(taskTitle);
            await Expect(Page.Locator(".user-name")).ToContainTextAsync(username);

            var banner = Page.GetByTestId("connection-banner");
            await Expect(banner).ToBeVisibleAsync(new() { Timeout = 15000 });
        }
        finally
        {
            await Context.SetOfflineAsync(false);
        }

        await Expect(Page.GetByTestId("connection-banner"))
            .Not.ToBeVisibleAsync(new() { Timeout = 15000 });
    }

    private static void AssertNoCache(IAPIResponse response, string path)
    {
        Assert.IsTrue(
            response.Headers.TryGetValue("cache-control", out var cacheControl),
            $"Expected Cache-Control header for {path}"
        );
        StringAssert.Contains(cacheControl.ToLowerInvariant(), "no-cache");
        StringAssert.Contains(cacheControl.ToLowerInvariant(), "must-revalidate");
    }
}
