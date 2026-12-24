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
        var setup = await NewAuthorizedPageAsync();
        await using var context = setup.Context;
        var page = setup.Page;

        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstName = $"PdfNome{seed}";
        var lastName = $"PdfCognome{seed}";
        var email = $"{seed}.pdf@example.test";
        var therapyDescription = $"Terapia PDF E2E {seed}";
        const string dateOfBirth = "1987-02-10";

        var patientId = await CreatePatientAsync(page, firstName, lastName, email, dateOfBirth);
        await CreateTherapyAsync(page, patientId, therapyDescription);

        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Scrivi terapia" }))
            .ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Stampa" }).First)
            .ToBeVisibleAsync();

        var text = await PrintAndReadTherapyPdfAsync(page);
        Assert.Contains($"{FormatTitleCase(firstName)} {FormatTitleCase(lastName)}", text);
        Assert.Contains(therapyDescription, text);
    }
}
