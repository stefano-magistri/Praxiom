using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
public sealed class PdfDownloadTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Fact]
    [Trait("Category", "E2E")]
    public async Task DownloadTherapyPdf_ShouldOpenPdfInNewTab()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstName = $"PdfNome{seed}";
        var lastName = $"PdfCognome{seed}";
        var email = $"{seed}.pdf@example.test";
        var therapyDescription = $"Terapia PDF E2E {seed}";
        var patientId = await Fixture.SeedPatientAsync(firstName, lastName, email, new DateTime(1987, 2, 10));
        await Fixture.SeedTherapiesAsync(patientId, [therapyDescription]);

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;

        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Scrivi terapia" }))
            .ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Stampa" }))
            .ToBeVisibleAsync();

        var text = await PrintAndReadTherapyPdfAsync(page);
        Assert.Contains($"{FormatTitleCase(firstName)} {FormatTitleCase(lastName)}", text);
        Assert.Contains(therapyDescription, text);
        Assert.DoesNotContain("VERSIONEDIPROVA", string.Concat(text.Where(c => !char.IsWhiteSpace(c))));
        await NavigateToInteractivePageAsync(page, "/settings");
        await Expect(page.GetByTestId("license-status-value")).ToHaveTextAsync("Licenziato");
    }
}
