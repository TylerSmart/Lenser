using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class ClientSmokeTests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task RegisterAndCrudApplication_WorksEndToEnd()
    {
        await RegisterAndLoginAsync();

        await Expect(Page.Locator("h1")).ToContainTextAsync("Observability Overview");
        await Expect(Page.Locator("mat-card.app-card", new() { HasText = "Lenser" }))
            .ToBeVisibleAsync();

        // Register a new monitored application
        await Page.GetByTestId("register-app-btn").ClickAsync();
        var dialog = Page.Locator("app-application-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        var appName = $"E2E App {Guid.NewGuid():N}"[..18];
        await dialog.Locator("input[formcontrolname='name']").FillAsync(appName);
        await dialog
            .Locator("textarea[formcontrolname='description']")
            .FillAsync("Verify full-stack application CRUD flow.");
        await dialog.Locator("button[type='submit']").ClickAsync();
        await Expect(dialog).Not.ToBeVisibleAsync();

        var card = Page.Locator("mat-card.app-card", new() { HasText = appName });
        await Expect(card).ToBeVisibleAsync();

        // Navigate to Applications page, edit, and delete
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Applications");

        var appItemCard = Page.Locator("mat-card.app-item-card", new() { HasText = appName });
        await Expect(appItemCard).ToBeVisibleAsync();
        await appItemCard.Locator("button", new() { HasText = "Edit" }).ClickAsync();

        var editDialog = Page.Locator("app-application-dialog");
        await Expect(editDialog).ToBeVisibleAsync();
        var editedName = $"{appName} v2";
        await editDialog.Locator("input[formcontrolname='name']").FillAsync(editedName);
        await editDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(editDialog).Not.ToBeVisibleAsync();

        var editedCard = Page.Locator("mat-card.app-item-card", new() { HasText = editedName });
        await Expect(editedCard).ToBeVisibleAsync();

        await editedCard.Locator("button", new() { HasText = "Delete" }).ClickAsync();
        var confirmDialog = Page.Locator("app-confirm-dialog");
        await Expect(confirmDialog).ToBeVisibleAsync();
        await confirmDialog.Locator("button", new() { HasText = "Delete" }).ClickAsync();
        await Expect(editedCard).Not.ToBeVisibleAsync();
    }
}
