using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class NavigationAndThemeE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ThemeAndAccountSettings_PersistAndLogOutCleanly()
    {
        var (username, _) = await RegisterAndLoginAsync();

        // 1. Open Theme Customizer Dialog and change mode to dark
        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Customize Theme" })
            .ClickAsync();

        var themeDialog = Page.Locator("app-theme-customizer-dialog");
        await Expect(themeDialog).ToBeVisibleAsync();
        await themeDialog.Locator("h2").WaitForAsync();
        await themeDialog.Locator("button", new() { HasText = "Dark" }).ClickAsync();
        await themeDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(themeDialog).Not.ToBeVisibleAsync();

        // Reload and verify dark theme persisted
        await Page.ReloadAsync();
        var themeAttr = await Page.Locator("html").GetAttributeAsync("data-theme");
        Assert.AreEqual("dark", themeAttr);

        // 2. Open Account Settings and update username
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();

        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();
        var updatedUsername = $"{username}_v2";
        await accountDialog.Locator("input[formcontrolname='username']").FillAsync(updatedUsername);
        await accountDialog.Locator("button", new() { HasText = "Save Profile" }).ClickAsync();
        await Expect(Page.Locator(".user-name")).ToContainTextAsync(updatedUsername);
        await accountDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(accountDialog).Not.ToBeVisibleAsync();

        // 3. Check 360px mobile layout has no horizontal overflow
        await Page.SetViewportSizeAsync(360, 640);
        await Expect(Page.Locator("h1")).ToContainTextAsync("Observability Overview");
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, "Dashboard overflowed horizontally at 360px width.");
        await Page.SetViewportSizeAsync(1280, 720);

        // 4. Logout
        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Log Out" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/login.*"));
        await Expect(Page.Locator("h1")).ToContainTextAsync("Welcome to Lenser");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MainNavigation_HasNoInternalOrPageScrollbars_AndDoesNotClipActivePill_AcrossViewports()
    {
        await RegisterAndLoginAsync();

        foreach (var width in new[] { 1440, 1280, 1024, 800 })
        {
            await Page.SetViewportSizeAsync(width, 720);
            var nav = Page.Locator("nav[aria-label='Main Navigation']");
            await Expect(nav).ToBeVisibleAsync();

            var navMetrics = await Page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const navEl = document.querySelector("nav[aria-label='Main Navigation']");
                    const style = getComputedStyle(navEl);
                    return {
                        scrollWidth: navEl.scrollWidth,
                        clientWidth: navEl.clientWidth,
                        scrollHeight: navEl.scrollHeight,
                        clientHeight: navEl.clientHeight,
                        overflowX: style.overflowX,
                        overflowY: style.overflowY,
                        docOverflow: document.documentElement.scrollWidth > window.innerWidth + 1,
                    };
                }
                """
            );

            Assert.AreEqual(
                "visible",
                navMetrics.GetProperty("overflowX").GetString(),
                $"Main Navigation should not scroll horizontally at {width}px."
            );
            Assert.AreEqual(
                "visible",
                navMetrics.GetProperty("overflowY").GetString(),
                $"Main Navigation should not scroll vertically at {width}px."
            );
            Assert.IsLessThanOrEqualTo(
                navMetrics.GetProperty("clientWidth").GetInt32() + 1,
                navMetrics.GetProperty("scrollWidth").GetInt32(),
                $"Main Navigation overflowed horizontally at {width}px."
            );
            Assert.IsLessThanOrEqualTo(
                navMetrics.GetProperty("clientHeight").GetInt32() + 1,
                navMetrics.GetProperty("scrollHeight").GetInt32(),
                $"Main Navigation overflowed vertically at {width}px."
            );
            Assert.IsFalse(
                navMetrics.GetProperty("docOverflow").GetBoolean(),
                $"Document overflowed horizontally at {width}px."
            );

            var topBarBox = await Page.Locator("header.top-bar").BoundingBoxAsync();
            var activeBox = await Page.Locator(
                    "nav[aria-label='Main Navigation'] a.active-nav-link"
                )
                .BoundingBoxAsync();
            Assert.IsNotNull(topBarBox);
            Assert.IsNotNull(activeBox);
            Assert.IsGreaterThanOrEqualTo(
                topBarBox.Y + 4,
                activeBox.Y,
                $"Active nav highlight clipped on top at {width}px."
            );
            Assert.IsLessThanOrEqualTo(
                topBarBox.Y + topBarBox.Height - 4,
                activeBox.Y + activeBox.Height,
                $"Active nav highlight clipped on bottom at {width}px."
            );

            var rangeTriggerMetricsJson = await Page.EvaluateAsync<string>(
                @"() => {
                    const line = document.querySelector('#shell-range-select .mat-mdc-select-min-line');
                    if (!line) return JSON.stringify({ missing: true });
                    return JSON.stringify({
                        missing: false,
                        text: (line.textContent || '').trim(),
                        scrollWidth: Math.ceil(line.scrollWidth),
                        clientWidth: Math.floor(line.clientWidth)
                    });
                }"
            );
            using var rangeDoc = JsonDocument.Parse(rangeTriggerMetricsJson);
            var rangeMetrics = rangeDoc.RootElement;
            Assert.IsFalse(
                rangeMetrics.GetProperty("missing").GetBoolean(),
                "Expected #shell-range-select value text element."
            );
            Assert.AreEqual("Last 24h", rangeMetrics.GetProperty("text").GetString());
            Assert.IsLessThanOrEqualTo(
                rangeMetrics.GetProperty("clientWidth").GetInt32() + 1,
                rangeMetrics.GetProperty("scrollWidth").GetInt32(),
                $"#shell-range-select truncated value at {width}px."
            );
        }

        foreach (var mobileWidth in new[] { 768, 360 })
        {
            await Page.SetViewportSizeAsync(mobileWidth, 640);
            await Expect(Page.GetByTestId("mobile-bottom-nav")).ToBeVisibleAsync();

            var docOverflow = await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth + 1"
            );
            Assert.IsFalse(
                docOverflow,
                $"Mobile shell overflowed horizontally at {mobileWidth}px."
            );

            var mobileRangeMetricsJson = await Page.EvaluateAsync<string>(
                @"() => {
                    const line = document.querySelector('#shell-range-select .mat-mdc-select-min-line');
                    if (!line) return JSON.stringify({ missing: true });
                    return JSON.stringify({
                        missing: false,
                        text: (line.textContent || '').trim(),
                        scrollWidth: Math.ceil(line.scrollWidth),
                        clientWidth: Math.floor(line.clientWidth)
                    });
                }"
            );
            using var mobileRangeDoc = JsonDocument.Parse(mobileRangeMetricsJson);
            var mobileRangeMetrics = mobileRangeDoc.RootElement;
            Assert.IsFalse(mobileRangeMetrics.GetProperty("missing").GetBoolean());
            Assert.AreEqual("Last 24h", mobileRangeMetrics.GetProperty("text").GetString());
            Assert.IsLessThanOrEqualTo(
                mobileRangeMetrics.GetProperty("clientWidth").GetInt32() + 1,
                mobileRangeMetrics.GetProperty("scrollWidth").GetInt32(),
                $"#shell-range-select truncated value at mobile {mobileWidth}px."
            );
        }
    }
}
