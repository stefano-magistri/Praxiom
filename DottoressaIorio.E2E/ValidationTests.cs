using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
public sealed class ValidationTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Fact]
    [Trait("Category", "E2E")]
    public async Task CreatePatient_EmptyRequiredFields_ShouldShowValidation()
    {
        var setup = await NewAuthorizedPageAsync("/create-patient");
        await using var context = setup.Context;
        var page = setup.Page;

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();
        await Expect(page.Locator("#FirstName-errors .validation-message")).ToBeVisibleAsync();
        await Expect(page.Locator("#LastName-errors .validation-message")).ToBeVisibleAsync();
        var validationTexts = await page.Locator(".validation-message").AllInnerTextsAsync();
        Assert.Contains(validationTexts, text => text.Contains("Nome", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(validationTexts, text => text.Contains("Cognome", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task CreateTemplate_EmptyDescription_ShouldShowValidation()
    {
        var setup = await NewAuthorizedPageAsync("/create-therapy-template");
        await using var context = setup.Context;
        var page = setup.Page;

        await FillBoundFieldAsync(page.Locator("#Title"), $"VAL-TPL-{Guid.NewGuid():N}");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();

        await Expect(page.Locator(".validation-message").Filter(new() { HasText = "descrizione" })).ToBeVisibleAsync();
        var validationTexts = await page.Locator(".validation-message").AllInnerTextsAsync();
        Assert.Contains(validationTexts, text => text.Contains("descrizione", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task CreateTherapy_PrintWithEmptyDescription_ShouldShowValidationWithoutOpeningPdf()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var patientId = await Fixture.SeedPatientAsync($"ValNome{seed}", $"ValCog{seed}", $"{seed}.val@example.test", new DateTime(1988, 8, 8));

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/create-therapy");
        await using var scope = context;
        await Expect(page.GetByTestId("therapy-description-editor").GetByRole(AriaRole.Textbox)).ToBeVisibleAsync();
        await ClickPrintExpectNoPopupAsync(page);

        await Expect(page.Locator(".validation-message").Filter(new() { HasText = "descrizione" })).ToBeVisibleAsync();
        var validationTexts = await page.Locator(".validation-message").AllInnerTextsAsync();
        Assert.Contains(validationTexts, text => text.Contains("descrizione", StringComparison.OrdinalIgnoreCase));
        Assert.Contains($"/patient/{patientId}/create-therapy", page.Url, StringComparison.Ordinal);
    }
}
