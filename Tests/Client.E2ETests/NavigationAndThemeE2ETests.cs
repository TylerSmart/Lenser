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
}
