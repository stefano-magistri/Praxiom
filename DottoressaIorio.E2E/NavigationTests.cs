using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
public sealed class NavigationTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Fact]
    public async Task SkipLink_ShouldFocusCurrentMainWithoutLeavingAnUnsavedTherapy()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var id = await Fixture.SeedPatientAsync("Anna", seed, $"{seed}@example.test", new DateTime(1980, 2, 1));
        var (context, page) = await NewAuthorizedPageAsync();
        await using var scope = context;

        async Task SkipToContentAsync()
        {
            var url = page.Url;
            var skip = page.GetByRole(Microsoft.Playwright.AriaRole.Link, new() { Name = "Vai al contenuto" });
            // Start at the first sidebar control, independently of page-specific autofocus.
            await page.Locator("#collapse").PressAsync("Shift+Tab");
            await Expect(skip).ToBeFocusedAsync();
            await Expect(skip).ToBeInViewportAsync();
            await page.Keyboard.PressAsync("Enter");
            var main = page.GetByRole(Microsoft.Playwright.AriaRole.Main);
            await Expect(main).ToBeFocusedAsync();
            await Expect(main).Not.ToHaveCSSAsync("outline-style", "none");
            Assert.Equal(url, page.Url);
        }

        await SkipToContentAsync();
        await page.GetByTestId("guide-nav-link").ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Guida");
        await SkipToContentAsync();

        await NavigateToInteractivePageAsync(page, $"/patient/{id}/create-therapy");
        await FillTherapyDescriptionAsync(page, "Bozza da conservare");
        await SkipToContentAsync();
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync("Bozza da conservare");
        Assert.Empty(Fixture.GetActiveTherapies(id));
    }

    [Fact]
    [Trait("Category", "E2ESmoke")]
    public async Task Navigazione_ShouldMatchSeleniumFlow()
    {
        var setup = await NewAuthorizedPageAsync();
        await using var context = setup.Context;
        var page = setup.Page;

        await page.GetByTestId("patients-nav-link").ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Pazienti");

        await page.GetByTestId("create-patient-page-link").ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Nuovo paziente");

        await page.GetByTestId("therapy-templates-nav-link").ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Terapie precompilate");

        await page.GetByTestId("create-therapy-template-page-link").ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Nuova terapia precompilata");

        await page.GetByTestId("guide-nav-link").ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Guida");

        await page.GetByTestId("settings-nav-link").ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Impostazioni");
    }
}
