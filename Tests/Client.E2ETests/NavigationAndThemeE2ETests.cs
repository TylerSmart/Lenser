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

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MobileCircularButtonsGlobalSearchAndDialogs_StayCircularAndInBounds()
    {
        await Page.SetViewportSizeAsync(360, 800);
        await Page.GotoAsync($"{ServerUrl}/login");
        await Expect(Page.Locator(".auth-card")).ToBeVisibleAsync();
        await AssertNoHorizontalOverflowAsync("login at 360x800");
        await AssertButtonCircularAndCenteredAsync(
            Page.Locator("button.theme-toggle-btn"),
            360,
            "login theme toggle"
        );

        await Page.SetViewportSizeAsync(1280, 800);
        await RegisterAndLoginAsync();

        var searchBtn = Page.GetByTestId("global-search-btn");
        await Expect(searchBtn).ToBeVisibleAsync();
        await AssertButtonCircularAndCenteredAsync(searchBtn, 1280, "desktop global search button");

        await Page.Keyboard.PressAsync("Control+k");
        var desktopSearchDialog = Page.Locator("app-global-search-dialog");
        await Expect(desktopSearchDialog).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Control+k");
        await Expect(desktopSearchDialog).Not.ToBeVisibleAsync();

        await Page.SetViewportSizeAsync(360, 800);
        await Page.WaitForTimeoutAsync(200);
        await AssertNoHorizontalOverflowAsync("dashboard at 360x800");
        await AssertVisibleIconButtonsCircularAsync(
            Page.Locator(".top-actions button:visible"),
            360,
            "navbar at 360x800"
        );

        await searchBtn.ClickAsync();
        var searchDialog = Page.Locator("app-global-search-dialog");
        await Expect(searchDialog).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("global-search-quick-action").First).ToBeVisibleAsync();
        var searchDialogBox = await searchDialog.BoundingBoxAsync();
        Assert.IsNotNull(searchDialogBox);
        Assert.IsTrue(
            searchDialogBox.X >= -0.5f && searchDialogBox.X + searchDialogBox.Width <= 360.5f,
            $"Global search dialog exceeded 360px viewport ({searchDialogBox.X}..{searchDialogBox.X + searchDialogBox.Width})."
        );
        await Page.Keyboard.PressAsync("Escape");
        await Expect(searchDialog).Not.ToBeVisibleAsync();

        await Page.Locator("button.user-profile-btn").ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Account Settings" })
            .ClickAsync();
        var accountDialog = Page.Locator("app-account-settings-dialog");
        await Expect(accountDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(accountDialog, 360, "account dialog");
        await accountDialog.Locator("button.close-btn").ClickAsync();
        await Expect(accountDialog).Not.ToBeVisibleAsync();

        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Customize Theme" })
            .ClickAsync();
        var themeDialog = Page.Locator("app-theme-customizer-dialog");
        await Expect(themeDialog).ToBeVisibleAsync();
        await AssertDialogMobileHeaderAndBoundsAsync(themeDialog, 360, "theme dialog");
        await themeDialog.Locator("button.close-btn").ClickAsync();
        await Expect(themeDialog).Not.ToBeVisibleAsync();

        foreach (
            var route in new[]
            {
                "/explorer",
                "/traces",
                "/issues",
                "/hosts",
                "/live-tail",
                "/security",
                "/alarms",
                "/applications",
                "/settings",
            }
        )
        {
            await Page.GotoAsync($"{ServerUrl}{route}");
            await Expect(Page.Locator(".top-bar")).ToBeVisibleAsync();
            await Page.WaitForTimeoutAsync(200);
            await AssertNoHorizontalOverflowAsync($"route {route} at 360x800");
        }
    }

    private async Task AssertNoHorizontalOverflowAsync(string context)
    {
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, $"Horizontal overflow detected on {context}.");
    }

    private async Task AssertVisibleIconButtonsCircularAsync(
        ILocator buttons,
        int viewportWidth,
        string context
    )
    {
        var count = await buttons.CountAsync();
        for (var i = 0; i < count; i++)
        {
            var btn = buttons.Nth(i);
            if (await btn.IsVisibleAsync())
            {
                await AssertButtonCircularAndCenteredAsync(btn, viewportWidth, $"{context} #{i}");
            }
        }
    }

    private async Task AssertButtonCircularAndCenteredAsync(
        ILocator button,
        int viewportWidth,
        string label
    )
    {
        await Expect(button).ToBeVisibleAsync();
        var box = await button.BoundingBoxAsync();
        Assert.IsNotNull(box, $"Missing bounding box for {label}.");
        Assert.IsTrue(
            box.X >= -0.5f && box.X + box.Width <= viewportWidth + 0.5f,
            $"{label} clipped horizontally ({box.X}..{box.X + box.Width}) for viewport {viewportWidth}."
        );
        Assert.IsTrue(
            Math.Abs(box.Width - box.Height) <= 1.5f,
            $"{label} must be circular (got {box.Width}x{box.Height})."
        );

        var iconOffset = await button.EvaluateAsync<double[]?>(
            @"btn => {
                const icon = btn.querySelector('mat-icon');
                if (!icon) return null;
                const b = btn.getBoundingClientRect();
                const i = icon.getBoundingClientRect();
                if (i.width <= 0 || i.height <= 0) return null;
                return [
                    Math.abs((i.left + i.width / 2) - (b.left + b.width / 2)),
                    Math.abs((i.top + i.height / 2) - (b.top + b.height / 2))
                ];
            }"
        );
        if (iconOffset is not null)
        {
            Assert.IsTrue(
                iconOffset[0] <= 2.5 && iconOffset[1] <= 2.5,
                $"{label} icon should be centered (dx={iconOffset[0]:F2}, dy={iconOffset[1]:F2})."
            );
        }
    }

    private async Task AssertDialogMobileHeaderAndBoundsAsync(
        ILocator dialogRoot,
        int viewportWidth,
        string label
    )
    {
        await Page.WaitForTimeoutAsync(200);
        var box = await dialogRoot.BoundingBoxAsync();
        Assert.IsNotNull(box, $"Missing dialog box for {label}.");
        Assert.IsTrue(
            box.X >= -0.5f && box.X + box.Width <= viewportWidth + 0.5f,
            $"{label} overflows mobile viewport ({box.X}..{box.X + box.Width})."
        );

        var badge = dialogRoot.Locator(".header-icon-badge, .dialog-icon-badge").First;
        var title = dialogRoot.Locator("h2").First;
        var badgeBox = await badge.BoundingBoxAsync();
        var titleBox = await title.BoundingBoxAsync();
        Assert.IsNotNull(badgeBox, $"Missing badge box for {label}.");
        Assert.IsNotNull(titleBox, $"Missing title box for {label}.");
        Assert.IsTrue(
            badgeBox.X + badgeBox.Width <= titleBox.X + 4,
            $"{label} badge and title must sit side by side cleanly (badge right={badgeBox.X + badgeBox.Width}, title left={titleBox.X})."
        );

        var closeBtn = dialogRoot.Locator("button.close-btn").First;
        await AssertButtonCircularAndCenteredAsync(
            closeBtn,
            viewportWidth,
            $"{label} close button"
        );
    }
}
